// -----------------------------------------------------------------------
// <copyright file="FuzzInput.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Fuzz;

using System.Security.Cryptography;

/// <summary>Byte views of fuzz inputs that keep every UTF-16 code unit, lone surrogates included.</summary>
public static class FuzzInput
{
    /// <summary>
    /// Encodes <paramref name="text"/> as WTF-8: UTF-8, except a lone surrogate is written as its own three-byte form
    /// instead of U+FFFD, so a finding's bytes decode back to the exact input.
    /// </summary>
    public static byte[] ToWtf8(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var bytes = new List<byte>(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            int cp = text[i];
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                cp = char.ConvertToUtf32(text[i], text[i + 1]);
                i++;
            }

            if (cp < 0x80)
            {
                bytes.Add((byte)cp);
            }
            else if (cp < 0x800)
            {
                bytes.Add((byte)(0xC0 | (cp >> 6)));
                bytes.Add((byte)(0x80 | (cp & 0x3F)));
            }
            else if (cp < 0x10000)
            {
                bytes.Add((byte)(0xE0 | (cp >> 12)));
                bytes.Add((byte)(0x80 | ((cp >> 6) & 0x3F)));
                bytes.Add((byte)(0x80 | (cp & 0x3F)));
            }
            else
            {
                bytes.Add((byte)(0xF0 | (cp >> 18)));
                bytes.Add((byte)(0x80 | ((cp >> 12) & 0x3F)));
                bytes.Add((byte)(0x80 | ((cp >> 6) & 0x3F)));
                bytes.Add((byte)(0x80 | (cp & 0x3F)));
            }
        }

        return [.. bytes];
    }

    /// <summary>
    /// Decodes WTF-8 (<see cref="ToWtf8"/>): UTF-8 whose three-byte forms may also hold lone surrogates. A byte that
    /// starts no well-formed sequence (a stray continuation, an overlong or truncated form) decodes to U+FFFD.
    /// </summary>
    public static string FromWtf8(ReadOnlySpan<byte> bytes)
    {
        var text = new System.Text.StringBuilder(bytes.Length);
        var i = 0;
        while (i < bytes.Length)
        {
            var lead = bytes[i];
            var length = lead < 0x80 ? 1 : (lead & 0xE0) == 0xC0 ? 2 : (lead & 0xF0) == 0xE0 ? 3 : (lead & 0xF8) == 0xF0 ? 4 : 0;
            var cp = length switch { 1 => lead, 2 => lead & 0x1F, 3 => lead & 0x0F, _ => lead & 0x07 };
            var ok = length > 0 && i + length <= bytes.Length;
            for (var k = 1; ok && k < length; k++)
            {
                ok = (bytes[i + k] & 0xC0) == 0x80;
                cp = (cp << 6) | (bytes[i + k] & 0x3F);
            }

            var minimum = length switch { 2 => 0x80, 3 => 0x800, 4 => 0x10000, _ => 0 };
            if (!ok || cp < minimum || cp > 0x10FFFF)
            {
                text.Append('\uFFFD');
                i++;
                continue;
            }

            text.Append(cp < 0x10000 ? ((char)cp).ToString() : char.ConvertFromUtf32(cp));
            i += length;
        }

        return text.ToString();
    }

    /// <summary>Lower-case hex SHA-256 over each input's WTF-8 bytes, each followed by a 0xFF separator (never in UTF-8).</summary>
    public static string Sha256(IEnumerable<string> inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var input in inputs)
        {
            hash.AppendData(ToWtf8(input));
            hash.AppendData([0xFF]);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}

/// <summary>Seeded character-level mutations: insert, delete, replace, duplicate and splice, biased to edge characters.</summary>
public static class FuzzMutator
{
    private static readonly string[] Interesting =
    [
        "\uFEFF", "\u0000", "\uD800", "\uDC00", "{", "}", "[", "]", "(", ")", "\"", "`", "\\", "\n", "\r\n", "\t", ":=", "=",
        "if", "contains", "every", "some", "not", "in", "import", "package", ".", ",", ";", "#", "0", "-1", "1e400", "\u00e9", "\U0001F600",
    ];

    /// <summary>Applies one to four seeded mutations to <paramref name="input"/>.</summary>
    public static string Mutate(Random random, string input)
    {
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(input);
        var text = input;
        var count = random.Next(1, 5);
        for (var i = 0; i < count; i++)
        {
            var at = text.Length == 0 ? 0 : random.Next(text.Length + 1);
            var span = text.Length - at == 0 ? 0 : random.Next(Math.Min(8, text.Length - at) + 1);
            text = random.Next(5) switch
            {
                0 => text.Insert(at, Interesting[random.Next(Interesting.Length)]),
                1 => text.Remove(at, span),
                2 => text.Remove(at, span).Insert(at, Interesting[random.Next(Interesting.Length)]),
                3 => text.Insert(at, text.Substring(at, span)),
                _ => text.Insert(at, ((char)random.Next(0x20, 0x7F)).ToString()),
            };
        }

        return text;
    }
}
