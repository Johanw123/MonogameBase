using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using LabGame.Net;
using LabGame.Relay;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LabGame.NetTests;

public sealed class CheckFailed(string message) : Exception(message);

public static class Check
{
  public static void True(bool condition, string what)
  {
    if (!condition) throw new CheckFailed(what);
  }

  public static void Equal<T>(T expected, T actual, string what)
  {
    if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new CheckFailed($"{what}: expected {expected}, got {actual}");
  }

  public static void Throws<TException>(Action action, string what) where TException : Exception
  {
    try
    {
      action();
    }
    catch (TException)
    {
      return;
    }
    catch (Exception e)
    {
      throw new CheckFailed($"{what}: expected {typeof(TException).Name}, got {e.GetType().Name}");
    }
    throw new CheckFailed($"{what}: expected {typeof(TException).Name}, nothing thrown");
  }
}

/// <summary>A copied event, safe to keep.</summary>
public readonly record struct Got(TransportEventType Type, int Peer, DisconnectReason Reason, byte[] Payload)
{
  public string Text => System.Text.Encoding.UTF8.GetString(Payload);
  public override string ToString() => Type != TransportEventType.Message ? $"{Type} {Peer} {Reason}"
    : Payload.Length <= 64 ? $"Message from {Peer}: '{Text}'" : $"Message from {Peer}: {Payload.Length} bytes";
}

/// <summary>Polls a transport and keeps copies of its events, so a test can wait for one.</summary>
public sealed class Endpoint(ITransport transport, string name) : IDisposable
{
  private readonly List<Got> events = new();
  private readonly HashSet<int> taken = new();

  public ITransport Transport { get; } = transport;
  public string Name { get; } = name;
  public IHostTransport Host => (IHostTransport)Transport;
  public IClientTransport Client => (IClientTransport)Transport;
  public IReadOnlyList<Got> All => events;

  public void Pump()
  {
    while (Transport.TryReceive(out var e)) events.Add(new Got(e.Type, e.Peer, e.Reason, e.Payload.ToArray()));
  }

  /// <summary>The next not yet taken event matching <paramref name="match"/>; earlier non-matching events stay for later waits.</summary>
  public async Task<Got> WaitFor(Func<Got, bool> match, string what, int timeoutMs = 5000)
  {
    var clock = Stopwatch.StartNew();
    while (true)
    {
      Pump();
      for (int i = 0; i < events.Count; i++)
      {
        if (taken.Contains(i) || !match(events[i])) continue;
        taken.Add(i);
        return events[i];
      }
      if (clock.ElapsedMilliseconds > timeoutMs)
        throw new CheckFailed($"{Name}: no {what} within {timeoutMs} ms; saw [{string.Join("; ", events)}]");
      await Task.Delay(2);
    }
  }

  public Task<Got> WaitConnected(int timeoutMs = 5000) =>
    WaitFor(e => e.Type == TransportEventType.Connected, "Connected", timeoutMs);

  public async Task WaitDisconnected(DisconnectReason reason, int timeoutMs = 5000)
  {
    var e = await WaitFor(e => e.Type == TransportEventType.Disconnected, $"Disconnected({reason})", timeoutMs);
    Check.Equal(reason, e.Reason, $"{Name} disconnect reason");
    Check.Equal(TransportState.Disconnected, Transport.State, $"{Name} state");
    Check.Equal(reason, Transport.DisconnectReason, $"{Name} DisconnectReason");
  }

  public Task<Got> WaitMessage(string text, int timeoutMs = 5000) =>
    WaitFor(e => e.Type == TransportEventType.Message && e.Text == text, $"message '{text}'", timeoutMs);

  public async Task WaitPeerLeft(int peer, DisconnectReason reason, int timeoutMs = 5000)
  {
    var e = await WaitFor(e => e.Type == TransportEventType.PeerLeft && e.Peer == peer, $"PeerLeft({peer})", timeoutMs);
    Check.Equal(reason, e.Reason, $"{Name}: reason peer {peer} left");
  }

  /// <summary>Messages received so far (taken or not).</summary>
  public List<Got> Messages()
  {
    Pump();
    return events.Where(e => e.Type == TransportEventType.Message).ToList();
  }

  public void Dispose() => Transport.Dispose();
}

/// <summary>The relay, in-process, on a free loopback port.</summary>
public sealed class TestRelay : IAsyncDisposable
{
  private readonly WebApplication app;

  private TestRelay(WebApplication app, int port)
  {
    this.app = app;
    Port = port;
    Url = new Uri($"ws://127.0.0.1:{port}{RelayProtocol.Path}");
  }

  public int Port { get; }
  public Uri Url { get; }
  public RelayServer Server => app.Services.GetRequiredService<RelayServer>();

  public static async Task<TestRelay> StartAsync(Action<RelayOptions>? configure = null)
  {
    var options = new RelayOptions();
    configure?.Invoke(options);
    var app = RelayApp.Build(options, new IPEndPoint(IPAddress.Loopback, 0), LogLevel.Warning);
    await app.StartAsync();
    var address = new Uri(app.Urls.First());
    return new TestRelay(app, address.Port);
  }

  public RelayTransport Transport(Action<RelayTransportOptions>? configure = null)
  {
    var options = new RelayTransportOptions();
    configure?.Invoke(options);
    return new RelayTransport(Url, options);
  }

  public async Task<Endpoint> Host(Action<RelayTransportOptions>? configure = null)
  {
    var host = new Endpoint(Transport(configure).CreateRoom(), "host");
    var e = await host.WaitConnected();
    Check.Equal(0, e.Peer, "host peer id");
    return host;
  }

  public async Task<Endpoint> Join(string code, string name, Action<RelayTransportOptions>? configure = null)
  {
    var client = new Endpoint(Transport(configure).JoinRoom(code), name);
    await client.WaitConnected();
    return client;
  }

  public async Task<string> Health()
  {
    using var http = new HttpClient();
    return (await http.GetStringAsync($"http://127.0.0.1:{Port}/health")).Trim();
  }

  /// <summary>Waits until the relay's counts settle (connections close asynchronously).</summary>
  public async Task WaitHealth(string expected, int timeoutMs = 5000)
  {
    var clock = Stopwatch.StartNew();
    string last;
    while ((last = await Health()) != expected)
    {
      if (clock.ElapsedMilliseconds > timeoutMs) throw new CheckFailed($"health: expected '{expected}', got '{last}'");
      await Task.Delay(20);
    }
  }

  public async ValueTask DisposeAsync()
  {
    await app.StopAsync();
    await app.DisposeAsync();
  }
}

/// <summary>A bare WebSocket for sending what the transport never would.</summary>
public sealed class RawSocket : IDisposable
{
  private readonly ClientWebSocket socket = new();

  public static async Task<RawSocket> Connect(Uri url)
  {
    var raw = new RawSocket();
    await raw.socket.ConnectAsync(url, CancellationToken.None);
    return raw;
  }

  public WebSocket Socket => socket;

  public Task Send(byte[] frame, WebSocketMessageType type = WebSocketMessageType.Binary, bool end = true) =>
    socket.SendAsync(frame, type, end, CancellationToken.None);

  public Task SendJoin(string code, string gameVersion = "labgame-dev") =>
    Send(RelayProtocol.JoinRoomFrame(RelayProtocol.Version, gameVersion, code));

  /// <summary>Reads the next message, or null on close.</summary>
  public async Task<byte[]?> Receive(int timeoutMs = 5000)
  {
    using var timeout = new CancellationTokenSource(timeoutMs);
    var buffer = new byte[RelayProtocol.MaxDataFrameSize + 16];
    int count = 0;
    while (true)
    {
      var result = await socket.ReceiveAsync(buffer.AsMemory(count), timeout.Token);
      if (result.MessageType == WebSocketMessageType.Close) return null;
      count += result.Count;
      if (result.EndOfMessage) return buffer.AsSpan(0, count).ToArray();
    }
  }

  /// <summary>Reads until the relay closes; returns the reason its close status stands for.</summary>
  public async Task<DisconnectReason> WaitClosed(int timeoutMs = 5000)
  {
    try
    {
      while (await Receive(timeoutMs) != null)
      {
      }
    }
    catch (OperationCanceledException)
    {
      throw new CheckFailed($"relay did not close the raw socket within {timeoutMs} ms");
    }
    catch (WebSocketException)
    {
      return DisconnectReason.ConnectionLost;
    }
    return RelayProtocol.FromCloseStatus(socket.CloseStatus);
  }

  public void Dispose()
  {
    socket.Abort();
    socket.Dispose();
  }
}

/// <summary>Time that moves only when told to.</summary>
public sealed class ManualClock : TimeProvider
{
  public long Milliseconds { get; private set; }
  public override long TimestampFrequency => 1000;
  public override long GetTimestamp() => Milliseconds;
  public void Advance(long milliseconds) => Milliseconds += milliseconds;
}
