using System;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace LabGame.Net;

/// <summary>
/// Room codes: five letters from twenty consonants (3.2 million codes). No vowels, so no
/// words; no I, O or U and no digits, so nothing to confuse when read aloud or typed. Input is
/// case-insensitive and may carry spaces or dashes.
/// </summary>
public static class RoomCode
{
  public const int Length = 5;
  public const string Alphabet = "BCDFGHJKLMNPQRSTVWXZ";

  public static string Generate()
  {
    Span<char> code = stackalloc char[Length];
    for (int i = 0; i < Length; i++) code[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
    return new string(code);
  }

  /// <summary>Upper-cases <paramref name="input"/>, drops spaces and dashes, and checks the letters.</summary>
  public static bool TryNormalize(ReadOnlySpan<char> input, [NotNullWhen(true)] out string? code)
  {
    code = null;
    Span<char> letters = stackalloc char[Length];
    int count = 0;
    foreach (char raw in input)
    {
      if (raw is ' ' or '-' or '\t') continue;
      char c = char.ToUpperInvariant(raw);
      if (count == Length || Alphabet.IndexOf(c) < 0) return false;
      letters[count++] = c;
    }
    if (count != Length) return false;
    code = new string(letters);
    return true;
  }
}
