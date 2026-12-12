using System;
using LabGame.Net;

namespace LabGame.Relay;

/// <summary>Sustained rate and burst allowance of one connection's incoming traffic.</summary>
public readonly record struct RateLimit(double MessagesPerSecond, double BytesPerSecond, double BurstSeconds);

/// <summary>Limits of the relay. The defaults suit a small public instance (1 GB of RAM, see <see cref="MaxQueuedBytes"/>).</summary>
public sealed class RelayOptions
{
  public int MaxRooms { get; set; } = 250;

  /// <summary>WebSocket connections, hosts and peers together. Over it, newcomers are closed with ServerFull.</summary>
  public int MaxConnections { get; set; } = 1000;

  /// <summary>Peers besides the host.</summary>
  public int MaxPeersPerRoom { get; set; } = 3;

  /// <summary>Time from the WebSocket opening to a valid CreateRoom or JoinRoom.</summary>
  public TimeSpan HandshakeTimeout { get; set; } = TimeSpan.FromSeconds(10);

  /// <summary>Silence from a connection (heartbeats count) before it is closed with TimedOut.</summary>
  public TimeSpan IdleTimeout { get; set; } = TimeSpan.FromSeconds(30);

  /// <summary>A heartbeat goes to a connection that has been sent nothing for this long.</summary>
  public TimeSpan HeartbeatInterval { get; set; } = TimeSpan.FromSeconds(5);

  /// <summary>WebSocket-level ping (answered by the browser or ClientWebSocket itself), on top of the heartbeats.</summary>
  public TimeSpan KeepAliveInterval { get; set; } = TimeSpan.FromSeconds(15);

  /// <summary>No pong this long after a ping aborts the connection.</summary>
  public TimeSpan KeepAliveTimeout { get; set; } = TimeSpan.FromSeconds(15);

  /// <summary>After the relay closes a connection, how long it waits for the close handshake before aborting.</summary>
  public TimeSpan CloseTimeout { get; set; } = TimeSpan.FromSeconds(2);

  public TimeSpan WatchdogPeriod { get; set; } = TimeSpan.FromMilliseconds(250);

  /// <summary>
  /// Messages waiting to go out to one connection; over either limit it is closed with
  /// SlowConsumer. Keep both above one full host burst (<see cref="HostLimit"/>: 480 messages,
  /// 1 MB), or a legal burst could drop a healthy peer. Worst-case memory is about
  /// MaxConnections x MaxQueuedBytes, reached only if every connection stalls at once.
  /// </summary>
  public int MaxQueuedMessages { get; set; } = 512;

  public int MaxQueuedBytes { get; set; } = 1024 * 1024 + RelayProtocol.MaxDataFrameSize;

  /// <summary>Hosts send snapshots: 3 peers x 3 KB x 30 Hz is ~270 KB/s.</summary>
  public RateLimit HostLimit { get; set; } = new(240, 512 * 1024, 2);

  /// <summary>Peers send inputs: tens of bytes at 30 Hz.</summary>
  public RateLimit PeerLimit { get; set; } = new(120, 64 * 1024, 2);

  public int MaxPayloadSize => RelayProtocol.MaxPayloadSize;
}
