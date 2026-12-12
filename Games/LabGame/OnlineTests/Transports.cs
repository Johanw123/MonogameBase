using System;
using System.Collections.Generic;
using LabGame.Net;

namespace LabGame.OnlineTests;

/// <summary>A clock the tests step by hand, for <see cref="LatencyOptions.Clock"/>.</summary>
public sealed class ManualClock : TimeProvider
{
  private long ticks = 1_000_000;

  public override long TimestampFrequency => 10_000_000;
  public override long GetTimestamp() => ticks;
  public double Seconds => ticks / 1e7;
  public void Advance(double seconds) => ticks += (long)Math.Round(seconds * 1e7);
}

/// <summary>
/// The relay's rate limit (Server/TokenBucket.cs) on a test clock: messages and bytes per
/// second with a burst, counted per frame as the relay counts them (payload + 2 header bytes,
/// a broadcast once). Records whether it would ever have closed the connection.
/// </summary>
public sealed class RelayLimit
{
  private readonly Func<double> clock;
  private readonly double messageRate, byteRate, messageCapacity, byteCapacity;
  private double messages, bytes, last;

  public RelayLimit(Func<double> clock, double messagesPerSecond, double bytesPerSecond, double burstSeconds = 2)
  {
    this.clock = clock;
    messageRate = messagesPerSecond;
    byteRate = bytesPerSecond;
    messageCapacity = messagesPerSecond * burstSeconds;
    byteCapacity = Math.Max(2.0 * RelayProtocol.MaxDataFrameSize, bytesPerSecond * burstSeconds);
    messages = messageCapacity;
    bytes = byteCapacity;
    last = clock();
    MinMessageHeadroom = 1;
    MinByteHeadroom = 1;
  }

  public static RelayLimit Host(Func<double> clock) => new(clock, 240, 512 * 1024);
  public static RelayLimit Peer(Func<double> clock) => new(clock, 120, 64 * 1024);

  public int Violations { get; private set; }
  /// <summary>Lowest fraction of the burst allowance left after any message (1 = never dipped).</summary>
  public double MinMessageHeadroom { get; private set; }
  public double MinByteHeadroom { get; private set; }

  public void Take(int wireBytes) => Take(1, wireBytes);

  public void Take(int frames, int wireBytes)
  {
    double now = clock();
    double seconds = Math.Max(0, now - last);
    last = now;
    messages = Math.Min(messageCapacity, messages + seconds * messageRate);
    bytes = Math.Min(byteCapacity, bytes + seconds * byteRate);
    if (messages < frames || bytes < wireBytes) Violations++;
    messages -= frames;
    bytes -= wireBytes;
    MinMessageHeadroom = Math.Min(MinMessageHeadroom, messages / messageCapacity);
    MinByteHeadroom = Math.Min(MinByteHeadroom, bytes / byteCapacity);
  }
}

/// <summary>Counts bytes per one-second window, for averages and peaks.</summary>
public sealed class Traffic
{
  private readonly Func<double> clock;
  private double windowStart = double.NaN;
  private long windowBytes;
  private int windowMessages;

  public Traffic(Func<double> clock) => this.clock = clock;

  public long Bytes { get; private set; }
  public long Messages { get; private set; }
  public long PeakBytesPerSecond { get; private set; }
  public int PeakMessagesPerSecond { get; private set; }
  /// <summary>Counting only while true (e.g. only in combat).</summary>
  public bool Enabled { get; set; } = true;
  public double CountedSeconds { get; private set; }
  private double lastTick = double.NaN;

  public void Add(int wireBytes) => Add(wireBytes, 1);

  /// <summary>Starts counting afresh (averages and peaks).</summary>
  public void Reset()
  {
    Bytes = Messages = 0;
    PeakBytesPerSecond = 0;
    PeakMessagesPerSecond = 0;
    CountedSeconds = 0;
    windowStart = double.NaN;
    windowBytes = 0;
    windowMessages = 0;
  }

  public void Add(long wireBytes, long messages)
  {
    if (!Enabled) return;
    Roll();
    Bytes += wireBytes;
    Messages += messages;
    windowBytes += wireBytes;
    windowMessages += (int)messages;
  }

  /// <summary>Call every frame so time counts while enabled.</summary>
  public void Tick()
  {
    double now = clock();
    if (Enabled && !double.IsNaN(lastTick)) CountedSeconds += now - lastTick;
    lastTick = now;
    if (Enabled) Roll();
  }

  private void Roll()
  {
    double now = clock();
    if (double.IsNaN(windowStart)) windowStart = now;
    if (now - windowStart < 1.0) return;
    PeakBytesPerSecond = Math.Max(PeakBytesPerSecond, windowBytes);
    PeakMessagesPerSecond = Math.Max(PeakMessagesPerSecond, windowMessages);
    windowBytes = 0;
    windowMessages = 0;
    windowStart = now;
  }

  public double BytesPerSecond => CountedSeconds > 0 ? Bytes / CountedSeconds : 0;
  public double MessagesPerSecond => CountedSeconds > 0 ? Messages / CountedSeconds : 0;
}

/// <summary>Wraps a client transport to count traffic both ways and check the relay's peer limit on what it sends.</summary>
public sealed class MeteredClient : IClientTransport
{
  private readonly IClientTransport inner;

  public MeteredClient(IClientTransport inner, Func<double> clock)
  {
    this.inner = inner;
    Down = new Traffic(clock);
    Up = new Traffic(clock);
    Limit = RelayLimit.Peer(clock);
  }

  public Traffic Down { get; }
  public Traffic Up { get; }
  public RelayLimit Limit { get; }
  /// <summary>Test hook: when true, received messages are thrown away (a link that delivers nothing).</summary>
  public bool Deaf { get; set; }

  public TransportState State => inner.State;
  public DisconnectReason DisconnectReason => inner.DisconnectReason;
  public int LocalPeerId => inner.LocalPeerId;
  public string? RoomCode => inner.RoomCode;

  public bool TryReceive(out TransportEvent e)
  {
    while (inner.TryReceive(out e))
    {
      if (e.Type == TransportEventType.Message)
      {
        if (Deaf) continue;
        Down.Add(e.Payload.Length + RelayProtocol.DataHeaderSize);
      }
      return true;
    }
    return false;
  }

  public bool Send(ReadOnlySpan<byte> message)
  {
    bool ok = inner.Send(message);
    if (ok)
    {
      Up.Add(message.Length + RelayProtocol.DataHeaderSize);
      Limit.Take(message.Length + RelayProtocol.DataHeaderSize);
    }
    return ok;
  }

  public void Dispose() => inner.Dispose();
}

/// <summary>
/// The transport factory the tests hand to sessions: loopback relay, each client wrapped in the
/// latency simulator (its link to the host, both directions) and a meter.
/// </summary>
public sealed class TestNetwork : ITransportFactory
{
  private readonly ITransportFactory inner;
  private readonly ManualClock? clock;
  private int joins;

  public TestNetwork(ITransportFactory inner, ManualClock? clock, double latencyMs, double jitterMs)
  {
    this.inner = inner;
    this.clock = clock;
    LatencyMs = latencyMs;
    JitterMs = jitterMs;
  }

  public double LatencyMs { get; set; }
  public double JitterMs { get; set; }
  public readonly List<MeteredClient> Clients = new();

  public IHostTransport CreateRoom() => inner.CreateRoom();

  public IClientTransport JoinRoom(string roomCode)
  {
    IClientTransport t = inner.JoinRoom(roomCode);
    if (LatencyMs > 0 || JitterMs > 0)
    {
      t = LatencySimulator.Wrap(t, new LatencyOptions
      {
        Latency = TimeSpan.FromMilliseconds(LatencyMs),
        Jitter = TimeSpan.FromMilliseconds(JitterMs),
        Seed = 17 + joins,
        Clock = clock ?? TimeProvider.System,
      });
    }
    joins++;
    var metered = new MeteredClient(t, clock != null ? () => clock.Seconds : static () => Environment.TickCount64 / 1000.0);
    Clients.Add(metered);
    return metered;
  }
}
