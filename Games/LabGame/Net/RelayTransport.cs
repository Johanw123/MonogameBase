using System;

namespace LabGame.Net;

/// <summary>Settings for <see cref="RelayTransport"/>. Read when a transport is created.</summary>
public sealed class RelayTransportOptions
{
  /// <summary>
  /// The network-compatibility version of this build. Joining a room whose host sent a
  /// different string fails with <see cref="DisconnectReason.GameVersionMismatch"/>.
  /// 1-64 printable ASCII characters.
  /// </summary>
  public string GameVersion { get; set; } = "labgame-dev";

  /// <summary>Time to open the WebSocket and get into the room.</summary>
  public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(10);

  /// <summary>After this long without sending anything, a heartbeat goes out. Keep it well under the relay's idle timeout (30 s).</summary>
  public TimeSpan HeartbeatInterval { get; set; } = TimeSpan.FromSeconds(5);

  /// <summary>Silence from the relay this long means the link is dead (<see cref="DisconnectReason.TimedOut"/>). The relay sends a heartbeat every 5 s.</summary>
  public TimeSpan ReceiveTimeout { get; set; } = TimeSpan.FromSeconds(15);

  /// <summary>Unsent bytes allowed to pile up before the connection is given up (<see cref="DisconnectReason.SendQueueFull"/>).</summary>
  public int MaxSendQueueBytes { get; set; } = 1 << 20;

  /// <summary>Received bytes the game may leave undrained before the connection is given up (<see cref="DisconnectReason.ReceiveQueueFull"/>).</summary>
  public int MaxReceiveQueueBytes { get; set; } = 4 << 20;

  /// <summary>Tests only: speak another protocol version.</summary>
  internal ushort ProtocolVersion { get; set; } = RelayProtocol.Version;
}

/// <summary>
/// Transports that talk through the WebSocket relay (../Server). Works on desktop and in the
/// browser build (System.Net.WebSockets.ClientWebSocket either way).
/// </summary>
public sealed class RelayTransport : ITransportFactory
{
  private readonly RelayTransportOptions options;

  /// <param name="relayUrl">For example <c>wss://relay.example.com/ws</c>; see <see cref="ParseUrl"/>.</param>
  /// <param name="options">Null for the defaults.</param>
  public RelayTransport(Uri relayUrl, RelayTransportOptions? options = null)
  {
    RelayUrl = relayUrl;
    this.options = options ?? new RelayTransportOptions();
  }

  public Uri RelayUrl { get; }

  /// <summary>
  /// Accepts ws://, wss://, http:// and https:// (mapped to ws/wss). A URL without a path
  /// gets the relay's <see cref="RelayProtocol.Path"/>.
  /// </summary>
  /// <exception cref="ArgumentException">Not an absolute URL of those schemes.</exception>
  public static Uri ParseUrl(string text)
  {
    if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri))
      throw new ArgumentException($"'{text}' is not a relay URL such as ws://localhost:8080/ws.", nameof(text));
    var builder = new UriBuilder(uri)
    {
      Scheme = uri.Scheme switch
      {
        "ws" or "http" => "ws",
        "wss" or "https" => "wss",
        _ => throw new ArgumentException($"A relay URL starts with ws:// or wss://, not {uri.Scheme}://.", nameof(text)),
      },
    };
    if (builder.Path is "" or "/") builder.Path = RelayProtocol.Path;
    return builder.Uri;
  }

  public IHostTransport CreateRoom() => new RelayHost(RelayUrl, options);

  public IClientTransport JoinRoom(string roomCode) => new RelayClient(RelayUrl, options, roomCode);

  private sealed class RelayHost : TransportBase, IHostTransport
  {
    private readonly RelaySocket socket;

    public RelayHost(Uri url, RelayTransportOptions options) : base(options.MaxReceiveQueueBytes)
    {
      socket = new RelaySocket(this, url, options, RelayProtocol.CreateRoomFrame(options.ProtocolVersion, options.GameVersion), isHost: true);
    }

    public bool Send(int peer, ReadOnlySpan<byte> message)
    {
      CheckPeer(peer);
      CheckPayload(message);
      return State == TransportState.Connected && socket.SendData((byte)peer, message);
    }

    public bool Broadcast(ReadOnlySpan<byte> message)
    {
      CheckPayload(message);
      return State == TransportState.Connected && socket.SendData(RelayProtocol.BroadcastPeerId, message);
    }

    public void Kick(int peer)
    {
      CheckPeer(peer);
      if (State == TransportState.Connected) socket.SendKick((byte)peer);
    }

    protected override void OnDispose() => socket.Close();
  }

  private sealed class RelayClient : TransportBase, IClientTransport
  {
    private readonly RelaySocket socket;

    public RelayClient(Uri url, RelayTransportOptions options, string roomCode) : base(options.MaxReceiveQueueBytes)
    {
      // A code that cannot exist still goes to the relay, which answers RoomNotFound like for any other unknown code.
      string code = Net.RoomCode.TryNormalize(roomCode, out var normalized) ? normalized : "-";
      socket = new RelaySocket(this, url, options, RelayProtocol.JoinRoomFrame(options.ProtocolVersion, options.GameVersion, code), isHost: false);
    }

    public bool Send(ReadOnlySpan<byte> message)
    {
      CheckPayload(message);
      return State == TransportState.Connected && socket.SendData(RelayProtocol.HostPeerId, message);
    }

    protected override void OnDispose() => socket.Close();
  }
}
