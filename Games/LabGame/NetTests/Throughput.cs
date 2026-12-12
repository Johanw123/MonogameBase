using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LabGame.Net;

namespace LabGame.NetTests;

/// <summary>
/// The expected game load: the host broadcasts 3 KB snapshots at 20 Hz to three clients
/// while each client sends 64-byte inputs at 30 Hz, for 10 s, through the real relay on
/// loopback. Every endpoint runs on its own thread, polling once a millisecond as a fast
/// game loop would. Payloads carry a sequence number and a send timestamp.
/// </summary>
internal static class Throughput
{
  private const int Seconds = 10;
  private const int SnapshotBytes = 3 * 1024, InputBytes = 64;
  private const double SnapshotHz = 20, InputHz = 30;

  private sealed class Stream
  {
    // Sized up front so list growth does not count as game-thread allocation.
    public readonly List<double> LatencyMs = new(1000);
    public int Received;
    public int NextSeq;
    public bool InOrder = true;

    public void Add(ReadOnlySpan<byte> payload, long now)
    {
      int seq = BinaryPrimitives.ReadInt32LittleEndian(payload);
      long sent = BinaryPrimitives.ReadInt64LittleEndian(payload[4..]);
      InOrder &= seq == NextSeq;
      NextSeq = seq + 1;
      Received++;
      LatencyMs.Add((now - sent) * 1000.0 / Stopwatch.Frequency);
    }
  }

  public static async Task Run()
  {
    await using var relay = await TestRelay.StartAsync();
    var host = await relay.Host();
    var clients = new List<Endpoint>();
    for (int i = 0; i < 3; i++) clients.Add(await relay.Join(host.Transport.RoomCode!, $"client{i + 1}"));
    for (int i = 1; i <= 3; i++)
    {
      int id = i;
      await host.WaitFor(e => e.Type == TransportEventType.PeerJoined && e.Peer == id, $"PeerJoined {id}");
    }

    var hostStreams = new Dictionary<int, Stream> { [1] = new(), [2] = new(), [3] = new() };
    var clientStreams = clients.Select(_ => new Stream()).ToArray();
    int snapshotsSent = 0;
    var inputsSent = new int[3];
    long hostAllocated = 0, clientAllocated = 0;
    long start = Stopwatch.GetTimestamp();
    long sendUntil = start + Seconds * Stopwatch.Frequency;
    long drainUntil = sendUntil + Stopwatch.Frequency;

    var hostThread = new Thread(() =>
    {
      var payload = new byte[SnapshotBytes];
      long next = start;
      long before = GC.GetAllocatedBytesForCurrentThread();
      while (Stopwatch.GetTimestamp() < drainUntil)
      {
        long now = Stopwatch.GetTimestamp();
        if (now < sendUntil && now >= next)
        {
          BinaryPrimitives.WriteInt32LittleEndian(payload, snapshotsSent++);
          BinaryPrimitives.WriteInt64LittleEndian(payload.AsSpan(4), now);
          host.Host.Broadcast(payload);
          next += (long)(Stopwatch.Frequency / SnapshotHz);
        }
        while (host.Transport.TryReceive(out var e))
          if (e.Type == TransportEventType.Message) hostStreams[e.Peer].Add(e.Payload, Stopwatch.GetTimestamp());
        Thread.Sleep(1);
      }
      hostAllocated = GC.GetAllocatedBytesForCurrentThread() - before;
    });

    var clientThreads = clients.Select((client, index) => new Thread(() =>
    {
      var payload = new byte[InputBytes];
      long next = start + index * Stopwatch.Frequency / 100;
      long before = GC.GetAllocatedBytesForCurrentThread();
      while (Stopwatch.GetTimestamp() < drainUntil)
      {
        long now = Stopwatch.GetTimestamp();
        if (now < sendUntil && now >= next)
        {
          BinaryPrimitives.WriteInt32LittleEndian(payload, inputsSent[index]++);
          BinaryPrimitives.WriteInt64LittleEndian(payload.AsSpan(4), now);
          client.Client.Send(payload);
          next += (long)(Stopwatch.Frequency / InputHz);
        }
        while (client.Transport.TryReceive(out var e))
          if (e.Type == TransportEventType.Message) clientStreams[index].Add(e.Payload, Stopwatch.GetTimestamp());
        Thread.Sleep(1);
      }
      Interlocked.Add(ref clientAllocated, GC.GetAllocatedBytesForCurrentThread() - before);
    })).ToList();

    hostThread.Start();
    clientThreads.ForEach(t => t.Start());
    await Task.Run(() =>
    {
      hostThread.Join();
      clientThreads.ForEach(t => t.Join());
    });

    Console.WriteLine($"      host -> clients: {snapshotsSent} broadcasts of {SnapshotBytes} B at {SnapshotHz} Hz");
    for (int i = 0; i < clients.Count; i++)
      Console.WriteLine($"        {clients[i].Name}: received {clientStreams[i].Received}/{snapshotsSent}, in order {clientStreams[i].InOrder}, latency {Percentiles(clientStreams[i].LatencyMs)}");
    Console.WriteLine($"      clients -> host: {InputBytes} B at {InputHz} Hz each");
    for (int i = 0; i < clients.Count; i++)
      Console.WriteLine($"        from {clients[i].Name}: received {hostStreams[i + 1].Received}/{inputsSent[i]}, in order {hostStreams[i + 1].InOrder}, latency {Percentiles(hostStreams[i + 1].LatencyMs)}");
    var all = clientStreams.SelectMany(s => s.LatencyMs).Concat(hostStreams.Values.SelectMany(s => s.LatencyMs)).ToList();
    Console.WriteLine($"      all {all.Count} messages: latency {Percentiles(all)}");
    int hostMessages = snapshotsSent + hostStreams.Values.Sum(s => s.Received);
    int clientMessages = inputsSent.Sum() + clientStreams.Sum(s => s.Received);
    Console.WriteLine($"      game-thread allocations: host {hostAllocated / (double)hostMessages:0.0} B per message sent or received ({hostAllocated} B total), " +
      $"clients {clientAllocated / (double)clientMessages:0.0} B per message");

    for (int i = 0; i < clients.Count; i++)
    {
      Check.Equal(snapshotsSent, clientStreams[i].Received, $"{clients[i].Name} snapshots");
      Check.True(clientStreams[i].InOrder, $"{clients[i].Name} snapshots in order");
      Check.Equal(inputsSent[i], hostStreams[i + 1].Received, $"inputs from {clients[i].Name}");
      Check.True(hostStreams[i + 1].InOrder, $"inputs from {clients[i].Name} in order");
    }
    Check.True(snapshotsSent >= Seconds * SnapshotHz - 2, $"host kept its send rate ({snapshotsSent})");
    Check.True(Percentile(all, 0.99) < 100, "p99 latency under 100 ms on loopback");

    host.Dispose();
    clients.ForEach(c => c.Dispose());
  }

  private static double Percentile(List<double> values, double p)
  {
    if (values.Count == 0) return double.NaN;
    var sorted = values.OrderBy(v => v).ToList();
    return sorted[Math.Min(sorted.Count - 1, (int)(p * sorted.Count))];
  }

  private static string Percentiles(List<double> ms) =>
    $"p50 {Percentile(ms, 0.5):0.00} / p95 {Percentile(ms, 0.95):0.00} / p99 {Percentile(ms, 0.99):0.00} / max {ms.DefaultIfEmpty(double.NaN).Max():0.00} ms";
}
