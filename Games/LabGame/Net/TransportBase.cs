using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Threading;

namespace LabGame.Net;

/// <summary>
/// The event queue every transport shares. Any thread may post; the game thread drains it in
/// <see cref="TryReceive"/>, which is also the only place the public state changes, so the
/// game always sees state and events agree.
/// </summary>
internal abstract class TransportBase : ITransport
{
  // Counted per queued message on top of its payload, so empty messages cannot pile up for free.
  private const int MessageOverhead = 64;

  private readonly ConcurrentQueue<Pending> inbox = new();
  private readonly long maxQueuedBytes;
  private long queuedBytes;
  private byte[]? lent;
  private volatile bool disposed;

  protected TransportBase(long maxQueuedBytes)
  {
    this.maxQueuedBytes = maxQueuedBytes;
  }

  public TransportState State { get; private set; } = TransportState.Connecting;
  public DisconnectReason DisconnectReason { get; private set; }
  public int LocalPeerId { get; private set; } = -1;
  public string? RoomCode { get; private set; }

  protected bool IsDisposed => disposed;

  public bool TryReceive(out TransportEvent e)
  {
    ReturnLent();
    e = default;
    if (disposed || State == TransportState.Disconnected) return false;
    Poll();
    if (!inbox.TryDequeue(out var item)) return false;
    if (item.Type == TransportEventType.Message) Interlocked.Add(ref queuedBytes, -(item.Length + MessageOverhead));

    switch (item.Type)
    {
      case TransportEventType.Connected:
        State = TransportState.Connected;
        LocalPeerId = item.Peer;
        RoomCode = item.Code;
        break;
      case TransportEventType.Disconnected:
        State = TransportState.Disconnected;
        DisconnectReason = item.Reason;
        // Anything that raced in behind the last event is dropped.
        Drain();
        break;
    }
    lent = item.Buffer;
    e = new TransportEvent(item.Type, item.Peer, item.Reason, item.Buffer, item.Length);
    return true;
  }

  public void Dispose()
  {
    if (disposed) return;
    disposed = true;
    if (State != TransportState.Disconnected)
    {
      State = TransportState.Disconnected;
      DisconnectReason = DisconnectReason.Left;
    }
    OnDispose();
    ReturnLent();
    Drain();
  }

  /// <summary>Called at the start of every <see cref="TryReceive"/> on the game thread.</summary>
  protected virtual void Poll()
  {
  }

  protected abstract void OnDispose();

  internal void PostConnected(int ownPeerId, string code) =>
    inbox.Enqueue(new Pending(TransportEventType.Connected, ownPeerId, DisconnectReason.None, null, 0, code));

  /// <summary>Always queued, whatever the limit: it is the final event.</summary>
  internal void PostDisconnected(DisconnectReason reason) =>
    inbox.Enqueue(new Pending(TransportEventType.Disconnected, -1, reason, null, 0, null));

  internal void PostPeer(TransportEventType type, int peer, DisconnectReason reason = DisconnectReason.None) =>
    inbox.Enqueue(new Pending(type, peer, reason, null, 0, null));

  /// <summary>Queues a message, taking ownership of a buffer rented from <see cref="ArrayPool{T}.Shared"/>.</summary>
  /// <returns>False when the queue is over its byte limit; the buffer has been returned and the caller should fail the connection.</returns>
  internal bool PostMessage(int peer, byte[] pooledBuffer, int length)
  {
    if (disposed || Interlocked.Add(ref queuedBytes, length + MessageOverhead) > maxQueuedBytes)
    {
      Interlocked.Add(ref queuedBytes, -(length + MessageOverhead));
      ArrayPool<byte>.Shared.Return(pooledBuffer);
      return false;
    }
    inbox.Enqueue(new Pending(TransportEventType.Message, peer, DisconnectReason.None, pooledBuffer, length, null));
    return true;
  }

  /// <summary>Copies <paramref name="payload"/> into a pooled buffer and queues it.</summary>
  internal bool PostMessage(int peer, ReadOnlySpan<byte> payload)
  {
    var buffer = ArrayPool<byte>.Shared.Rent(Math.Max(1, payload.Length));
    payload.CopyTo(buffer);
    return PostMessage(peer, buffer, payload.Length);
  }

  internal static void CheckPayload(ReadOnlySpan<byte> message)
  {
    if (message.Length > RelayProtocol.MaxPayloadSize)
      throw new ArgumentException($"A message may be at most {RelayProtocol.MaxPayloadSize} bytes, not {message.Length}.", nameof(message));
  }

  internal static void CheckPeer(int peer)
  {
    if (peer < RelayProtocol.MinClientPeerId || peer > RelayProtocol.MaxClientPeerId)
      throw new ArgumentOutOfRangeException(nameof(peer), peer, "Client peer ids are 1-254.");
  }

  private void ReturnLent()
  {
    if (lent == null) return;
    ArrayPool<byte>.Shared.Return(lent);
    lent = null;
  }

  private void Drain()
  {
    while (inbox.TryDequeue(out var item))
      if (item.Buffer != null) ArrayPool<byte>.Shared.Return(item.Buffer);
  }

  private readonly record struct Pending(TransportEventType Type, int Peer, DisconnectReason Reason, byte[]? Buffer, int Length, string? Code);
}
