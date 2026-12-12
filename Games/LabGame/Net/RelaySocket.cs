using System;
using System.Buffers;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace LabGame.Net;

/// <summary>
/// One WebSocket connection to the relay, shared by both roles. It runs as plain async code
/// with no thread of its own: on desktop the continuations land on the thread pool, in
/// single-threaded browser-wasm they run on the page's event loop between frames. There are no
/// blocking waits, so the same code serves both. Everything it learns goes into the owner's
/// event queue; it never calls game code.
/// </summary>
internal sealed class RelaySocket
{
  private const int Open = 0, Failed = 1, Closing = 2;
  private const long CloseGraceMs = 2000;
  private const int InitialReceiveBuffer = 8 * 1024;

  private readonly TransportBase owner;
  private readonly bool isHost;
  private readonly ClientWebSocket socket = new();
  private readonly CancellationTokenSource cancel = new();
  private readonly Channel<Outgoing> outbox = Channel.CreateUnbounded<Outgoing>(new UnboundedChannelOptions { SingleReader = true });
  // Host only, receive loop only: peers between PeerJoined and PeerLeft. Data from anyone else is a late straggler.
  private readonly bool[] livePeers = new bool[256];
  private readonly long connectTimeoutMs, heartbeatMs, receiveTimeoutMs, maxSendQueueBytes;
  private readonly long startedMs;
  private readonly PeriodicTimer watchdogTimer = new(TimeSpan.FromMilliseconds(250));
  private long outboxBytes;
  private int state = Open;
  private long lastReceiveMs, lastSendMs, closeStartedMs;
  private volatile bool opened, welcomed, finished;

  public RelaySocket(TransportBase owner, Uri uri, RelayTransportOptions options, byte[] handshake, bool isHost)
  {
    this.owner = owner;
    this.isHost = isHost;
    connectTimeoutMs = (long)options.ConnectTimeout.TotalMilliseconds;
    heartbeatMs = (long)options.HeartbeatInterval.TotalMilliseconds;
    receiveTimeoutMs = (long)options.ReceiveTimeout.TotalMilliseconds;
    maxSendQueueBytes = options.MaxSendQueueBytes;
    startedMs = lastReceiveMs = lastSendMs = Now;
    outboxBytes = handshake.Length;
    outbox.Writer.TryWrite(new Outgoing(handshake, handshake.Length, false));
    _ = RunAsync(uri);
    _ = WatchdogAsync();
  }

  private static long Now => Environment.TickCount64;

  /// <summary>Game thread. Copies the payload behind a two-byte data header.</summary>
  public bool SendData(byte peer, ReadOnlySpan<byte> payload)
  {
    if (Volatile.Read(ref state) != Open || !welcomed) return false;
    int length = RelayProtocol.DataHeaderSize + payload.Length;
    var buffer = ArrayPool<byte>.Shared.Rent(length);
    buffer[0] = (byte)RelayMessageType.Data;
    buffer[1] = peer;
    payload.CopyTo(buffer.AsSpan(RelayProtocol.DataHeaderSize));
    return Enqueue(new Outgoing(buffer, length, true));
  }

  public void SendKick(byte peer)
  {
    if (Volatile.Read(ref state) != Open || !welcomed) return;
    var buffer = ArrayPool<byte>.Shared.Rent(2);
    buffer[0] = (byte)RelayMessageType.Kick;
    buffer[1] = peer;
    Enqueue(new Outgoing(buffer, 2, true));
  }

  /// <summary>Game thread, from Dispose: flush what is queued, then close politely.</summary>
  public void Close()
  {
    if (Interlocked.CompareExchange(ref state, Closing, Open) != Open) return;
    Volatile.Write(ref closeStartedMs, Now);
    outbox.Writer.TryComplete();
    if (!opened) Cancel();
  }

  private bool Enqueue(Outgoing item)
  {
    if (Interlocked.Add(ref outboxBytes, item.Length) > maxSendQueueBytes)
    {
      Release(item);
      Fail(DisconnectReason.SendQueueFull);
      return false;
    }
    if (outbox.Writer.TryWrite(item)) return true;
    Release(item);
    return false;
  }

  private void Release(in Outgoing item)
  {
    Interlocked.Add(ref outboxBytes, -item.Length);
    if (item.Pooled) ArrayPool<byte>.Shared.Return(item.Buffer);
  }

  /// <summary>Ends the connection now; the first reason wins and becomes the owner's last event.</summary>
  private void Fail(DisconnectReason reason)
  {
    if (Interlocked.CompareExchange(ref state, Failed, Open) != Open) return;
    owner.PostDisconnected(reason);
    Volatile.Write(ref closeStartedMs, Now);
    outbox.Writer.TryComplete();
    Cancel();
  }

  private void Cancel()
  {
    try
    {
      cancel.Cancel();
      socket.Abort();
    }
    catch (Exception)
    {
      // Already torn down.
    }
  }

  private async Task RunAsync(Uri uri)
  {
    try
    {
      try
      {
        await socket.ConnectAsync(uri, cancel.Token).ConfigureAwait(false);
      }
      catch (Exception)
      {
        Fail(DisconnectReason.RelayUnreachable);
        return;
      }
      opened = true;
      Volatile.Write(ref lastReceiveMs, Now);
      Task sending = SendLoopAsync();
      await ReceiveLoopAsync().ConfigureAwait(false);
      await sending.ConfigureAwait(false);
    }
    catch (Exception)
    {
      Fail(DisconnectReason.ConnectionLost);
    }
    finally
    {
      finished = true;
      watchdogTimer.Dispose();
      while (outbox.Reader.TryRead(out var item)) Release(item);
      socket.Dispose();
    }
  }

  private async Task SendLoopAsync()
  {
    var reader = outbox.Reader;
    try
    {
      while (await reader.WaitToReadAsync().ConfigureAwait(false))
      {
        while (reader.TryRead(out var item))
        {
          try
          {
            // After a failure the queue is dropped; a polite close still flushes it.
            if (Volatile.Read(ref state) != Failed)
            {
              await socket.SendAsync(new ReadOnlyMemory<byte>(item.Buffer, 0, item.Length), WebSocketMessageType.Binary, true,
                CancellationToken.None).ConfigureAwait(false);
              Volatile.Write(ref lastSendMs, Now);
            }
          }
          finally
          {
            Release(item);
          }
        }
      }
      // Our own close, or the answer to the relay's close.
      if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None).ConfigureAwait(false);
    }
    catch (Exception)
    {
      FailFromSocket();
    }
  }

  private async Task ReceiveLoopAsync()
  {
    byte[] buffer = ArrayPool<byte>.Shared.Rent(InitialReceiveBuffer);
    int count = 0;
    try
    {
      while (true)
      {
        int capacity = Math.Min(buffer.Length, RelayProtocol.MaxDataFrameSize);
        if (count == capacity)
        {
          if (capacity == RelayProtocol.MaxDataFrameSize)
          {
            Fail(DisconnectReason.ProtocolError);
            return;
          }
          var bigger = ArrayPool<byte>.Shared.Rent(Math.Min(buffer.Length * 2, RelayProtocol.MaxDataFrameSize));
          buffer.AsSpan(0, count).CopyTo(bigger);
          ArrayPool<byte>.Shared.Return(buffer);
          buffer = bigger;
          capacity = Math.Min(buffer.Length, RelayProtocol.MaxDataFrameSize);
        }

        var result = await socket.ReceiveAsync(buffer.AsMemory(count, capacity - count), CancellationToken.None).ConfigureAwait(false);
        Volatile.Write(ref lastReceiveMs, Now);
        if (result.MessageType == WebSocketMessageType.Close)
        {
          OnRelayClosed();
          return;
        }
        if (result.MessageType != WebSocketMessageType.Binary)
        {
          Fail(DisconnectReason.ProtocolError);
          return;
        }
        count += result.Count;
        if (!result.EndOfMessage) continue;
        if (!Dispatch(buffer.AsSpan(0, count))) return;
        count = 0;
        if (buffer.Length > 4 * InitialReceiveBuffer)
        {
          ArrayPool<byte>.Shared.Return(buffer);
          buffer = ArrayPool<byte>.Shared.Rent(InitialReceiveBuffer);
        }
      }
    }
    catch (Exception)
    {
      FailFromSocket();
    }
    finally
    {
      ArrayPool<byte>.Shared.Return(buffer);
    }
  }

  /// <summary>
  /// A send or receive threw. In the browser that is also how a relay close with a 4xxx status
  /// arrives (a WebSocketException carrying the description), so the status decides.
  /// </summary>
  private void FailFromSocket()
  {
    if (socket.CloseStatus != null) OnRelayClosed();
    else Fail(DisconnectReason.ConnectionLost);
  }

  private void OnRelayClosed()
  {
    var reason = RelayProtocol.FromCloseStatus(socket.CloseStatus);
    // The relay only closes normally when asked to; unasked, it is a lost connection.
    if (reason == DisconnectReason.Left) reason = DisconnectReason.ConnectionLost;
    if (Interlocked.CompareExchange(ref state, Failed, Open) == Open)
    {
      owner.PostDisconnected(reason);
      Volatile.Write(ref closeStartedMs, Now);
    }
    // The send loop drains and answers the close.
    outbox.Writer.TryComplete();
  }

  /// <returns>False if the connection failed.</returns>
  private bool Dispatch(ReadOnlySpan<byte> frame)
  {
    if (Volatile.Read(ref state) != Open) return true;
    if (frame.IsEmpty) return Reject();
    var type = (RelayMessageType)frame[0];
    if (!welcomed)
    {
      if (!RelayProtocol.TryParseWelcome(frame, out byte id, out string code) || isHost != (id == RelayProtocol.HostPeerId))
        return Reject();
      welcomed = true;
      owner.PostConnected(id, code);
      return true;
    }

    switch (type)
    {
      case RelayMessageType.Data when frame.Length >= RelayProtocol.DataHeaderSize:
      {
        int peer = frame[1];
        if (isHost ? !livePeers[peer] : peer != RelayProtocol.HostPeerId) return isHost || Reject();
        var payload = frame[RelayProtocol.DataHeaderSize..];
        var copy = ArrayPool<byte>.Shared.Rent(Math.Max(1, payload.Length));
        payload.CopyTo(copy);
        if (owner.PostMessage(peer, copy, payload.Length)) return true;
        Fail(DisconnectReason.ReceiveQueueFull);
        return false;
      }
      case RelayMessageType.Heartbeat when frame.Length == 1:
        return true;
      case RelayMessageType.PeerJoined when isHost && frame.Length == 2 && IsClientId(frame[1]) && !livePeers[frame[1]]:
        livePeers[frame[1]] = true;
        owner.PostPeer(TransportEventType.PeerJoined, frame[1]);
        return true;
      case RelayMessageType.PeerLeft when isHost && frame.Length == 3 && livePeers[frame[1]]:
        livePeers[frame[1]] = false;
        var reason = frame[2] is > 0 and <= (byte)DisconnectReason.ReceiveQueueFull ? (DisconnectReason)frame[2] : DisconnectReason.ConnectionLost;
        owner.PostPeer(TransportEventType.PeerLeft, frame[1], reason);
        return true;
      default:
        return Reject();
    }
  }

  private static bool IsClientId(byte id) => id is >= RelayProtocol.MinClientPeerId and <= RelayProtocol.MaxClientPeerId;

  private bool Reject()
  {
    Fail(DisconnectReason.ProtocolError);
    return false;
  }

  private async Task WatchdogAsync()
  {
    try
    {
      while (!finished && await watchdogTimer.WaitForNextTickAsync().ConfigureAwait(false))
      {
        long now = Now;
        if (Volatile.Read(ref state) != Open)
        {
          // A close that hangs (the relay never answers, or a send is stuck on a full socket).
          if (now - Volatile.Read(ref closeStartedMs) > CloseGraceMs) Cancel();
          continue;
        }
        if (!opened)
        {
          if (now - startedMs > connectTimeoutMs) Fail(DisconnectReason.RelayUnreachable);
          continue;
        }
        if (!welcomed)
        {
          if (now - startedMs > connectTimeoutMs) Fail(DisconnectReason.TimedOut);
          continue;
        }
        if (now - Volatile.Read(ref lastReceiveMs) > receiveTimeoutMs)
        {
          Fail(DisconnectReason.TimedOut);
          continue;
        }
        if (now - Volatile.Read(ref lastSendMs) >= heartbeatMs)
        {
          Volatile.Write(ref lastSendMs, now);
          Enqueue(new Outgoing(RelayProtocol.HeartbeatFrame, 1, false));
        }
      }
    }
    catch (Exception)
    {
      // The timer was disposed under us: the connection is finished.
    }
  }

  private readonly record struct Outgoing(byte[] Buffer, int Length, bool Pooled);
}
