using System;

namespace LabGame.Online;

/// <summary>Counts something per second over one-second windows of session time.</summary>
internal struct RateMeter
{
  private double windowStart;
  private double count;

  public float Rate { get; private set; }

  public void Add(double amount) => count += amount;

  public void Update(double now)
  {
    double span = now - windowStart;
    if (span < 1.0) return;
    Rate = (float)(count / span);
    count = 0;
    windowStart = now;
  }
}

/// <summary>
/// Token bucket over session time, counted like the relay counts (one message plus its bytes
/// including the relay's data header). The host keeps its state messages inside it so the
/// relay's own limit is never reached.
/// </summary>
internal sealed class SendBucket
{
  private readonly double messageRate, byteRate, messageCapacity, byteCapacity;
  private double messages, bytes;
  private double last;

  public SendBucket(double messagesPerSecond, double bytesPerSecond, double burstSeconds, int largestMessage)
  {
    messageRate = messagesPerSecond;
    byteRate = bytesPerSecond;
    messageCapacity = Math.Max(1, messagesPerSecond * burstSeconds);
    byteCapacity = Math.Max(2.0 * largestMessage, bytesPerSecond * burstSeconds);
    messages = messageCapacity;
    bytes = byteCapacity;
  }

  private void Refill(double now)
  {
    double seconds = Math.Max(0, now - last);
    last = now;
    messages = Math.Min(messageCapacity, messages + seconds * messageRate);
    bytes = Math.Min(byteCapacity, bytes + seconds * byteRate);
  }

  public bool CanTake(double now, int messageCount, int byteCount)
  {
    Refill(now);
    return messages >= messageCount && bytes >= byteCount;
  }

  /// <summary>Takes tokens even when short (small control messages always go; state messages wait).</summary>
  public void Take(double now, int messageCount, int byteCount)
  {
    Refill(now);
    messages -= messageCount;
    bytes -= byteCount;
  }
}
