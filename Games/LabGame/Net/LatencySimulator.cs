using System;
using System.Buffers;
using System.Collections.Generic;

namespace LabGame.Net;

/// <summary>Delay settings for <see cref="LatencySimulator"/>.</summary>
public sealed class LatencyOptions
{
  /// <summary>One-way delay, applied to what the wrapped transport sends and to what it receives. Round trip = 2x.</summary>
  public TimeSpan Latency { get; set; } = TimeSpan.FromMilliseconds(50);

  /// <summary>Each item's delay varies uniformly by up to this much either way, but never overtakes an earlier item (TCP keeps order).</summary>
  public TimeSpan Jitter { get; set; }

  public int Seed { get; set; } = 1;

  /// <summary>Time source; a test can pass its own to step time by hand.</summary>
  public TimeProvider Clock { get; set; } = TimeProvider.System;
}

/// <summary>
/// Wraps a transport so its traffic arrives late, with jitter and in order, as over a real
/// link. Wrap each client to model that client's link to the host (wrapping the host as well
/// adds both delays). Delayed sends go out when the wrapper is next used (<c>Send</c> or
/// <c>TryReceive</c>), so poll it every frame as usual. Disposing is immediate.
/// </summary>
public static class LatencySimulator
{
  public static IHostTransport Wrap(IHostTransport inner, LatencyOptions options) => new DelayedHost(inner, options);

  public static IClientTransport Wrap(IClientTransport inner, LatencyOptions options) => new DelayedClient(inner, options);

  private enum Kind : byte { Event, Send, Broadcast, Kick }

  private readonly record struct Item(long Due, Kind Kind, TransportEventType Type, int Peer, DisconnectReason Reason, byte[]? Buffer, int Length, string? Code);

  private abstract class Delayed : TransportBase
  {
    private readonly ITransport inner;
    private readonly TimeProvider clock;
    private readonly Random random;
    private readonly long latencyTicks, jitterTicks;
    private readonly Queue<Item> inbound = new(), outbound = new();
    private long lastInboundDue, lastOutboundDue;

    protected Delayed(ITransport inner, LatencyOptions options) : base(long.MaxValue)
    {
      this.inner = inner;
      clock = options.Clock;
      random = new Random(options.Seed);
      latencyTicks = (long)(options.Latency.TotalSeconds * clock.TimestampFrequency);
      jitterTicks = (long)(options.Jitter.TotalSeconds * clock.TimestampFrequency);
    }

    protected void Hold(Kind kind, int peer, ReadOnlySpan<byte> message)
    {
      Flush(clock.GetTimestamp());
      byte[]? buffer = null;
      if (kind != Kind.Kick)
      {
        buffer = ArrayPool<byte>.Shared.Rent(Math.Max(1, message.Length));
        message.CopyTo(buffer);
      }
      outbound.Enqueue(new Item(Due(ref lastOutboundDue), kind, default, peer, default, buffer, message.Length, null));
    }

    protected abstract void Forward(in Item item);

    protected override void Poll()
    {
      long now = clock.GetTimestamp();
      Flush(now);
      while (inner.TryReceive(out var e))
      {
        byte[]? buffer = null;
        if (e.Type == TransportEventType.Message)
        {
          buffer = ArrayPool<byte>.Shared.Rent(Math.Max(1, e.Payload.Length));
          e.Payload.CopyTo(buffer);
        }
        string? code = e.Type == TransportEventType.Connected ? inner.RoomCode : null;
        inbound.Enqueue(new Item(Due(ref lastInboundDue), Kind.Event, e.Type, e.Peer, e.Reason, buffer, e.Payload.Length, code));
      }
      while (inbound.TryPeek(out var item) && item.Due <= now)
      {
        inbound.Dequeue();
        switch (item.Type)
        {
          case TransportEventType.Connected: PostConnected(item.Peer, item.Code!); break;
          case TransportEventType.Disconnected: PostDisconnected(item.Reason); break;
          case TransportEventType.Message: PostMessage(item.Peer, item.Buffer!, item.Length); break;
          default: PostPeer(item.Type, item.Peer, item.Reason); break;
        }
      }
    }

    private void Flush(long now)
    {
      while (outbound.TryPeek(out var item) && item.Due <= now)
      {
        outbound.Dequeue();
        Forward(item);
        if (item.Buffer != null) ArrayPool<byte>.Shared.Return(item.Buffer);
      }
    }

    private long Due(ref long last)
    {
      long jitter = jitterTicks == 0 ? 0 : (long)((random.NextDouble() * 2 - 1) * jitterTicks);
      long due = Math.Max(clock.GetTimestamp() + latencyTicks + jitter, last);
      last = due;
      return due;
    }

    protected override void OnDispose()
    {
      inner.Dispose();
      foreach (var item in inbound)
        if (item.Buffer != null) ArrayPool<byte>.Shared.Return(item.Buffer);
      foreach (var item in outbound)
        if (item.Buffer != null) ArrayPool<byte>.Shared.Return(item.Buffer);
      inbound.Clear();
      outbound.Clear();
    }
  }

  private sealed class DelayedHost(IHostTransport inner, LatencyOptions options) : Delayed(inner, options), IHostTransport
  {
    public bool Send(int peer, ReadOnlySpan<byte> message)
    {
      CheckPeer(peer);
      CheckPayload(message);
      if (State != TransportState.Connected) return false;
      Hold(Kind.Send, peer, message);
      return true;
    }

    public bool Broadcast(ReadOnlySpan<byte> message)
    {
      CheckPayload(message);
      if (State != TransportState.Connected) return false;
      Hold(Kind.Broadcast, 0, message);
      return true;
    }

    public void Kick(int peer)
    {
      CheckPeer(peer);
      if (State == TransportState.Connected) Hold(Kind.Kick, peer, default);
    }

    protected override void Forward(in Item item)
    {
      switch (item.Kind)
      {
        case Kind.Send: inner.Send(item.Peer, item.Buffer.AsSpan(0, item.Length)); break;
        case Kind.Broadcast: inner.Broadcast(item.Buffer.AsSpan(0, item.Length)); break;
        case Kind.Kick: inner.Kick(item.Peer); break;
      }
    }
  }

  private sealed class DelayedClient(IClientTransport inner, LatencyOptions options) : Delayed(inner, options), IClientTransport
  {
    public bool Send(ReadOnlySpan<byte> message)
    {
      CheckPayload(message);
      if (State != TransportState.Connected) return false;
      Hold(Kind.Send, 0, message);
      return true;
    }

    protected override void Forward(in Item item) => inner.Send(item.Buffer.AsSpan(0, item.Length));
  }
}
