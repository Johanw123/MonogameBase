using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LabGame.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace LabGame.NetTests;

internal static class RelayTests
{
  public static IEnumerable<(string, Func<Task>)> All() =>
  [
    ("protocol: room codes and relay URLs", CodesAndUrls),
    ("relay: health endpoint, create room", HealthAndCreate),
    ("relay: join by code, lower case, spaces and dashes", JoinByCode),
    ("relay: wrong codes are RoomNotFound", WrongCode),
    ("relay: fifth peer gets RoomFull", RoomFull),
    ("relay: protocol and game version mismatch", VersionMismatch),
    ("relay: routing between host and clients", Routing),
    ("relay: order kept over 3000 messages each way", Ordering),
    ("relay: peer leaves, host kicks, ids not reused", PeerLeaveAndKick),
    ("relay: host leaves, room closes", HostLeave),
    ("relay: largest message passes, oversized frames close", Oversized),
    ("relay: malformed frames close the sender only", Malformed),
    ("relay: rate limits for clients and hosts", RateLimits),
    ("relay: handshake and idle timeouts, heartbeats keep alive", RelayTimeouts),
    ("relay: slow consumer dropped, others unaffected", SlowConsumer),
    ("relay: room and connection caps", Caps),
    ("relay: shutdown tells everyone", Shutdown),
    ("transport: relay silent or gone", ClientTimeouts),
    ("transport: relay unreachable", Unreachable),
  ];

  private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

  private static Task CodesAndUrls()
  {
    for (int i = 0; i < 1000; i++)
    {
      string code = RoomCode.Generate();
      Check.True(RoomCode.TryNormalize(code, out var same) && same == code, $"generated code {code} normalizes to itself");
    }
    Check.True(RoomCode.TryNormalize(" bcd-fg ", out var c) && c == "BCDFG", "lower case, spaces, dash");
    foreach (var bad in new[] { "", "BCDF", "BCDFGH", "ABCDE", "BCDF0", "BCDFI", "BCDFO", "BCDF1", "BČDFG" })
      Check.True(!RoomCode.TryNormalize(bad, out _), $"'{bad}' is not a code");

    Check.Equal("ws://localhost:8080/ws", RelayTransport.ParseUrl("http://localhost:8080").ToString(), "http, no path");
    Check.Equal("wss://relay.example.com/ws", RelayTransport.ParseUrl(" https://relay.example.com/ ").ToString(), "https");
    Check.Equal("ws://10.0.0.2:9000/custom", RelayTransport.ParseUrl("ws://10.0.0.2:9000/custom").ToString(), "own path kept");
    Check.Throws<ArgumentException>(() => RelayTransport.ParseUrl("ftp://x"), "ftp");
    Check.Throws<ArgumentException>(() => RelayTransport.ParseUrl("relay"), "no scheme");

    foreach (var reason in Enum.GetValues<DisconnectReason>().Where(r => r > DisconnectReason.Left))
      Check.Equal(reason, RelayProtocol.FromCloseStatus(RelayProtocol.ToCloseStatus(reason)), "close status round trip");
    Check.Equal(DisconnectReason.ConnectionLost, RelayProtocol.FromCloseStatus(WebSocketCloseStatus.InternalServerError), "unknown status");
    return Task.CompletedTask;
  }

  private static async Task HealthAndCreate()
  {
    await using var relay = await TestRelay.StartAsync();
    Check.Equal("ok rooms=0 connections=0", await relay.Health(), "health before");
    using var host = new Endpoint(relay.Transport().CreateRoom(), "host");
    Check.Equal(TransportState.Connecting, host.Transport.State, "state before connecting");
    Check.True(!host.Host.Broadcast(Utf8("early")), "Broadcast before Connected returns false");
    var connected = await host.WaitConnected();
    Check.Equal(0, connected.Peer, "host peer id");
    Check.Equal(0, host.Transport.LocalPeerId, "LocalPeerId");
    Check.Equal(TransportState.Connected, host.Transport.State, "state");
    string code = host.Transport.RoomCode!;
    Check.True(code.Length == RoomCode.Length && code.All(ch => RoomCode.Alphabet.Contains(ch)), $"room code '{code}' shape");
    await relay.WaitHealth("ok rooms=1 connections=1");
  }

  private static async Task JoinByCode()
  {
    await using var relay = await TestRelay.StartAsync();
    using var host = await relay.Host();
    string code = host.Transport.RoomCode!;
    using var a = await relay.Join(code, "a");
    using var b = await relay.Join($"  {code.ToLowerInvariant()} ", "b");
    using var c = await relay.Join($"{code[..2].ToLowerInvariant()}-{code[2..]}", "c");
    Check.Equal(1, a.Transport.LocalPeerId, "a id");
    Check.Equal(2, b.Transport.LocalPeerId, "b id");
    Check.Equal(3, c.Transport.LocalPeerId, "c id");
    Check.Equal(code, b.Transport.RoomCode, "room code as the joiner sees it");
    for (int id = 1; id <= 3; id++)
    {
      int expected = id;
      await host.WaitFor(e => e.Type == TransportEventType.PeerJoined && e.Peer == expected, $"PeerJoined {id}");
    }
    await relay.WaitHealth("ok rooms=1 connections=4");
  }

  private static async Task WrongCode()
  {
    await using var relay = await TestRelay.StartAsync();
    using var host = await relay.Host();
    string code = host.Transport.RoomCode!;
    string other;
    do other = RoomCode.Generate();
    while (other == code);
    foreach (var bad in new[] { other, other.ToLowerInvariant(), "hello", "", "BCDF", "ÅÄÖ12", new string('B', 200) })
    {
      using var client = new Endpoint(relay.Transport().JoinRoom(bad), $"join '{bad}'");
      await client.WaitDisconnected(DisconnectReason.RoomNotFound);
    }
    Check.True(host.Messages().Count == 0 && host.All.All(e => e.Type == TransportEventType.Connected), "host heard nothing");
  }

  private static async Task RoomFull()
  {
    await using var relay = await TestRelay.StartAsync();
    using var host = await relay.Host();
    string code = host.Transport.RoomCode!;
    var peers = new List<Endpoint>();
    for (int i = 0; i < 3; i++) peers.Add(await relay.Join(code, $"peer{i + 1}"));
    using (var fifth = new Endpoint(relay.Transport().JoinRoom(code), "fifth"))
      await fifth.WaitDisconnected(DisconnectReason.RoomFull);
    await Task.Delay(100);
    host.Pump();
    Check.Equal(3, host.All.Count(e => e.Type == TransportEventType.PeerJoined), "PeerJoined events");

    // A place frees up when someone leaves.
    peers[0].Dispose();
    await host.WaitPeerLeft(1, DisconnectReason.Left);
    using var late = await relay.Join(code, "late");
    Check.Equal(4, late.Transport.LocalPeerId, "late joiner's id");
    foreach (var peer in peers) peer.Dispose();
  }

  private static async Task VersionMismatch()
  {
    await using var relay = await TestRelay.StartAsync();
    using (var oldHost = new Endpoint(relay.Transport(o => o.ProtocolVersion = 99).CreateRoom(), "old host"))
      await oldHost.WaitDisconnected(DisconnectReason.VersionMismatch);

    using var host = await relay.Host(o => o.GameVersion = "labgame-1.0");
    string code = host.Transport.RoomCode!;
    using (var oldClient = new Endpoint(relay.Transport(o => o.ProtocolVersion = 0).JoinRoom(code), "old client"))
      await oldClient.WaitDisconnected(DisconnectReason.VersionMismatch);
    using (var newer = new Endpoint(relay.Transport(o => o.GameVersion = "labgame-1.1").JoinRoom(code), "newer build"))
      await newer.WaitDisconnected(DisconnectReason.GameVersionMismatch);
    using var same = await relay.Join(code, "same build", o => o.GameVersion = "labgame-1.0");
    Check.Equal(1, same.Transport.LocalPeerId, "matching build joins as peer 1");
  }

  private static async Task Routing()
  {
    await using var relay = await TestRelay.StartAsync();
    using var host = await relay.Host();
    string code = host.Transport.RoomCode!;
    using var a = await relay.Join(code, "a");
    using var b = await relay.Join(code, "b");
    var c = await relay.Join(code, "c");

    foreach (var client in new[] { a, b, c })
    {
      Check.True(client.Client.Send(Utf8($"hello from {client.Name}")), "client Send");
      var got = await host.WaitMessage($"hello from {client.Name}");
      Check.Equal(client.Transport.LocalPeerId, got.Peer, $"sender id of {client.Name}'s message");
    }

    Check.True(host.Host.Send(b.Transport.LocalPeerId, Utf8("only b")), "host Send");
    Check.True(host.Host.Broadcast(Utf8("everyone")), "host Broadcast");
    foreach (var client in new[] { a, b, c }) await client.WaitMessage("everyone");
    var bTexts = b.Messages().Select(m => m.Text).ToList();
    Check.True(bTexts.IndexOf("only b") is >= 0 and var i && i < bTexts.IndexOf("everyone"), "b got 'only b' before 'everyone'");
    foreach (var client in new[] { a, c })
      Check.True(!client.Messages().Any(m => m.Text == "only b"), $"{client.Name} did not get b's message");
    foreach (var client in new[] { a, b, c })
      Check.True(client.Messages().All(m => m.Peer == 0 && !m.Text.StartsWith("hello")), $"{client.Name} only heard the host");

    // A client cannot address another client, even with a hand-made frame.
    c.Dispose();
    await host.WaitPeerLeft(3, DisconnectReason.Left);
    using var raw = await RawSocket.Connect(relay.Url);
    await raw.SendJoin(code);
    var welcome = await raw.Receive();
    Check.True(welcome != null && welcome[0] == (byte)RelayMessageType.Welcome, "raw peer welcomed");
    byte rawId = welcome![1];
    await host.WaitFor(e => e.Type == TransportEventType.PeerJoined && e.Peer == rawId, "raw PeerJoined");
    await raw.Send([(byte)RelayMessageType.Data, 0, (byte)'o', (byte)'k']);
    Check.Equal((int)rawId, (await host.WaitMessage("ok")).Peer, "raw peer's message to the host");
    await raw.Send([(byte)RelayMessageType.Data, (byte)a.Transport.LocalPeerId, (byte)'x']);
    Check.Equal(DisconnectReason.ProtocolError, await raw.WaitClosed(), "relay's answer to client-to-client");
    await host.WaitPeerLeft(rawId, DisconnectReason.ProtocolError);
    host.Host.Broadcast(Utf8("marker"));
    await a.WaitMessage("marker");
    Check.True(!a.Messages().Any(m => m.Text == "x"), "a never got the client-to-client message");
  }

  private static async Task Ordering()
  {
    // A burst far beyond game traffic: lift the relay's rate and outbox limits.
    await using var relay = await TestRelay.StartAsync(o =>
    {
      o.HostLimit = new(1e6, 1e9, 2);
      o.PeerLimit = new(1e6, 1e9, 2);
      o.MaxQueuedMessages = 100_000;
      o.MaxQueuedBytes = 64 << 20;
    });
    Action<RelayTransportOptions> roomy = o => o.MaxSendQueueBytes = 64 << 20;
    using var host = await relay.Host(roomy);
    using var a = await relay.Join(host.Transport.RoomCode!, "a", roomy);
    const int count = 3000;
    var random = new Random(7);
    var buffer = new byte[2048];
    for (int i = 0; i < count; i++)
    {
      int size = 4 + random.Next(1200);
      BitConverter.TryWriteBytes(buffer, i);
      Check.True(host.Host.Send(a.Transport.LocalPeerId, buffer.AsSpan(0, size)), $"host Send {i}");
      Check.True(a.Client.Send(buffer.AsSpan(0, size)), $"client Send {i}");
    }
    await a.WaitFor(e => e.Type == TransportEventType.Message && BitConverter.ToInt32(e.Payload) == count - 1, "last message", 20000);
    await host.WaitFor(e => e.Type == TransportEventType.Message && BitConverter.ToInt32(e.Payload) == count - 1, "last message", 20000);
    foreach (var endpoint in new[] { a, host })
    {
      var sequence = endpoint.Messages().Select(m => BitConverter.ToInt32(m.Payload)).ToList();
      Check.True(sequence.SequenceEqual(Enumerable.Range(0, count)), $"{endpoint.Name} got 0..{count - 1} in order");
    }
  }

  private static async Task PeerLeaveAndKick()
  {
    await using var relay = await TestRelay.StartAsync();
    using var host = await relay.Host();
    string code = host.Transport.RoomCode!;
    var a = await relay.Join(code, "a");
    using var b = await relay.Join(code, "b");

    a.Dispose();
    Check.Equal(TransportState.Disconnected, a.Transport.State, "disposed transport state");
    Check.Equal(DisconnectReason.Left, a.Transport.DisconnectReason, "disposed transport reason");
    Check.True(!a.Transport.TryReceive(out _), "nothing after Dispose");
    await host.WaitPeerLeft(1, DisconnectReason.Left);

    host.Host.Kick(b.Transport.LocalPeerId);
    await b.WaitDisconnected(DisconnectReason.Kicked);
    await host.WaitPeerLeft(2, DisconnectReason.Kicked);
    Check.True(!b.Client.Send(Utf8("after kick")), "Send after disconnect returns false");

    using var d = await relay.Join(code, "d");
    Check.Equal(3, d.Transport.LocalPeerId, "new peer gets a fresh id");
    host.Host.Send(1, Utf8("to a ghost"));
    host.Host.Broadcast(Utf8("still here"));
    await d.WaitMessage("still here");
    Check.True(!d.Messages().Any(m => m.Text == "to a ghost"), "message for a departed id went nowhere");
    await relay.WaitHealth("ok rooms=1 connections=2");
  }

  private static async Task HostLeave()
  {
    await using var relay = await TestRelay.StartAsync();
    var host = await relay.Host();
    string code = host.Transport.RoomCode!;
    using var a = await relay.Join(code, "a");
    using var b = await relay.Join(code, "b");
    host.Dispose();
    await a.WaitDisconnected(DisconnectReason.HostLeft);
    await b.WaitDisconnected(DisconnectReason.HostLeft);
    using (var late = new Endpoint(relay.Transport().JoinRoom(code), "late"))
      await late.WaitDisconnected(DisconnectReason.RoomNotFound);
    await relay.WaitHealth("ok rooms=0 connections=0");
  }

  private static async Task Oversized()
  {
    await using var relay = await TestRelay.StartAsync();
    using var host = await relay.Host();
    string code = host.Transport.RoomCode!;
    using var a = await relay.Join(code, "a");
    var tooBig = new byte[RelayProtocol.MaxPayloadSize + 1];
    Check.Throws<ArgumentException>(() => a.Client.Send(tooBig), "client Send over the limit");
    Check.Throws<ArgumentException>(() => host.Host.Broadcast(tooBig), "host Broadcast over the limit");
    Check.Throws<ArgumentOutOfRangeException>(() => host.Host.Send(255, Utf8("x")), "host Send to 255");

    var largest = new byte[RelayProtocol.MaxPayloadSize];
    new Random(3).NextBytes(largest);
    host.Host.Broadcast(largest);
    a.Client.Send(largest);
    await a.WaitFor(e => e.Type == TransportEventType.Message && e.Payload.AsSpan().SequenceEqual(largest), "largest message");
    await host.WaitFor(e => e.Type == TransportEventType.Message && e.Payload.AsSpan().SequenceEqual(largest), "largest message");

    using (var raw = await RawSocket.Connect(relay.Url))
    {
      await raw.SendJoin(code);
      byte id = (await raw.Receive())![1];
      var frame = new byte[RelayProtocol.MaxDataFrameSize + 1];
      frame[0] = (byte)RelayMessageType.Data;
      await raw.Send(frame);
      Check.Equal(DisconnectReason.MessageTooLarge, await raw.WaitClosed(), "oversized data frame");
      await host.WaitPeerLeft(id, DisconnectReason.MessageTooLarge);
    }
    using (var raw = await RawSocket.Connect(relay.Url))
    {
      var frame = new byte[RelayProtocol.MaxHandshakeFrameSize + 1];
      frame[0] = (byte)RelayMessageType.CreateRoom;
      await raw.Send(frame);
      Check.Equal(DisconnectReason.MessageTooLarge, await raw.WaitClosed(), "oversized handshake");
    }
    await relay.WaitHealth("ok rooms=1 connections=2");
  }

  private static async Task Malformed()
  {
    await using var relay = await TestRelay.StartAsync();
    var create = RelayProtocol.CreateRoomFrame(RelayProtocol.Version, "labgame-dev");
    var beforeHandshake = new (string Name, byte[] Frame, WebSocketMessageType Type)[]
    {
      ("text frame", Utf8("hello"), WebSocketMessageType.Text),
      ("empty frame", [], WebSocketMessageType.Binary),
      ("truncated join", [(byte)RelayMessageType.JoinRoom, 1], WebSocketMessageType.Binary),
      ("data before handshake", [(byte)RelayMessageType.Data, 0, 1, 2], WebSocketMessageType.Binary),
      ("empty game version", [(byte)RelayMessageType.CreateRoom, 1, 0, 0], WebSocketMessageType.Binary),
      ("control bytes in game version", [(byte)RelayMessageType.CreateRoom, 1, 0, 2, 7, 8], WebSocketMessageType.Binary),
      ("length past the end", [(byte)RelayMessageType.CreateRoom, 1, 0, 50, 65], WebSocketMessageType.Binary),
      ("trailing garbage", [.. create, 9], WebSocketMessageType.Binary),
      ("unknown type", [0x7f, 1, 0], WebSocketMessageType.Binary),
    };
    foreach (var (name, frame, type) in beforeHandshake)
    {
      using var raw = await RawSocket.Connect(relay.Url);
      await raw.Send(frame, type);
      Check.Equal(DisconnectReason.ProtocolError, await raw.WaitClosed(), name);
    }

    var afterHandshake = new (string Name, byte[] Frame)[]
    {
      ("unknown type after handshake", [0x7f]),
      ("heartbeat with a payload", [(byte)RelayMessageType.Heartbeat, 1]),
      ("second handshake", create),
      ("data without a peer byte", [(byte)RelayMessageType.Data]),
      ("kick without a peer", [(byte)RelayMessageType.Kick]),
    };
    foreach (var (name, frame) in afterHandshake)
    {
      using var raw = await RawSocket.Connect(relay.Url);
      await raw.Send(create);
      Check.True((await raw.Receive())?[0] == (byte)RelayMessageType.Welcome, "raw host welcomed");
      await raw.Send(frame);
      Check.Equal(DisconnectReason.ProtocolError, await raw.WaitClosed(), name);
    }

    // A real room survives a peer that misbehaves, and a non-host cannot kick.
    using var host = await relay.Host();
    using var a = await relay.Join(host.Transport.RoomCode!, "a");
    using (var raw = await RawSocket.Connect(relay.Url))
    {
      await raw.SendJoin(host.Transport.RoomCode!);
      byte id = (await raw.Receive())![1];
      await raw.Send([(byte)RelayMessageType.Kick, (byte)a.Transport.LocalPeerId]);
      Check.Equal(DisconnectReason.ProtocolError, await raw.WaitClosed(), "kick from a client");
      await host.WaitPeerLeft(id, DisconnectReason.ProtocolError);
    }
    host.Host.Broadcast(Utf8("fine"));
    await a.WaitMessage("fine");

    // Fragmented frames are reassembled.
    using (var raw = await RawSocket.Connect(relay.Url))
    {
      await raw.Send(create[..3], end: false);
      await raw.Send(create[3..]);
      Check.True((await raw.Receive())?[0] == (byte)RelayMessageType.Welcome, "fragmented CreateRoom accepted");
    }
    await relay.WaitHealth("ok rooms=1 connections=2");
  }

  private static async Task RateLimits()
  {
    await using var relay = await TestRelay.StartAsync();
    using var host = await relay.Host();
    using var a = await relay.Join(host.Transport.RoomCode!, "a");
    for (int i = 0; i < 1000; i++) a.Client.Send(Utf8($"spam {i}"));
    await a.WaitDisconnected(DisconnectReason.RateLimited);
    await host.WaitPeerLeft(1, DisconnectReason.RateLimited);
    int delivered = host.Messages().Count;
    Check.True(delivered is >= 200 and < 1000, $"the burst allowance got through before the cut ({delivered} delivered)");

    using var b = await relay.Join(host.Transport.RoomCode!, "b");
    for (int i = 0; i < 2000; i++) host.Host.Broadcast(Utf8($"flood {i}"));
    await host.WaitDisconnected(DisconnectReason.RateLimited);
    await b.WaitDisconnected(DisconnectReason.HostLeft);
  }

  private static async Task RelayTimeouts()
  {
    await using var relay = await TestRelay.StartAsync(o =>
    {
      o.HandshakeTimeout = TimeSpan.FromMilliseconds(500);
      o.IdleTimeout = TimeSpan.FromMilliseconds(1000);
      o.HeartbeatInterval = TimeSpan.FromMilliseconds(300);
      o.WatchdogPeriod = TimeSpan.FromMilliseconds(50);
    });
    var clock = Stopwatch.StartNew();
    using (var raw = await RawSocket.Connect(relay.Url))
    {
      Check.Equal(DisconnectReason.TimedOut, await raw.WaitClosed(3000), "no handshake");
      Check.True(clock.ElapsedMilliseconds is >= 400 and < 2000, $"handshake timeout took {clock.ElapsedMilliseconds} ms");
    }

    using (var raw = await RawSocket.Connect(relay.Url))
    {
      await raw.Send(RelayProtocol.CreateRoomFrame(RelayProtocol.Version, "labgame-dev"));
      clock.Restart();
      int heartbeats = 0;
      byte[]? frame;
      try
      {
        while ((frame = await raw.Receive(3000)) != null)
          if (frame[0] == (byte)RelayMessageType.Heartbeat) heartbeats++;
      }
      catch (WebSocketException)
      {
      }
      Check.Equal(DisconnectReason.TimedOut, RelayProtocol.FromCloseStatus(raw.Socket.CloseStatus), "silent host");
      Check.True(clock.ElapsedMilliseconds is >= 900 and < 2500, $"idle timeout took {clock.ElapsedMilliseconds} ms");
      Check.True(heartbeats >= 2, $"relay sent heartbeats while waiting ({heartbeats})");
    }

    // The transport's own heartbeats keep a quiet room open well past the idle timeout.
    Action<RelayTransportOptions> quick = o => o.HeartbeatInterval = TimeSpan.FromMilliseconds(200);
    using var host = await relay.Host(quick);
    using var a = await relay.Join(host.Transport.RoomCode!, "a", quick);
    await Task.Delay(3000);
    host.Pump();
    a.Pump();
    Check.Equal(TransportState.Connected, host.Transport.State, "quiet host after 3 s");
    Check.Equal(TransportState.Connected, a.Transport.State, "quiet client after 3 s");
    host.Host.Broadcast(Utf8("awake"));
    await a.WaitMessage("awake");
  }

  private static async Task SlowConsumer()
  {
    await using var relay = await TestRelay.StartAsync(o => o.HostLimit = new(1e6, 1e10, 2));
    using var host = await relay.Host(o => o.MaxSendQueueBytes = 256 << 20);
    string code = host.Transport.RoomCode!;
    using var a = await relay.Join(code, "a", o => o.MaxReceiveQueueBytes = 256 << 20);
    using var raw = await RawSocket.Connect(relay.Url);
    await raw.SendJoin(code);
    byte rawId = (await raw.Receive())![1];
    await host.WaitFor(e => e.Type == TransportEventType.PeerJoined && e.Peer == rawId, "raw PeerJoined");

    // The raw peer never reads again: TCP buffers fill, then its relay outbox, then it is dropped.
    var chunk = new byte[32 * 1024];
    var clock = Stopwatch.StartNew();
    int sent = 0;
    while (!host.All.Any(e => e.Type == TransportEventType.PeerLeft && e.Peer == rawId))
    {
      Check.True(clock.ElapsedMilliseconds < 20000, $"slow peer still there after {sent} x 32 KB");
      Check.True(host.Host.Broadcast(chunk), "host Broadcast");
      sent++;
      // About 50 MB/s: fills the stalled peer's buffers in a second or so, well within what the fast one drains.
      if (sent % 2 == 0)
      {
        a.Messages();
        await Task.Delay(1);
      }
      host.Pump();
    }
    await host.WaitPeerLeft(rawId, DisconnectReason.SlowConsumer);
    host.Host.Broadcast(Utf8("after"));
    await a.WaitMessage("after", 10000);
    Check.Equal(sent, a.Messages().Count(m => m.Payload.Length == chunk.Length), "fast client got every chunk");
    Check.Equal(TransportState.Connected, a.Transport.State, "fast client still connected");
    Console.WriteLine($"      slow peer dropped after {sent} x 32 KB ({sent * 32 / 1024.0:0.0} MB) in {clock.ElapsedMilliseconds} ms");
  }

  private static async Task Caps()
  {
    await using var relay = await TestRelay.StartAsync(o =>
    {
      o.MaxRooms = 2;
      o.MaxConnections = 4;
    });
    using var h1 = await relay.Host();
    using var h2 = await relay.Host();
    using (var h3 = new Endpoint(relay.Transport().CreateRoom(), "third host"))
      await h3.WaitDisconnected(DisconnectReason.ServerFull);
    await relay.WaitHealth("ok rooms=2 connections=2");
    using var a = await relay.Join(h1.Transport.RoomCode!, "a");
    using var b = await relay.Join(h1.Transport.RoomCode!, "b");
    using (var c = new Endpoint(relay.Transport().JoinRoom(h2.Transport.RoomCode!), "fifth connection"))
      await c.WaitDisconnected(DisconnectReason.ServerFull);
    await relay.WaitHealth("ok rooms=2 connections=4");
  }

  private static async Task Shutdown()
  {
    var relay = await TestRelay.StartAsync();
    using var host = await relay.Host();
    using var a = await relay.Join(host.Transport.RoomCode!, "a");
    var stopping = relay.DisposeAsync();
    await host.WaitDisconnected(DisconnectReason.ServerShutdown);
    await a.WaitDisconnected(DisconnectReason.ServerShutdown);
    await stopping;
  }

  /// <summary>A fake relay that answers the handshake (or not) and then says nothing at all.</summary>
  private static async Task<WebApplication> SilentRelay(bool welcome)
  {
    var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions());
    builder.Logging.ClearProviders();
    builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0));
    var app = builder.Build();
    app.UseWebSockets();
    app.Map(RelayProtocol.Path, async context =>
    {
      using var socket = await context.WebSockets.AcceptWebSocketAsync();
      var buffer = new byte[1024];
      try
      {
        await socket.ReceiveAsync(buffer, CancellationToken.None);
        if (welcome) await socket.SendAsync(RelayProtocol.WelcomeFrame(0, "BBBBB"), WebSocketMessageType.Binary, true, CancellationToken.None);
        while (true)
        {
          var result = await socket.ReceiveAsync(buffer, CancellationToken.None);
          if (result.MessageType == WebSocketMessageType.Close) return;
        }
      }
      catch (Exception)
      {
      }
    });
    await app.StartAsync();
    return app;
  }

  private static async Task ClientTimeouts()
  {
    Action<RelayTransportOptions> quick = o =>
    {
      o.ConnectTimeout = TimeSpan.FromMilliseconds(800);
      o.ReceiveTimeout = TimeSpan.FromMilliseconds(800);
      o.HeartbeatInterval = TimeSpan.FromMilliseconds(200);
    };
    foreach (bool welcome in new[] { false, true })
    {
      var fake = await SilentRelay(welcome);
      try
      {
        var url = RelayTransport.ParseUrl(fake.Urls.First());
        var options = new RelayTransportOptions();
        quick(options);
        using var host = new Endpoint(new RelayTransport(url, options).CreateRoom(), welcome ? "welcomed host" : "unanswered host");
        var clock = Stopwatch.StartNew();
        if (welcome) await host.WaitConnected();
        await host.WaitDisconnected(DisconnectReason.TimedOut, 5000);
        Check.True(clock.ElapsedMilliseconds is >= 700 and < 2500, $"{host.Name} timed out after {clock.ElapsedMilliseconds} ms");
      }
      finally
      {
        await fake.StopAsync();
        await fake.DisposeAsync();
      }
    }
  }

  private static async Task Unreachable()
  {
    int port;
    using (var probe = new TcpListener(IPAddress.Loopback, 0))
    {
      probe.Start();
      port = ((IPEndPoint)probe.LocalEndpoint).Port;
    }
    var clock = Stopwatch.StartNew();
    using (var host = new Endpoint(new RelayTransport(new Uri($"ws://127.0.0.1:{port}/ws")).CreateRoom(), "closed port"))
      await host.WaitDisconnected(DisconnectReason.RelayUnreachable);
    Check.True(clock.ElapsedMilliseconds < 2000, $"refused connection noticed in {clock.ElapsedMilliseconds} ms");

    await using var relay = await TestRelay.StartAsync();
    using (var host = new Endpoint(new RelayTransport(new Uri($"ws://127.0.0.1:{relay.Port}/nope")).CreateRoom(), "wrong path"))
      await host.WaitDisconnected(DisconnectReason.RelayUnreachable);
    using (var host = new Endpoint(new RelayTransport(new Uri($"ws://does-not-exist.invalid/ws")).CreateRoom(), "unknown host"))
      await host.WaitDisconnected(DisconnectReason.RelayUnreachable, 12000);
  }
}
