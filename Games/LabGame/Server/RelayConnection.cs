using System;
using System.Buffers;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using LabGame.Net;

namespace LabGame.Relay;

/// <summary>
/// One WebSocket on the relay: a receive loop that hands complete frames to the
/// <see cref="RelayServer"/>, and a send loop draining a bounded outbox. Nothing is ever
/// buffered without limit: a full outbox closes the connection as a slow consumer.
/// </summary>
internal sealed class RelayConnection
{
  private const int InitialReceiveBuffer = 4 * 1024;

  private readonly RelayServer server;
  private readonly WebSocket socket;
  private readonly RelayOptions options;
  private readonly Channel<Frame> outbox = Channel.CreateUnbounded<Frame>(new UnboundedChannelOptions { SingleReader = true });
  private TokenBucket? limiter;
  private int queuedMessages, queuedBytes;
  private int closeReason;
  private long lastReceiveMs, lastSendMs, closeStartedMs;
  private volatile Room? room;

  public RelayConnection(RelayServer server, WebSocket socket, RelayOptions options, string remote)
  {
    this.server = server;
    this.socket = socket;
    this.options = options;
    Remote = remote;
    AcceptedMs = lastReceiveMs = lastSendMs = Now;
  }

  public string Remote { get; }
  public long AcceptedMs { get; }
  public byte PeerId { get; private set; }
  public bool IsHost { get; private set; }
  public Room? Room => room;
  public DisconnectReason CloseReason => (DisconnectReason)Volatile.Read(ref closeReason);
  public bool IsClosing => Volatile.Read(ref closeReason) != 0;

  private static long Now => Environment.TickCount64;

  /// <summary>Under the server lock, before anything can be routed to this connection.</summary>
  public void JoinedRoom(Room joined, byte peerId, bool isHost)
  {
    PeerId = peerId;
    IsHost = isHost;
    limiter = new TokenBucket(isHost ? options.HostLimit : options.PeerLimit, RelayProtocol.MaxDataFrameSize);
    room = joined;
  }

  public async Task RunAsync()
  {
    Task sending = SendLoopAsync();
    await ReceiveLoopAsync().ConfigureAwait(false);
    await sending.ConfigureAwait(false);
  }

  /// <summary>Queues a copy of <paramref name="frame"/>, optionally with byte 1 (the peer id) replaced.</summary>
  public void Send(ReadOnlySpan<byte> frame, int peerByte = -1)
  {
    if (IsClosing) return;
    var buffer = ArrayPool<byte>.Shared.Rent(frame.Length);
    frame.CopyTo(buffer);
    if (peerByte >= 0) buffer[1] = (byte)peerByte;
    Enqueue(new Frame(buffer, frame.Length, true));
  }

  /// <summary>Starts closing: the first reason wins, queued data is dropped, a close frame carries the reason.</summary>
  public void Close(DisconnectReason reason)
  {
    if (Interlocked.CompareExchange(ref closeReason, (int)reason, 0) != 0) return;
    Volatile.Write(ref closeStartedMs, Now);
    outbox.Writer.TryComplete();
    server.OnClosing(this, reason);
    // Its socket is full, so a close frame would never get through.
    if (reason == DisconnectReason.SlowConsumer) socket.Abort();
  }

  /// <summary>Called by the server's watchdog.</summary>
  public void Tick(long now)
  {
    if (IsClosing)
    {
      if (now - Volatile.Read(ref closeStartedMs) > (long)options.CloseTimeout.TotalMilliseconds) socket.Abort();
      return;
    }
    if (room == null && now - AcceptedMs > (long)options.HandshakeTimeout.TotalMilliseconds)
      Close(DisconnectReason.TimedOut);
    else if (now - Volatile.Read(ref lastReceiveMs) > (long)options.IdleTimeout.TotalMilliseconds)
      Close(DisconnectReason.TimedOut);
    else if (room != null && now - Volatile.Read(ref lastSendMs) >= (long)options.HeartbeatInterval.TotalMilliseconds)
    {
      Volatile.Write(ref lastSendMs, now);
      Enqueue(new Frame(RelayServer.HeartbeatFrame, 1, false));
    }
  }

  private void Enqueue(Frame frame)
  {
    bool full = Interlocked.Increment(ref queuedMessages) > options.MaxQueuedMessages;
    full |= Interlocked.Add(ref queuedBytes, frame.Length) > options.MaxQueuedBytes;
    if (full)
    {
      Release(frame);
      Close(DisconnectReason.SlowConsumer);
      return;
    }
    if (!outbox.Writer.TryWrite(frame)) Release(frame);
  }

  private void Release(in Frame frame)
  {
    Interlocked.Decrement(ref queuedMessages);
    Interlocked.Add(ref queuedBytes, -frame.Length);
    if (frame.Pooled) ArrayPool<byte>.Shared.Return(frame.Buffer);
  }

  private async Task SendLoopAsync()
  {
    var reader = outbox.Reader;
    try
    {
      while (await reader.WaitToReadAsync().ConfigureAwait(false))
      {
        while (reader.TryRead(out var frame))
        {
          try
          {
            if (!IsClosing)
            {
              await socket.SendAsync(new ReadOnlyMemory<byte>(frame.Buffer, 0, frame.Length), WebSocketMessageType.Binary, true,
                CancellationToken.None).ConfigureAwait(false);
              Volatile.Write(ref lastSendMs, Now);
            }
          }
          finally
          {
            Release(frame);
          }
        }
      }
      if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
      {
        var reason = CloseReason;
        await socket.CloseOutputAsync(RelayProtocol.ToCloseStatus(reason), RelayProtocol.Describe(reason), CancellationToken.None)
          .ConfigureAwait(false);
      }
    }
    catch (Exception)
    {
      Close(DisconnectReason.ConnectionLost);
      socket.Abort();
    }
    finally
    {
      while (reader.TryRead(out var frame)) Release(frame);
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
        int limit = room == null ? RelayProtocol.MaxHandshakeFrameSize : RelayProtocol.MaxDataFrameSize;
        int capacity = Math.Min(buffer.Length, limit);
        if (count == capacity)
        {
          if (capacity == limit)
          {
            // The rest of it is read and dropped while the close handshake runs.
            Close(DisconnectReason.MessageTooLarge);
            count = 0;
            continue;
          }
          var bigger = ArrayPool<byte>.Shared.Rent(Math.Min(buffer.Length * 2, limit));
          buffer.AsSpan(0, count).CopyTo(bigger);
          ArrayPool<byte>.Shared.Return(buffer);
          buffer = bigger;
          capacity = Math.Min(buffer.Length, limit);
        }

        var result = await socket.ReceiveAsync(buffer.AsMemory(count, capacity - count), CancellationToken.None).ConfigureAwait(false);
        Volatile.Write(ref lastReceiveMs, Now);
        if (result.MessageType == WebSocketMessageType.Close)
        {
          Close(DisconnectReason.Left);
          return;
        }
        if (IsClosing)
        {
          // Waiting for the close handshake; whatever else arrives is ignored.
          count = 0;
          continue;
        }
        if (result.MessageType != WebSocketMessageType.Binary)
        {
          Close(DisconnectReason.ProtocolError);
          continue;
        }
        count += result.Count;
        if (!result.EndOfMessage) continue;

        if (limiter != null && !limiter.TryTake(count))
        {
          Close(DisconnectReason.RateLimited);
          continue;
        }
        var verdict = server.Handle(this, buffer.AsSpan(0, count));
        if (verdict != DisconnectReason.None) Close(verdict);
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
      // Reset, aborted, or garbage on the wire: the peer is gone either way.
      Close(DisconnectReason.ConnectionLost);
    }
    finally
    {
      ArrayPool<byte>.Shared.Return(buffer);
    }
  }

  private readonly record struct Frame(byte[] Buffer, int Length, bool Pooled);
}
