using System;
using System.Diagnostics;

namespace LabGame.Relay;

/// <summary>Messages and bytes per second with a burst allowance. One connection's receive loop owns it.</summary>
internal sealed class TokenBucket
{
  private readonly double messageRate, byteRate, messageCapacity, byteCapacity;
  private double messages, bytes;
  private long last;

  public TokenBucket(RateLimit limit, int largestMessage)
  {
    messageRate = limit.MessagesPerSecond;
    byteRate = limit.BytesPerSecond;
    messageCapacity = Math.Max(1, limit.MessagesPerSecond * limit.BurstSeconds);
    // The burst must always fit one largest message, or a legal message could never pass.
    byteCapacity = Math.Max(2.0 * largestMessage, limit.BytesPerSecond * limit.BurstSeconds);
    messages = messageCapacity;
    bytes = byteCapacity;
    last = Stopwatch.GetTimestamp();
  }

  public bool TryTake(int size)
  {
    long now = Stopwatch.GetTimestamp();
    double seconds = (now - last) / (double)Stopwatch.Frequency;
    last = now;
    messages = Math.Min(messageCapacity, messages + seconds * messageRate);
    bytes = Math.Min(byteCapacity, bytes + seconds * byteRate);
    if (messages < 1 || bytes < size) return false;
    messages -= 1;
    bytes -= size;
    return true;
  }
}
