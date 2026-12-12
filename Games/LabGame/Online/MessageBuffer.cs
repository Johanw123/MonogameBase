using System;
using System.Buffers.Binary;
using System.Text;

namespace LabGame.Online;

/// <summary>
/// Growable buffer for one outgoing message. Unlike the sim's <c>ByteWriter</c> it can append
/// whole sections (a run view or snapshot written by its own writer) with a length prefix.
/// Reuse one instance and <see cref="Reset"/> it.
/// </summary>
internal sealed class MessageBuffer
{
  private byte[] buffer;
  private int length;

  public MessageBuffer(int capacity = 256) => buffer = new byte[Math.Max(16, capacity)];

  public int Length => length;
  public ReadOnlySpan<byte> WrittenSpan => buffer.AsSpan(0, length);
  public void Reset() => length = 0;

  private Span<byte> Grow(int count)
  {
    if (length + count > buffer.Length) Array.Resize(ref buffer, Math.Max(buffer.Length * 2, length + count));
    var span = buffer.AsSpan(length, count);
    length += count;
    return span;
  }

  public void Byte(byte v) => Grow(1)[0] = v;
  public void UShort(ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(Grow(2), v);
  public void UInt(uint v) => BinaryPrimitives.WriteUInt32LittleEndian(Grow(4), v);

  public void VarUInt(uint v)
  {
    while (v >= 0x80)
    {
      Byte((byte)(v | 0x80));
      v >>= 7;
    }
    Byte((byte)v);
  }

  public void String(string s)
  {
    int count = Encoding.UTF8.GetByteCount(s);
    VarUInt((uint)count);
    Encoding.UTF8.GetBytes(s, Grow(count));
  }

  public void Append(ReadOnlySpan<byte> bytes) => bytes.CopyTo(Grow(bytes.Length));

  /// <summary>Length-prefixed bytes; read back with <see cref="Sections.TryRead"/>.</summary>
  public void Section(ReadOnlySpan<byte> bytes)
  {
    VarUInt((uint)bytes.Length);
    Append(bytes);
  }
}

internal static class Sections
{
  /// <summary>Reads a varuint at <paramref name="offset"/> and advances; false past the end or for an overlong value.</summary>
  public static bool TryReadVarUInt(ReadOnlySpan<byte> data, ref int offset, out uint value)
  {
    value = 0;
    for (int shift = 0; shift < 35; shift += 7)
    {
      if (offset >= data.Length) return false;
      byte b = data[offset++];
      value |= (uint)(b & 0x7F) << shift;
      if ((b & 0x80) == 0) return true;
    }
    return false;
  }

  /// <summary>Reads a section written by <see cref="MessageBuffer.Section"/>.</summary>
  public static bool TryRead(ReadOnlySpan<byte> data, ref int offset, out ReadOnlySpan<byte> section)
  {
    section = default;
    if (!TryReadVarUInt(data, ref offset, out uint length) || length > (uint)(data.Length - offset)) return false;
    section = data.Slice(offset, (int)length);
    offset += (int)length;
    return true;
  }
}
