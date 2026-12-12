using System;
using System.Collections.Generic;

namespace LabGame.Net;

/// <summary>
/// An in-process stand-in for the relay: rooms, codes, peer ids, routing, kicks and the same
/// disconnect reasons, with messages handed over in memory (copied, so senders may reuse
/// their buffers). Delivery is instant; wrap the transports with <see cref="LatencySimulator"/>
/// for a network-like delay. Thread-safe, but each transport, as always, belongs to one thread.
/// </summary>
public sealed class LoopbackRelay : ITransportFactory
{
  private readonly object gate = new();
  private readonly Dictionary<string, Room> rooms = new();
  private readonly int maxPeers;
  private readonly long maxReceiveQueueBytes;

  /// <param name="maxPeersPerRoom">Peers besides the host, as on the relay.</param>
  /// <param name="maxReceiveQueueBytes">Per transport, as <see cref="RelayTransportOptions.MaxReceiveQueueBytes"/>.</param>
  public LoopbackRelay(int maxPeersPerRoom = 3, long maxReceiveQueueBytes = 4 << 20)
  {
    maxPeers = maxPeersPerRoom;
    this.maxReceiveQueueBytes = maxReceiveQueueBytes;
  }

  public int RoomCount
  {
    get
    {
      lock (gate) return rooms.Count;
    }
  }

  public IHostTransport CreateRoom()
  {
    lock (gate)
    {
      string code;
      do code = RoomCode.Generate();
      while (rooms.ContainsKey(code));
      var host = new Host(this);
      var room = new Room(code, host);
      host.Room = room;
      rooms.Add(code, room);
      host.PostConnected(RelayProtocol.HostPeerId, code);
      return host;
    }
  }

  public IClientTransport JoinRoom(string roomCode)
  {
    var client = new Client(this);
    lock (gate)
    {
      if (!RoomCode.TryNormalize(roomCode, out var code) || !rooms.TryGetValue(code, out var room))
      {
        client.PostDisconnected(DisconnectReason.RoomNotFound);
        client.Closed = true;
        return client;
      }
      if (room.Peers.Count >= maxPeers)
      {
        client.PostDisconnected(DisconnectReason.RoomFull);
        client.Closed = true;
        return client;
      }
      int id = room.NextPeerId();
      client.Room = room;
      client.Id = id;
      room.Peers.Add(id, client);
      client.PostConnected(id, code);
      room.Host.PostPeer(TransportEventType.PeerJoined, id);
      return client;
    }
  }

  private void HostLeft(Host host, DisconnectReason reason)
  {
    lock (gate)
    {
      var room = host.Room!;
      rooms.Remove(room.Code);
      foreach (var client in room.Peers.Values)
      {
        client.Closed = true;
        client.PostDisconnected(reason);
      }
      room.Peers.Clear();
    }
  }

  private void ClientLeft(Client client, DisconnectReason reason, bool notifyClient)
  {
    lock (gate)
    {
      if (client.Closed) return;
      client.Closed = true;
      var room = client.Room!;
      room.Peers.Remove(client.Id);
      room.Host.PostPeer(TransportEventType.PeerLeft, client.Id, reason);
      if (notifyClient) client.PostDisconnected(reason);
    }
  }

  private sealed class Room(string code, Host host)
  {
    private int lastId;

    public string Code { get; } = code;
    public Host Host { get; } = host;
    public Dictionary<int, Client> Peers { get; } = new();

    public int NextPeerId()
    {
      do lastId = lastId % RelayProtocol.MaxClientPeerId + 1;
      while (Peers.ContainsKey(lastId));
      return lastId;
    }
  }

  private sealed class Host(LoopbackRelay relay) : TransportBase(relay.maxReceiveQueueBytes), IHostTransport
  {
    public Room? Room { get; set; }

    public bool Send(int peer, ReadOnlySpan<byte> message)
    {
      CheckPeer(peer);
      CheckPayload(message);
      if (State != TransportState.Connected) return false;
      lock (relay.gate)
      {
        if (Room!.Peers.TryGetValue(peer, out var target)) target.Deliver(RelayProtocol.HostPeerId, message);
      }
      return true;
    }

    public bool Broadcast(ReadOnlySpan<byte> message)
    {
      CheckPayload(message);
      if (State != TransportState.Connected) return false;
      lock (relay.gate)
      {
        foreach (var client in Room!.Peers.Values) client.Deliver(RelayProtocol.HostPeerId, message);
      }
      return true;
    }

    public void Kick(int peer)
    {
      CheckPeer(peer);
      if (State != TransportState.Connected) return;
      Client? target;
      lock (relay.gate) Room!.Peers.TryGetValue(peer, out target);
      if (target != null) relay.ClientLeft(target, DisconnectReason.Kicked, notifyClient: true);
    }

    /// <summary>Inside the relay lock.</summary>
    public void Deliver(int from, ReadOnlySpan<byte> message)
    {
      if (!PostMessage(from, message)) relay.FailHost(this, DisconnectReason.ReceiveQueueFull);
    }

    protected override void OnDispose()
    {
      if (Room != null) relay.HostLeft(this, DisconnectReason.HostLeft);
    }
  }

  private void FailHost(Host host, DisconnectReason reason)
  {
    if (!rooms.Remove(host.Room!.Code)) return;
    host.PostDisconnected(reason);
    foreach (var client in host.Room.Peers.Values)
    {
      client.Closed = true;
      client.PostDisconnected(DisconnectReason.HostLeft);
    }
    host.Room.Peers.Clear();
  }

  private sealed class Client(LoopbackRelay relay) : TransportBase(relay.maxReceiveQueueBytes), IClientTransport
  {
    public Room? Room { get; set; }
    public int Id { get; set; }

    /// <summary>Guarded by the relay lock.</summary>
    public bool Closed { get; set; }

    public bool Send(ReadOnlySpan<byte> message)
    {
      CheckPayload(message);
      if (State != TransportState.Connected) return false;
      lock (relay.gate)
      {
        if (Closed) return false;
        Room!.Host.Deliver(Id, message);
      }
      return true;
    }

    /// <summary>Inside the relay lock.</summary>
    public void Deliver(int from, ReadOnlySpan<byte> message)
    {
      if (Closed || PostMessage(from, message)) return;
      Closed = true;
      Room!.Peers.Remove(Id);
      Room.Host.PostPeer(TransportEventType.PeerLeft, Id, DisconnectReason.SlowConsumer);
      PostDisconnected(DisconnectReason.ReceiveQueueFull);
    }

    protected override void OnDispose()
    {
      if (Room != null) relay.ClientLeft(this, DisconnectReason.Left, notifyClient: false);
    }
  }
}
