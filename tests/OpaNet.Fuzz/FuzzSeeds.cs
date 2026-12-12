// -----------------------------------------------------------------------
// <copyright file="FuzzSeeds.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Fuzz;

using System.Globalization;
using System.Text;

/// <summary>
/// Reads <c>testdata/fuzz/&lt;target&gt;/seeds.txt</c>: one JSON string literal per line, ASCII only, so U+FEFF, U+0000
/// and lone surrogates stay escapes in the file (HC-13). Blank lines are skipped.
/// </summary>
public static class FuzzSeeds
{
    /// <summary>The path of a target's seed file under the repository root.</summary>
    public static string RelativePath(string target) => $"testdata/fuzz/{target}/seeds.txt";

    /// <summary>Reads and decodes every literal of the seed file at <paramref name="path"/>.</summary>
    /// <exception cref="FormatException">A line is not a JSON string literal.</exception>
    public static IReadOnlyList<string> Read(string path) => Parse(File.ReadAllLines(path, Encoding.ASCII));

    /// <summary>Decodes every non-blank line of <paramref name="lines"/>.</summary>
    /// <exception cref="FormatException">A line is not a JSON string literal; the message names its 1-based number.</exception>
    public static IReadOnlyList<string> Parse(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var seeds = new List<string>();
        var number = 0;
        foreach (var line in lines)
        {
            number++;
            if (line.Trim().Length > 0)
            {
                seeds.Add(DecodeLiteral(line.Trim()) ?? throw new FormatException($"line {number} is not a JSON string literal"));
            }
        }

        return seeds;
    }

    /// <summary>Decodes one JSON string literal (RFC 8259 grammar, which admits lone-surrogate escapes), or <c>null</c>.</summary>
    public static string? DecodeLiteral(string literal)
    {
        ArgumentNullException.ThrowIfNull(literal);
        if (literal.Length < 2 || literal[0] != '"' || literal[^1] != '"')
        {
            return null;
        }

        var text = new StringBuilder(literal.Length);
        for (var i = 1; i < literal.Length - 1; i++)
        {
            var c = literal[i];
            if (c == '"' || c < 0x20)
            {
                return null;
            }

            if (c != '\\')
            {
                text.Append(c);
                continue;
            }

            if (++i >= literal.Length - 1)
            {
                return null;
            }

            switch (literal[i])
            {
                case '"': text.Append('"'); break;
                case '\\': text.Append('\\'); break;
                case '/': text.Append('/'); break;
                case 'b': text.Append('\b'); break;
                case 'f': text.Append('\f'); break;
                case 'n': text.Append('\n'); break;
                case 'r': text.Append('\r'); break;
                case 't': text.Append('\t'); break;
                case 'u' when i + 4 < literal.Length - 1
                    && ushort.TryParse(literal.AsSpan(i + 1, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var unit):
                    text.Append((char)unit);
                    i += 4;
                    break;
                default: return null;
            }
        }

        return text.ToString();
    }
}
