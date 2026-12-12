using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using LabGame.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace LabGame.Relay;

/// <summary>A host and its peers. Membership changes under the server lock; routing reads the slots without it.</summary>
internal sealed class Room
{
  private readonly RelayConnection?[] slots;
  private byte lastPeerId;

  public Room(string code, string gameVersion, RelayConnection host, int maxPeers)
  {
    Code = code;
    GameVersion = gameVersion;
    Host = host;
    slots = new RelayConnection?[maxPeers];
  }

  public string Code { get; }
  public string GameVersion { get; }
  public RelayConnection Host { get; }
  public bool Closed { get; set; }
  public int PeerCount { get; private set; }

  public bool IsFull => PeerCount == slots.Length;

  /// <summary>Ids count up so a message meant for a peer that just left cannot reach a newcomer.</summary>
  public byte NextPeerId()
  {
    do lastPeerId = (byte)(lastPeerId % RelayProtocol.MaxClientPeerId + 1);
    while (Find(lastPeerId) != null);
    return lastPeerId;
  }

  public void Add(RelayConnection peer)
  {
    int free = Array.IndexOf(slots, null);
    Volatile.Write(ref slots[free], peer);
    PeerCount++;
  }

  public bool Remove(RelayConnection peer)
  {
    int index = Array.IndexOf(slots, peer);
    if (index < 0) return false;
    Volatile.Write(ref slots[index], null);
    PeerCount--;
    return true;
  }

  public RelayConnection? Find(byte peerId)
  {
    for (int i = 0; i < slots.Length; i++)
    {
      var peer = Volatile.Read(ref slots[i]);
      if (peer != null && peer.PeerId == peerId) return peer;
    }
    return null;
  }

  public RelayConnection? Slot(int index) => Volatile.Read(ref slots[index]);
  public int SlotCount => slots.Length;
}

/// <summary>Rooms, routing and the watchdog. One per process.</summary>
public sealed class RelayServer : IDisposable
{
  internal static readonly byte[] HeartbeatFrame = [(byte)RelayMessageType.Heartbeat];

  private readonly RelayOptions options;
  private readonly ILogger logger;
  private readonly object gate = new();
  private readonly Dictionary<string, Room> rooms = new();
  private readonly ConcurrentDictionary<RelayConnection, byte> connections = new();
  private readonly CancellationTokenSource stop = new();
  private int connectionCount;
  private volatile bool stopping;

  public RelayServer(RelayOptions options, ILogger<RelayServer> logger)
  {
    this.options = options;
    this.logger = logger;
    _ = WatchdogAsync();
  }

  public RelayOptions Options => options;

  public int ConnectionCount => Volatile.Read(ref connectionCount);

  public int RoomCount
  {
    get
    {
      lock (gate) return rooms.Count;
    }
  }

  public string HealthText() => $"ok rooms={RoomCount} connections={ConnectionCount}\n";

  public async Task AcceptAsync(HttpContext context)
  {
    if (!context.WebSockets.IsWebSocketRequest)
    {
      context.Response.StatusCode = StatusCodes.Status400BadRequest;
      await context.Response.WriteAsync("LabGame relay: WebSocket connections only.\n").ConfigureAwait(false);
      return;
    }
    if (stopping)
    {
      context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
      return;
    }

    int count = Interlocked.Increment(ref connectionCount);
    RelayConnection? connection = null;
    try
    {
      using var socket = await context.WebSockets.AcceptWebSocketAsync(new WebSocketAcceptContext
      {
        DangerousEnableCompression = false,
        KeepAliveInterval = options.KeepAliveInterval,
        KeepAliveTimeout = options.KeepAliveTimeout,
      }).ConfigureAwait(false);
      string remote = $"{context.Connection.RemoteIpAddress}:{context.Connection.RemotePort}";
      connection = new RelayConnection(this, socket, options, remote);
      connections.TryAdd(connection, 0);
      // Accepted first so the newcomer learns why it is turned away.
      if (count > options.MaxConnections) connection.Close(DisconnectReason.ServerFull);
      else if (stopping) connection.Close(DisconnectReason.ServerShutdown);
      await connection.RunAsync().ConfigureAwait(false);
    }
    catch (Exception e)
    {
      logger.LogDebug(e, "Connection failed");
    }
    finally
    {
      if (connection != null) connections.TryRemove(connection, out _);
      Interlocked.Decrement(ref connectionCount);
    }
  }

  /// <summary>One complete frame from <paramref name="from"/>.</summary>
  /// <returns>None, or why the connection must close.</returns>
  internal DisconnectReason Handle(RelayConnection from, ReadOnlySpan<byte> frame)
  {
    if (frame.IsEmpty) return DisconnectReason.ProtocolError;
    var room = from.Room;
    if (room == null) return Handshake(from, frame);

    switch ((RelayMessageType)frame[0])
    {
      case RelayMessageType.Heartbeat:
        return frame.Length == 1 ? DisconnectReason.None : DisconnectReason.ProtocolError;

      case RelayMessageType.Data when frame.Length >= RelayProtocol.DataHeaderSize:
        if (from.IsHost)
        {
          byte target = frame[1];
          if (target == RelayProtocol.BroadcastPeerId)
          {
            for (int i = 0; i < room.SlotCount; i++) room.Slot(i)?.Send(frame, RelayProtocol.HostPeerId);
          }
          else
          {
            // A peer that already left is not an error: the host has not heard yet.
            room.Find(target)?.Send(frame, RelayProtocol.HostPeerId);
          }
          return DisconnectReason.None;
        }
        // Peers talk to the host only.
        if (frame[1] != RelayProtocol.HostPeerId) return DisconnectReason.ProtocolError;
        if (!room.Closed && !from.IsClosing) room.Host.Send(frame, from.PeerId);
        return DisconnectReason.None;

      case RelayMessageType.Kick when from.IsHost && frame.Length == 2:
        room.Find(frame[1])?.Close(DisconnectReason.Kicked);
        return DisconnectReason.None;

      default:
        return DisconnectReason.ProtocolError;
    }
  }

  private DisconnectReason Handshake(RelayConnection from, ReadOnlySpan<byte> frame)
  {
    if (!RelayProtocol.TryParseHandshake(frame, out var type, out ushort version, out string gameVersion, out string? codeText))
      return DisconnectReason.ProtocolError;
    if (version != RelayProtocol.Version)
    {
      logger.LogInformation("{Remote} refused: protocol version {Version}, relay speaks {Ours}", from.Remote, version, RelayProtocol.Version);
      return DisconnectReason.VersionMismatch;
    }

    if (type == RelayMessageType.CreateRoom)
    {
      Room room;
      lock (gate)
      {
        if (stopping) return DisconnectReason.ServerShutdown;
        if (rooms.Count >= options.MaxRooms)
        {
          logger.LogWarning("{Remote} refused: room limit {Max} reached", from.Remote, options.MaxRooms);
          return DisconnectReason.ServerFull;
        }
        string code;
        do code = RoomCode.Generate();
        while (rooms.ContainsKey(code));
        room = new Room(code, gameVersion, from, options.MaxPeersPerRoom);
        from.Send(RelayProtocol.WelcomeFrame(RelayProtocol.HostPeerId, code));
        from.JoinedRoom(room, RelayProtocol.HostPeerId, isHost: true);
        rooms.Add(code, room);
      }
      logger.LogInformation("Room {Code} created by {Remote} ({GameVersion})", room.Code, from.Remote, gameVersion);
      return DisconnectReason.None;
    }

    if (!RoomCode.TryNormalize(codeText, out string? normalized)) return DisconnectReason.RoomNotFound;
    lock (gate)
    {
      if (!rooms.TryGetValue(normalized, out var room) || room.Closed) return Refuse(DisconnectReason.RoomNotFound);
      if (room.GameVersion != gameVersion) return Refuse(DisconnectReason.GameVersionMismatch);
      if (room.IsFull) return Refuse(DisconnectReason.RoomFull);
      byte id = room.NextPeerId();
      // Welcome is queued before the peer becomes routable, so it is always its first message.
      from.Send(RelayProtocol.WelcomeFrame(id, room.Code));
      from.JoinedRoom(room, id, isHost: false);
      room.Add(from);
      room.Host.Send([(byte)RelayMessageType.PeerJoined, id]);
      logger.LogInformation("Room {Code}: peer {Id} joined from {Remote}", room.Code, id, from.Remote);
      return DisconnectReason.None;
    }

    DisconnectReason Refuse(DisconnectReason reason)
    {
      logger.LogInformation("{Remote} could not join {Code}: {Reason}", from.Remote, normalized, reason);
      return reason;
    }
  }

  /// <summary>A connection started closing: take it out of its room and tell whoever needs to know.</summary>
  internal void OnClosing(RelayConnection connection, DisconnectReason reason)
  {
    var room = connection.Room;
    if (room == null) return;
    RelayConnection[]? orphans = null;
    lock (gate)
    {
      if (connection.IsHost)
      {
        if (room.Closed) return;
        room.Closed = true;
        rooms.Remove(room.Code);
        orphans = new RelayConnection[room.PeerCount];
        int n = 0;
        for (int i = 0; i < room.SlotCount; i++)
          if (room.Slot(i) is { } peer)
          {
            orphans[n++] = peer;
            room.Remove(peer);
          }
      }
      else if (room.Remove(connection) && !room.Closed)
      {
        room.Host.Send([(byte)RelayMessageType.PeerLeft, connection.PeerId, (byte)reason]);
      }
    }
    if (orphans != null)
    {
      logger.LogInformation("Room {Code} closed: host {Reason}", room.Code, reason);
      var peerReason = reason == DisconnectReason.ServerShutdown ? DisconnectReason.ServerShutdown : DisconnectReason.HostLeft;
      foreach (var peer in orphans) peer.Close(peerReason);
    }
    else if (reason is not (DisconnectReason.Left or DisconnectReason.HostLeft))
    {
      logger.LogInformation("Room {Code}: peer {Id} closed: {Reason}", room.Code, connection.PeerId, reason);
    }
  }

  /// <summary>Tells every connection the relay is going away; called when the app stops.</summary>
  public void Shutdown()
  {
    stopping = true;
    foreach (var connection in connections.Keys) connection.Close(DisconnectReason.ServerShutdown);
  }

  private async Task WatchdogAsync()
  {
    using var timer = new PeriodicTimer(options.WatchdogPeriod);
    try
    {
      while (await timer.WaitForNextTickAsync(stop.Token).ConfigureAwait(false))
      {
        long now = Environment.TickCount64;
        foreach (var connection in connections.Keys)
        {
          try
          {
            connection.Tick(now);
          }
          catch (Exception e)
          {
            logger.LogError(e, "Watchdog failed on {Remote}", connection.Remote);
          }
        }
      }
    }
    catch (OperationCanceledException)
    {
    }
  }

  public void Dispose()
  {
    stop.Cancel();
    stop.Dispose();
  }
}
