using System;
using System.Buffers.Binary;
using System.Net.WebSockets;
using System.Text;

namespace LabGame.Net;

/// <summary>Message type, the first byte of every relay frame.</summary>
public enum RelayMessageType : byte
{
  CreateRoom = 0x01,
  JoinRoom = 0x02,
  Data = 0x10,
  Kick = 0x11,
  Heartbeat = 0x20,
  Welcome = 0x81,
  PeerJoined = 0x82,
  PeerLeft = 0x83,
}

/// <summary>
/// The wire protocol between <see cref="RelayTransport"/> and the relay (../Server).
/// </summary>
/// <remarks>
/// One WebSocket binary message per frame; byte 0 is the <see cref="RelayMessageType"/>,
/// integers are little-endian, strings are ASCII with a one-byte length.
/// <code>
/// peer -> relay, first frame (exactly one of):
///   CreateRoom 01 | u16 protocolVersion | u8 n | gameVersion[n]                becomes the host, peer 0
///   JoinRoom   02 | u16 protocolVersion | u8 n | gameVersion[n] | u8 m | code[m]
/// relay -> peer, reply:
///   Welcome    81 | u8 ownPeerId | u8 m | code[m]                               or a close (below)
/// then, both directions:
///   Data       10 | u8 peer | payload (0..MaxPayloadSize bytes)
///                 host -> relay: peer = target id, or 255 for every peer
///                 relay -> host: peer = sender id;  client -> relay and relay -> client: peer = 0
///   Heartbeat  20                                    sent by either side after HeartbeatInterval of silence
///   Kick       11 | u8 peer                          host -> relay only
///   PeerJoined 82 | u8 peer                          relay -> host only
///   PeerLeft   83 | u8 peer | u8 DisconnectReason    relay -> host only
/// </code>
/// Errors end the connection with a WebSocket close whose status is 4000 + <see cref="DisconnectReason"/>
/// (1000 for <see cref="DisconnectReason.Left"/>) and a short English description. Peer ids
/// count up from 1 per room and are not reused until 254 peers have joined, so a late message
/// for a peer that left cannot reach a newcomer. A client cannot address another client.
/// </remarks>
public static class RelayProtocol
{
  /// <summary>Bump on any change to the frames above. The relay refuses other versions.</summary>
  public const ushort Version = 1;

  /// <summary>Path of the relay's WebSocket endpoint.</summary>
  public const string Path = "/ws";

  /// <summary>Largest message the transports carry. Chunk anything bigger in the session protocol.</summary>
  public const int MaxPayloadSize = 64 * 1024;

  public const int DataHeaderSize = 2;
  public const int MaxDataFrameSize = MaxPayloadSize + DataHeaderSize;

  /// <summary>Handshake frames are small; the relay refuses anything bigger before a room is joined.</summary>
  public const int MaxHandshakeFrameSize = 256;

  public const int MaxGameVersionLength = 64;

  public const byte HostPeerId = 0;
  public const byte BroadcastPeerId = 255;
  public const byte MinClientPeerId = 1;
  public const byte MaxClientPeerId = 254;

  public const int CloseStatusBase = 4000;

  internal static readonly byte[] HeartbeatFrame = [(byte)RelayMessageType.Heartbeat];

  public static WebSocketCloseStatus ToCloseStatus(DisconnectReason reason) =>
    reason == DisconnectReason.Left ? WebSocketCloseStatus.NormalClosure : (WebSocketCloseStatus)(CloseStatusBase + (int)reason);

  /// <summary>The reason a relay close status stands for; <see cref="DisconnectReason.ConnectionLost"/> for anything unknown.</summary>
  public static DisconnectReason FromCloseStatus(WebSocketCloseStatus? status)
  {
    if (status is not { } value) return DisconnectReason.ConnectionLost;
    if (value == WebSocketCloseStatus.NormalClosure) return DisconnectReason.Left;
    int reason = (int)value - CloseStatusBase;
    return reason > (int)DisconnectReason.Left && reason <= (int)DisconnectReason.ReceiveQueueFull
      ? (DisconnectReason)reason
      : DisconnectReason.ConnectionLost;
  }

  public static string Describe(DisconnectReason reason) => reason switch
  {
    DisconnectReason.None => "connected",
    DisconnectReason.Left => "left",
    DisconnectReason.RelayUnreachable => "relay unreachable",
    DisconnectReason.ConnectionLost => "connection lost",
    DisconnectReason.TimedOut => "timed out",
    DisconnectReason.VersionMismatch => "relay protocol version mismatch",
    DisconnectReason.GameVersionMismatch => "host runs a different game version",
    DisconnectReason.RoomNotFound => "room not found",
    DisconnectReason.RoomFull => "room full",
    DisconnectReason.ServerFull => "relay full",
    DisconnectReason.HostLeft => "host left",
    DisconnectReason.Kicked => "kicked by the host",
    DisconnectReason.ProtocolError => "protocol error",
    DisconnectReason.MessageTooLarge => "message too large",
    DisconnectReason.RateLimited => "rate limited",
    DisconnectReason.SlowConsumer => "too slow to keep up",
    DisconnectReason.ServerShutdown => "relay shutting down",
    DisconnectReason.SendQueueFull => "send queue full",
    DisconnectReason.ReceiveQueueFull => "receive queue full",
    _ => reason.ToString(),
  };

  public static byte[] CreateRoomFrame(ushort protocolVersion, string gameVersion)
  {
    var frame = new byte[4 + AsciiLength(gameVersion, MaxGameVersionLength, nameof(gameVersion))];
    frame[0] = (byte)RelayMessageType.CreateRoom;
    BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(1), protocolVersion);
    WriteAscii(frame.AsSpan(3), gameVersion);
    return frame;
  }

  public static byte[] JoinRoomFrame(ushort protocolVersion, string gameVersion, string code)
  {
    int versionLength = AsciiLength(gameVersion, MaxGameVersionLength, nameof(gameVersion));
    var frame = new byte[4 + versionLength + 1 + AsciiLength(code, 32, nameof(code))];
    frame[0] = (byte)RelayMessageType.JoinRoom;
    BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(1), protocolVersion);
    WriteAscii(frame.AsSpan(3), gameVersion);
    WriteAscii(frame.AsSpan(4 + versionLength), code);
    return frame;
  }

  /// <summary>Parses CreateRoom or JoinRoom. <paramref name="code"/> is null for CreateRoom.</summary>
  public static bool TryParseHandshake(ReadOnlySpan<byte> frame, out RelayMessageType type, out ushort protocolVersion,
    out string gameVersion, out string? code)
  {
    type = default;
    protocolVersion = 0;
    gameVersion = "";
    code = null;
    if (frame.Length < 4) return false;
    type = (RelayMessageType)frame[0];
    if (type is not (RelayMessageType.CreateRoom or RelayMessageType.JoinRoom)) return false;
    protocolVersion = BinaryPrimitives.ReadUInt16LittleEndian(frame[1..]);
    var rest = frame[3..];
    if (!TryReadAscii(ref rest, out gameVersion) || gameVersion.Length == 0 || gameVersion.Length > MaxGameVersionLength) return false;
    if (type == RelayMessageType.CreateRoom) return rest.IsEmpty;
    return TryReadAscii(ref rest, out code) && rest.IsEmpty;
  }

  public static byte[] WelcomeFrame(byte peerId, string code)
  {
    var frame = new byte[3 + code.Length];
    frame[0] = (byte)RelayMessageType.Welcome;
    frame[1] = peerId;
    WriteAscii(frame.AsSpan(2), code);
    return frame;
  }

  internal static bool TryParseWelcome(ReadOnlySpan<byte> frame, out byte peerId, out string code)
  {
    peerId = 0;
    code = "";
    if (frame.Length < 3 || frame[0] != (byte)RelayMessageType.Welcome) return false;
    peerId = frame[1];
    var rest = frame[2..];
    return TryReadAscii(ref rest, out code) && rest.IsEmpty && code.Length > 0;
  }

  private static int AsciiLength(string value, int max, string name)
  {
    if (value.Length == 0 || value.Length > max) throw new ArgumentException($"Must be 1 to {max} characters.", name);
    foreach (char c in value)
      if (c < 0x20 || c > 0x7e) throw new ArgumentException("Must be printable ASCII.", name);
    return value.Length;
  }

  private static void WriteAscii(Span<byte> destination, string value)
  {
    destination[0] = (byte)value.Length;
    Encoding.ASCII.GetBytes(value, destination[1..]);
  }

  private static bool TryReadAscii(ref ReadOnlySpan<byte> span, out string value)
  {
    value = "";
    if (span.IsEmpty || span.Length < 1 + span[0]) return false;
    var bytes = span.Slice(1, span[0]);
    foreach (byte b in bytes)
      if (b < 0x20 || b > 0x7e) return false;
    value = Encoding.ASCII.GetString(bytes);
    span = span[(1 + bytes.Length)..];
    return true;
  }
}
