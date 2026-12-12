using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using LabGame.Net;

namespace LabGame.NetTests;

internal static class LoopbackTests
{
  public static IEnumerable<(string, Func<Task>)> All() =>
  [
    ("loopback: rooms, routing, kick, leave, host leave", Loopback),
    ("loopback: payload buffer reuse and receive limit", LoopbackLimits),
    ("latency: delay per direction, manual clock", LatencyBasics),
    ("latency: jitter keeps order, bounded delay", LatencyJitter),
    ("latency: host and client wrapped, round trip", LatencyRoundTrip),
  ];

  private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

  private static async Task Loopback()
  {
    var relay = new LoopbackRelay();
    using var host = new Endpoint(relay.CreateRoom(), "host");
    Check.Equal(0, (await host.WaitConnected()).Peer, "host id");
    string code = host.Transport.RoomCode!;
    using var a = new Endpoint(relay.JoinRoom(code.ToLowerInvariant()), "a");
    using var b = new Endpoint(relay.JoinRoom($" {code} "), "b");
    var c = new Endpoint(relay.JoinRoom(code), "c");
    using (var fifth = new Endpoint(relay.JoinRoom(code), "fifth")) await fifth.WaitDisconnected(DisconnectReason.RoomFull);
    using (var lost = new Endpoint(relay.JoinRoom("QQQQQ"), "lost")) await lost.WaitDisconnected(DisconnectReason.RoomNotFound);
    Check.Equal(1, (await a.WaitConnected()).Peer, "a id");
    Check.Equal(2, (await b.WaitConnected()).Peer, "b id");
    Check.Equal(3, (await c.WaitConnected()).Peer, "c id");
    for (int id = 1; id <= 3; id++)
    {
      int expected = id;
      await host.WaitFor(e => e.Type == TransportEventType.PeerJoined && e.Peer == expected, $"PeerJoined {id}");
    }

    a.Client.Send(Utf8("from a"));
    Check.Equal(1, (await host.WaitMessage("from a")).Peer, "sender id");
    host.Host.Send(2, Utf8("only b"));
    host.Host.Broadcast(Utf8("all"));
    foreach (var client in new[] { a, b, c }) await client.WaitMessage("all");
    Check.True(b.Messages().Select(m => m.Text).SequenceEqual(["only b", "all"]), "b's messages in order");
    Check.True(a.Messages().Select(m => m.Text).SequenceEqual(["all"]), "a only got the broadcast");
    Check.Throws<ArgumentException>(() => a.Client.Send(new byte[RelayProtocol.MaxPayloadSize + 1]), "oversized send");

    host.Host.Kick(2);
    await b.WaitDisconnected(DisconnectReason.Kicked);
    await host.WaitPeerLeft(2, DisconnectReason.Kicked);
    c.Dispose();
    await host.WaitPeerLeft(3, DisconnectReason.Left);
    using var d = new Endpoint(relay.JoinRoom(code), "d");
    Check.Equal(4, (await d.WaitConnected()).Peer, "ids are not reused");

    host.Dispose();
    await a.WaitDisconnected(DisconnectReason.HostLeft);
    await d.WaitDisconnected(DisconnectReason.HostLeft);
    Check.Equal(0, relay.RoomCount, "rooms after the host left");
  }

  private static Task LoopbackLimits()
  {
    var relay = new LoopbackRelay(maxReceiveQueueBytes: 64 * 1024);
    var host = relay.CreateRoom();
    host.TryReceive(out _);
    var a = relay.JoinRoom(host.RoomCode!);
    a.TryReceive(out var connected);
    Check.Equal(TransportEventType.Connected, connected.Type, "a connected");

    host.Send(1, Utf8("first"));
    host.Send(1, Utf8("second"));
    Check.True(a.TryReceive(out var first) && Encoding.UTF8.GetString(first.Payload) == "first", "first message");
    var copy = first.Payload.ToArray();
    Check.True(a.TryReceive(out var second) && Encoding.UTF8.GetString(second.Payload) == "second", "second message");
    Check.Equal("first", Encoding.UTF8.GetString(copy), "a copy outlives the next TryReceive");

    // A client that never drains is cut off instead of buffering forever.
    var chunk = new byte[8 * 1024];
    for (int i = 0; i < 20; i++) host.Broadcast(chunk);
    int messages = 0;
    TransportEvent e;
    while (a.TryReceive(out e) && e.Type == TransportEventType.Message) messages++;
    Check.Equal(TransportEventType.Disconnected, e.Type, "last event");
    Check.Equal(DisconnectReason.ReceiveQueueFull, e.Reason, "reason");
    Check.True(messages is > 0 and < 20, $"{messages} messages before the cut");
    bool sawLeft = false;
    while (host.TryReceive(out e)) sawLeft |= e.Type == TransportEventType.PeerLeft && e.Reason == DisconnectReason.SlowConsumer;
    Check.True(sawLeft, "host told the peer left as a slow consumer");
    host.Dispose();
    a.Dispose();
    return Task.CompletedTask;
  }

  private static Task LatencyBasics()
  {
    var clock = new ManualClock();
    var relay = new LoopbackRelay();
    var host = relay.CreateRoom();
    host.TryReceive(out _);
    var options = new LatencyOptions { Latency = TimeSpan.FromMilliseconds(50), Clock = clock };
    var client = LatencySimulator.Wrap(relay.JoinRoom(host.RoomCode!), options);

    Check.True(!client.TryReceive(out _), "Connected is delayed too");
    Check.Equal(TransportState.Connecting, client.State, "state before the delay");
    clock.Advance(49);
    Check.True(!client.TryReceive(out _), "not yet at 49 ms");
    clock.Advance(1);
    Check.True(client.TryReceive(out var e) && e.Type == TransportEventType.Connected, "Connected at 50 ms");
    Check.Equal(1, client.LocalPeerId, "own id");
    Check.Equal(host.RoomCode, client.RoomCode, "room code");

    Check.True(client.Send(Utf8("up")), "wrapped Send");
    Check.True(host.TryReceive(out e) && e.Type == TransportEventType.PeerJoined, "host saw the join at once (it is not wrapped)");
    Check.True(!host.TryReceive(out _), "message still on the wire");
    clock.Advance(50);
    client.TryReceive(out _);
    Check.True(host.TryReceive(out e) && Encoding.UTF8.GetString(e.Payload) == "up", "host got it after 50 ms");

    host.Send(1, Utf8("down"));
    // The delay starts when the wrapper is next polled, as a game polls every frame.
    Check.True(!client.TryReceive(out _), "down: not at 0 ms");
    clock.Advance(49);
    Check.True(!client.TryReceive(out _), "down: not at 49 ms");
    clock.Advance(1);
    Check.True(client.TryReceive(out e) && Encoding.UTF8.GetString(e.Payload) == "down", "down at 50 ms");

    host.Dispose();
    Check.True(!client.TryReceive(out _), "HostLeft delayed");
    clock.Advance(10);
    Check.True(!client.TryReceive(out _), "HostLeft still delayed at 10 ms");
    Check.Equal(TransportState.Connected, client.State, "still connected in the client's view");
    clock.Advance(40);
    Check.True(client.TryReceive(out e) && e.Type == TransportEventType.Disconnected && e.Reason == DisconnectReason.HostLeft, "HostLeft");
    Check.Equal(TransportState.Disconnected, client.State, "state");
    client.Dispose();
    return Task.CompletedTask;
  }

  private static Task LatencyJitter()
  {
    var clock = new ManualClock();
    var relay = new LoopbackRelay();
    var host = relay.CreateRoom();
    host.TryReceive(out _);
    var options = new LatencyOptions { Latency = TimeSpan.FromMilliseconds(80), Jitter = TimeSpan.FromMilliseconds(40), Seed = 5, Clock = clock };
    var client = LatencySimulator.Wrap(relay.JoinRoom(host.RoomCode!), options);
    client.TryReceive(out _);
    clock.Advance(200);
    Check.True(client.TryReceive(out var connected) && connected.Type == TransportEventType.Connected, "client connected");

    const int count = 2000;
    var sentAt = new long[count];
    var delays = new List<long>();
    int next = 0;
    var buffer = new byte[4];
    for (int t = 0; next < count || delays.Count < count; t++)
    {
      if (next < count && t % 2 == 0)
      {
        BitConverter.TryWriteBytes(buffer, next);
        sentAt[next++] = clock.Milliseconds;
        host.Send(1, buffer);
      }
      while (client.TryReceive(out var e))
      {
        Check.Equal(TransportEventType.Message, e.Type, "event type");
        int seq = BitConverter.ToInt32(e.Payload);
        Check.Equal(delays.Count, seq, "order");
        delays.Add(clock.Milliseconds - sentAt[seq]);
      }
      clock.Advance(1);
      Check.True(t < 100000, "jitter run finished");
    }
    Check.True(delays.Min() >= 40 && delays.Max() <= 120, $"delays within 80 +- 40 ms (saw {delays.Min()}-{delays.Max()})");
    Check.True(delays.Distinct().Count() > 20, "delays vary");
    Console.WriteLine($"      jitter: delay min {delays.Min()} / mean {delays.Average():0.0} / max {delays.Max()} ms over {count} in-order messages");
    client.Dispose();
    host.Dispose();
    return Task.CompletedTask;
  }

  private static Task LatencyRoundTrip()
  {
    var clock = new ManualClock();
    var relay = new LoopbackRelay();
    var host = LatencySimulator.Wrap(relay.CreateRoom(), new LatencyOptions { Latency = TimeSpan.FromMilliseconds(10), Clock = clock });
    host.TryReceive(out _);
    clock.Advance(10);
    Check.True(host.TryReceive(out _) && host.RoomCode != null, "host connected");
    var client = LatencySimulator.Wrap(relay.JoinRoom(host.RoomCode!), new LatencyOptions { Latency = TimeSpan.FromMilliseconds(40), Clock = clock });
    client.TryReceive(out _);
    host.TryReceive(out _);
    clock.Advance(50);
    while (host.TryReceive(out _)) { }
    client.TryReceive(out _);

    long start = clock.Milliseconds;
    client.Send(Utf8("ping"));
    long? pongAt = null;
    for (int i = 0; i < 1000 && pongAt == null; i++)
    {
      while (host.TryReceive(out var e))
        if (e.Type == TransportEventType.Message) host.Send(e.Peer, Utf8("pong"));
      while (client.TryReceive(out var e))
        if (e.Type == TransportEventType.Message) pongAt = clock.Milliseconds;
      clock.Advance(1);
    }
    // Client link 40 ms + host link 10 ms each way, plus up to 1 ms per hop of polling granularity.
    Check.True(pongAt - start is >= 100 and <= 102, $"round trip {pongAt - start} ms, expected 100");
    client.Dispose();
    host.Dispose();
    return Task.CompletedTask;
  }
}
