using System;
using LabGame.Net;
using LabGame.Sim;

namespace LabGame.Online;

/// <summary>First byte of every session message (the transport payload).</summary>
internal enum MsgType : byte
{
  /// <summary>Client to host, once connected: u16 protocol version, string player name.</summary>
  Hello = 1,
  /// <summary>
  /// Client to host: varuint first input seq, varuint input count, count x <see cref="PlayerInput"/> (7 B),
  /// varuint command count, per command: varuint input seq it goes with, <see cref="PlayerCommand"/>.
  /// </summary>
  Input = 2,
  /// <summary>Client to host: the client lost its delta baseline; the next state is a keyframe.</summary>
  NeedKeyframe = 3,

  /// <summary>Host to client: u16 protocol version, u8 player id, varuint host tick.</summary>
  Welcome = 16,
  /// <summary>Host to client: string reason. The client leaves.</summary>
  Reject = 17,
  /// <summary>Host to each client (one message per client, the fodder section differs): see <see cref="StateFlags"/> and <c>HostSession.TrySendState</c>.</summary>
  State = 18,

  /// <summary>Either way: u32 sender clock in ms. Answered with <see cref="Pong"/>.</summary>
  Ping = 32,
  /// <summary>Either way: the u32 of the ping.</summary>
  Pong = 33,

  /// <summary>Part of a message too large for one transport payload: u8 1 = last part, then the bytes.</summary>
  Fragment = 48,
}

[Flags]
internal enum StateFlags : byte
{
  None = 0,
  /// <summary>The snapshot is the official full form (<see cref="Snapshot.Write"/>); otherwise a delta against the previous state.</summary>
  Keyframe = 1,
  /// <summary>A run view (<see cref="RunView.Write"/>) follows the ack table.</summary>
  RunView = 2,
  /// <summary>Event blocks (<see cref="SimEvent.WriteBlock"/>) follow the snapshot (and the fodder section).</summary>
  Events = 4,
  /// <summary>
  /// A fodder section (<see cref="FodderEncoder"/>) follows the snapshot, which then holds no fodder:
  /// the client appends its fodder models to it.
  /// </summary>
  Fodder = 8,
}

internal static class Protocol
{
  /// <summary>Bump on any change to the messages. Hosts refuse other versions with a readable reason.</summary>
  public const ushort Version = 3;

  /// <summary>Largest message sent in one piece; anything bigger goes as fragments.</summary>
  public const int MaxSingleMessage = RelayProtocol.MaxPayloadSize - 16;

  /// <summary>Reassembled messages larger than this are a protocol error.</summary>
  public const int MaxReassembled = 4 << 20;

  public const int MaxNameLength = 24;

  /// <summary>Most inputs in one input message (a client catching up after a stall sends a few at once).</summary>
  public const int MaxInputsPerMessage = 32;

  public const int MaxCommandsPerMessage = 64;

  /// <summary>Relay framing per data message (type and peer bytes), counted by the relay's rate limit.</summary>
  public const int RelayHeaderBytes = RelayProtocol.DataHeaderSize;

  public static string ReasonText(DisconnectReason reason, string? roomCode) => reason switch
  {
    DisconnectReason.None => "Disconnected.",
    DisconnectReason.Left => "You left the game.",
    DisconnectReason.RelayUnreachable => "Could not reach the game server.",
    DisconnectReason.ConnectionLost => "The connection was lost.",
    DisconnectReason.TimedOut => "The connection timed out.",
    DisconnectReason.VersionMismatch => "The game server runs a different version.",
    DisconnectReason.GameVersionMismatch => "The host runs a different version of the game.",
    DisconnectReason.RoomNotFound => roomCode != null ? $"There is no game with the code {roomCode}." : "There is no game with that code.",
    DisconnectReason.RoomFull => "That game is full.",
    DisconnectReason.ServerFull => "The game server is full. Try again later.",
    DisconnectReason.HostLeft => "The host left the game.",
    DisconnectReason.Kicked => "The host removed you from the game.",
    DisconnectReason.ProtocolError => "The connection failed (protocol error).",
    DisconnectReason.MessageTooLarge => "The connection failed (message too large).",
    DisconnectReason.RateLimited => "The game server cut the connection for sending too much.",
    DisconnectReason.SlowConsumer => "The connection was too slow to keep up.",
    DisconnectReason.ServerShutdown => "The game server shut down.",
    DisconnectReason.SendQueueFull => "The connection could not keep up with sending.",
    DisconnectReason.ReceiveQueueFull => "The game stopped reading the network for too long.",
    _ => $"Disconnected ({reason}).",
  };
}

/// <summary>
/// Sends a message as one transport payload or, when too large, as <see cref="MsgType.Fragment"/>
/// parts, and reassembles fragments on the receiving side.
/// </summary>
internal sealed class Fragmenter
{
  private byte[] reassembly = new byte[1024];
  private int reassembled;
  private readonly byte[] part = new byte[Protocol.MaxSingleMessage + 2];

  /// <summary>Number of payloads a message of <paramref name="length"/> bytes takes.</summary>
  public static int PartCount(int length) =>
    length <= Protocol.MaxSingleMessage ? 1 : (length + Protocol.MaxSingleMessage - 1) / Protocol.MaxSingleMessage;

  /// <summary>Bytes on the wire (payloads plus relay headers) for a message of <paramref name="length"/> bytes.</summary>
  public static int WireBytes(int length)
  {
    int parts = PartCount(length);
    return length + parts * Protocol.RelayHeaderBytes + (parts > 1 ? parts * 2 : 0);
  }

  /// <summary>Payload <paramref name="index"/> of <see cref="PartCount"/> for <paramref name="message"/> (valid until the next call).</summary>
  public ReadOnlySpan<byte> Part(ReadOnlySpan<byte> message, int index)
  {
    if (message.Length <= Protocol.MaxSingleMessage) return message;
    int offset = index * Protocol.MaxSingleMessage;
    int count = Math.Min(Protocol.MaxSingleMessage, message.Length - offset);
    part[0] = (byte)MsgType.Fragment;
    part[1] = offset + count >= message.Length ? (byte)1 : (byte)0;
    message.Slice(offset, count).CopyTo(part.AsSpan(2));
    return part.AsSpan(0, count + 2);
  }

  /// <summary>
  /// Feeds one received payload. Returns 1 with <paramref name="complete"/> set when a whole
  /// message is available (the payload itself, or the reassembled fragments), 0 while waiting
  /// for more fragments, -1 for a protocol error.
  /// </summary>
  public int Accept(ReadOnlySpan<byte> payload, out ReadOnlySpan<byte> complete)
  {
    complete = default;
    if (payload.IsEmpty) return -1;
    if (payload[0] != (byte)MsgType.Fragment)
    {
      if (reassembled != 0) return -1;
      complete = payload;
      return 1;
    }
    if (payload.Length < 2) return -1;
    var body = payload.Slice(2);
    if (reassembled + body.Length > Protocol.MaxReassembled) return -1;
    if (reassembled + body.Length > reassembly.Length)
      Array.Resize(ref reassembly, Math.Max(reassembly.Length * 2, reassembled + body.Length));
    body.CopyTo(reassembly.AsSpan(reassembled));
    reassembled += body.Length;
    if (payload[1] == 0) return 0;
    complete = reassembly.AsSpan(0, reassembled);
    reassembled = 0;
    return 1;
  }
}
