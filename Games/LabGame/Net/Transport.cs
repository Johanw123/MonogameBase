using System;

namespace LabGame.Net;

/// <summary>Connection state as seen by the game thread; it changes only inside <c>TryReceive</c>.</summary>
public enum TransportState : byte
{
  /// <summary>Opening the connection and joining or creating the room.</summary>
  Connecting,
  /// <summary>In the room: messages flow.</summary>
  Connected,
  /// <summary>Gone for good; <see cref="ITransport.DisconnectReason"/> says why. Make a new transport to retry.</summary>
  Disconnected,
}

public enum TransportEventType : byte
{
  /// <summary>Joined or created the room. <see cref="TransportEvent.Peer"/> is the own peer id (0 for the host).</summary>
  Connected,
  /// <summary>The last event of a transport. <see cref="TransportEvent.Reason"/> says why.</summary>
  Disconnected,
  /// <summary>Host only: a peer joined the room.</summary>
  PeerJoined,
  /// <summary>Host only: a peer left; <see cref="TransportEvent.Reason"/> says why. No more messages from it follow.</summary>
  PeerLeft,
  /// <summary>A message. The host gets the sender's id; a client always gets 0 (the host).</summary>
  Message,
}

/// <summary>
/// Why a transport disconnected, or why a peer left. Reasons the relay decides travel as
/// WebSocket close code 4000 + value (<see cref="RelayProtocol"/>), so keep the numbers stable.
/// </summary>
public enum DisconnectReason : byte
{
  None = 0,
  /// <summary>Closed on purpose: the transport was disposed, or the peer closed its connection.</summary>
  Left = 1,
  /// <summary>The relay could not be reached: DNS, refused, TLS, wrong URL, or blocked by the browser (ws:// from an https page).</summary>
  RelayUnreachable = 2,
  /// <summary>The connection broke without a close message.</summary>
  ConnectionLost = 3,
  /// <summary>Nothing heard for too long (a dead link), or the room handshake took too long.</summary>
  TimedOut = 4,
  /// <summary>This build speaks a different relay protocol version than the relay.</summary>
  VersionMismatch = 5,
  /// <summary>The host runs a different game version (<see cref="RelayTransportOptions.GameVersion"/>).</summary>
  GameVersionMismatch = 6,
  RoomNotFound = 7,
  RoomFull = 8,
  /// <summary>The relay is at its room or connection limit.</summary>
  ServerFull = 9,
  /// <summary>The host left, so the room closed.</summary>
  HostLeft = 10,
  /// <summary>The host removed this peer (<see cref="IHostTransport.Kick"/>).</summary>
  Kicked = 11,
  /// <summary>A malformed or out-of-order message (a bug on one side, or a version skew).</summary>
  ProtocolError = 12,
  /// <summary>A message over <see cref="RelayProtocol.MaxPayloadSize"/> reached the relay.</summary>
  MessageTooLarge = 13,
  /// <summary>Sent faster than the relay allows.</summary>
  RateLimited = 14,
  /// <summary>The relay dropped this connection because it did not read its messages fast enough.</summary>
  SlowConsumer = 15,
  /// <summary>The relay is shutting down.</summary>
  ServerShutdown = 16,
  /// <summary>Local: more unsent data piled up than <see cref="RelayTransportOptions.MaxSendQueueBytes"/>.</summary>
  SendQueueFull = 17,
  /// <summary>Local: the game stopped draining events (<see cref="RelayTransportOptions.MaxReceiveQueueBytes"/>).</summary>
  ReceiveQueueFull = 18,
}

/// <summary>
/// One event from <see cref="ITransport.TryReceive"/>. <see cref="Payload"/> points into a
/// pooled buffer that is valid only until the next <c>TryReceive</c> or <c>Dispose</c> on the
/// same transport: parse it right away or copy it.
/// </summary>
public readonly struct TransportEvent
{
  private readonly byte[]? buffer;
  private readonly int length;

  internal TransportEvent(TransportEventType type, int peer, DisconnectReason reason, byte[]? buffer, int length)
  {
    Type = type;
    Peer = peer;
    Reason = reason;
    this.buffer = buffer;
    this.length = length;
  }

  public TransportEventType Type { get; }

  /// <summary>The peer the event is about or came from; for <see cref="TransportEventType.Connected"/>, the own id.</summary>
  public int Peer { get; }

  public DisconnectReason Reason { get; }

  public ReadOnlySpan<byte> Payload => buffer == null ? default : new ReadOnlySpan<byte>(buffer, 0, length);

  public override string ToString() => Type switch
  {
    TransportEventType.Message => $"Message from {Peer} ({length} bytes)",
    TransportEventType.PeerLeft or TransportEventType.Disconnected => $"{Type} {Peer} ({Reason})",
    _ => $"{Type} {Peer}",
  };
}

/// <summary>
/// What both roles share. All members are for the game thread only: call
/// <see cref="TryReceive"/> until it returns false once per frame. Nothing calls back into the
/// game; background I/O only fills a queue.
/// </summary>
public interface ITransport : IDisposable
{
  TransportState State { get; }

  /// <summary>Why the transport is <see cref="TransportState.Disconnected"/>; <see cref="DisconnectReason.None"/> before that.</summary>
  DisconnectReason DisconnectReason { get; }

  /// <summary>Own peer id once connected: 0 for the host, 1-254 for a client; -1 before.</summary>
  int LocalPeerId { get; }

  /// <summary>Five letters, upper case, once connected; null before.</summary>
  string? RoomCode { get; }

  /// <summary>Takes the next event. Events come in the order they happened; <see cref="TransportEventType.Disconnected"/> is the last.</summary>
  bool TryReceive(out TransportEvent e);
}

/// <summary>The host's side of a room: up to three peers, each with its own id.</summary>
public interface IHostTransport : ITransport
{
  /// <summary>Queues a message for one peer. Never blocks; copies <paramref name="message"/>.</summary>
  /// <returns>False if not connected (the message is dropped). A peer that already left is ignored silently.</returns>
  /// <exception cref="ArgumentOutOfRangeException">The peer id is not 1-254.</exception>
  /// <exception cref="ArgumentException">The message is longer than <see cref="RelayProtocol.MaxPayloadSize"/>.</exception>
  bool Send(int peer, ReadOnlySpan<byte> message);

  /// <summary>Queues one message for every peer in the room. It crosses the host's uplink once.</summary>
  bool Broadcast(ReadOnlySpan<byte> message);

  /// <summary>Disconnects a peer with <see cref="DisconnectReason.Kicked"/>; a <see cref="TransportEventType.PeerLeft"/> follows.</summary>
  void Kick(int peer);
}

/// <summary>A non-host peer's side of a room: it talks to the host only.</summary>
public interface IClientTransport : ITransport
{
  /// <summary>Queues a message for the host. Never blocks; copies <paramref name="message"/>.</summary>
  /// <returns>False if not connected (the message is dropped).</returns>
  /// <exception cref="ArgumentException">The message is longer than <see cref="RelayProtocol.MaxPayloadSize"/>.</exception>
  bool Send(ReadOnlySpan<byte> message);
}

/// <summary>Creates transports of one kind: <see cref="RelayTransport"/>, <see cref="LoopbackRelay"/>.</summary>
public interface ITransportFactory
{
  /// <summary>Starts creating a room; the code is known once <see cref="TransportEventType.Connected"/> arrives.</summary>
  IHostTransport CreateRoom();

  /// <summary>Starts joining a room by code (case and surrounding spaces do not matter).</summary>
  IClientTransport JoinRoom(string roomCode);
}
