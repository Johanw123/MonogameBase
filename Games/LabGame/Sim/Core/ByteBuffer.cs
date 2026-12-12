using System;
using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace LabGame.Sim;

/// <summary>
/// Growable little-endian writer used by every replicated type. Reuse one instance and call
/// <see cref="Reset"/> to avoid allocations.
/// </summary>
public sealed class ByteWriter
{
  private byte[] buffer;
  private int length;

  public ByteWriter(int capacity = 256) => buffer = new byte[Math.Max(16, capacity)];

  public int Length => length;
  public ReadOnlySpan<byte> WrittenSpan => buffer.AsSpan(0, length);
  public byte[] ToArray() => buffer.AsSpan(0, length).ToArray();
  public void Reset() => length = 0;

  private Span<byte> Grow(int count)
  {
    if (length + count > buffer.Length)
      Array.Resize(ref buffer, Math.Max(buffer.Length * 2, length + count));
    var span = buffer.AsSpan(length, count);
    length += count;
    return span;
  }

  public void Byte(byte v) => Grow(1)[0] = v;
  public void Bool(bool v) => Byte(v ? (byte)1 : (byte)0);
  public void Short(short v) => BinaryPrimitives.WriteInt16LittleEndian(Grow(2), v);
  public void UShort(ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(Grow(2), v);
  public void Int(int v) => BinaryPrimitives.WriteInt32LittleEndian(Grow(4), v);
  public void ULong(ulong v) => BinaryPrimitives.WriteUInt64LittleEndian(Grow(8), v);
  public void Float(float v) => BinaryPrimitives.WriteSingleLittleEndian(Grow(4), v);

  public void VarUInt(uint v)
  {
    while (v >= 0x80)
    {
      Byte((byte)(v | 0x80));
      v >>= 7;
    }
    Byte((byte)v);
  }

  /// <summary>Zigzag varint: small magnitudes of either sign take one byte.</summary>
  public void VarInt(int v) => VarUInt((uint)((v << 1) ^ (v >> 31)));

  public void String(string? s)
  {
    s ??= "";
    int count = Encoding.UTF8.GetByteCount(s);
    VarUInt((uint)count);
    Encoding.UTF8.GetBytes(s, Grow(count));
  }

  /// <summary>Fixed-point coordinate, 1/<see cref="Quant.PosScale"/> world units, int16.</summary>
  public void Pos(Vector2 p)
  {
    Short(Quant.PosToShort(p.X));
    Short(Quant.PosToShort(p.Y));
  }

  /// <summary>Angle in radians as one byte (1.4 degree steps).</summary>
  public void Angle(float radians) => Byte(Quant.AngleToByte(radians));

  /// <summary>Non-negative time in seconds as whole ticks.</summary>
  public void Ticks(float seconds) => VarUInt(Quant.SecondsToTicks(seconds));

  /// <summary>Non-negative amount rounded up to a whole number (hp, shield).</summary>
  public void Amount(float v) => VarUInt(Quant.CeilAmount(v));
}

/// <summary>
/// Reader over untrusted bytes. It never throws: reading past the end yields zeros and clears
/// <see cref="Ok"/>, so callers validate once at the end.
/// </summary>
public ref struct ByteReader
{
  private readonly ReadOnlySpan<byte> data;
  private int position;

  public ByteReader(ReadOnlySpan<byte> data)
  {
    this.data = data;
    position = 0;
    Ok = true;
  }

  public bool Ok { get; private set; }
  public int Position => position;
  public int Remaining => data.Length - position;
  public bool AtEnd => position >= data.Length;

  private ReadOnlySpan<byte> Take(int count)
  {
    if (count < 0 || position + count > data.Length)
    {
      Ok = false;
      position = data.Length;
      return default;
    }
    var span = data.Slice(position, count);
    position += count;
    return span;
  }

  public byte Byte()
  {
    var s = Take(1);
    return s.Length == 1 ? s[0] : (byte)0;
  }

  public bool Bool() => Byte() != 0;
  public short Short() { var s = Take(2); return s.Length == 2 ? BinaryPrimitives.ReadInt16LittleEndian(s) : (short)0; }
  public ushort UShort() { var s = Take(2); return s.Length == 2 ? BinaryPrimitives.ReadUInt16LittleEndian(s) : (ushort)0; }
  public int Int() { var s = Take(4); return s.Length == 4 ? BinaryPrimitives.ReadInt32LittleEndian(s) : 0; }
  public ulong ULong() { var s = Take(8); return s.Length == 8 ? BinaryPrimitives.ReadUInt64LittleEndian(s) : 0; }

  public float Float()
  {
    var s = Take(4);
    if (s.Length != 4) return 0f;
    float v = BinaryPrimitives.ReadSingleLittleEndian(s);
    return float.IsFinite(v) ? v : 0f;
  }

  public uint VarUInt()
  {
    uint result = 0;
    for (int shift = 0; shift < 35; shift += 7)
    {
      if (position >= data.Length)
      {
        Ok = false;
        return 0;
      }
      byte b = data[position++];
      result |= (uint)(b & 0x7F) << shift;
      if ((b & 0x80) == 0) return result;
    }
    Ok = false;
    return 0;
  }

  public int VarInt()
  {
    uint v = VarUInt();
    return (int)(v >> 1) ^ -(int)(v & 1);
  }

  /// <summary>Reads a count and rejects values above <paramref name="max"/> (guards allocations).</summary>
  public int Count(int max)
  {
    uint v = VarUInt();
    if (v > (uint)max)
    {
      Ok = false;
      return 0;
    }
    return (int)v;
  }

  public string String(int maxBytes = 256)
  {
    int count = Count(maxBytes);
    var s = Take(count);
    return s.Length == 0 ? "" : Encoding.UTF8.GetString(s);
  }

  public Vector2 Pos() => new(Quant.ShortToPos(Short()), Quant.ShortToPos(Short()));
  public float Angle() => Quant.ByteToAngle(Byte());
  public float Ticks() => VarUInt() * SimConst.TickSeconds;
  public float Amount() => VarUInt();
}

/// <summary>Quantization used by the snapshot format.</summary>
public static class Quant
{
  public const float PosScale = 4f;

  public static short PosToShort(float v) =>
    (short)Math.Clamp((int)MathF.Round(float.IsFinite(v) ? v * PosScale : 0f), short.MinValue, short.MaxValue);

  public static float ShortToPos(short v) => v / PosScale;

  public static byte AngleToByte(float radians)
  {
    if (!float.IsFinite(radians)) return 0;
    float turns = radians / MathF.Tau;
    turns -= MathF.Floor(turns);
    return (byte)((int)MathF.Round(turns * 256f) & 0xFF);
  }

  public static float ByteToAngle(byte b) => MathX.WrapAngle(b * (MathF.Tau / 256f));

  public static uint SecondsToTicks(float seconds) =>
    !(seconds > 0f) ? 0u : (uint)MathF.Min(MathF.Ceiling(seconds * SimConst.TicksPerSecond - 0.001f), 1_000_000f);

  public static uint CeilAmount(float v) => !(v > 0f) ? 0u : (uint)MathF.Min(MathF.Ceiling(v - 0.001f), 100_000_000f);
}
