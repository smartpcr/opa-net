// -----------------------------------------------------------------------
// <copyright file="FlowSequence.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Ledger;

/// <summary>One item of a YAML flow sequence: its value and the character span of its token in the source text.</summary>
/// <param name="Value">The scalar value (quotes removed).</param>
/// <param name="Start">Offset of the token's first character.</param>
/// <param name="End">Offset just past the token's last character.</param>
public readonly record struct FlowItem(string Value, int Start, int End);

/// <summary>
/// A YAML flow sequence of scalars (<c>[a, b, c]</c>, possibly wrapped over several lines) located in its source text,
/// so it can be edited in place without re-serializing the document (AD-6, F-8).
/// </summary>
public sealed class FlowSequence
{
    private FlowSequence(int start, int end, IReadOnlyList<FlowItem> items)
    {
        this.Start = start;
        this.End = end;
        this.Items = items;
    }

    /// <summary>Gets the offset of the opening <c>[</c>.</summary>
    public int Start { get; }

    /// <summary>Gets the offset just past the closing <c>]</c>.</summary>
    public int End { get; }

    /// <summary>Gets the items in order.</summary>
    public IReadOnlyList<FlowItem> Items { get; }

    /// <summary>Scans the flow sequence whose <c>[</c> is at <paramref name="start"/>.</summary>
    /// <param name="text">The whole document.</param>
    /// <param name="start">Offset of the opening <c>[</c>.</param>
    /// <returns>The located sequence.</returns>
    /// <exception cref="FormatException">The node is not a flow sequence of scalars.</exception>
    public static FlowSequence Scan(string text, int start)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (start < 0 || start >= text.Length || text[start] != '[')
        {
            throw new FormatException($"expected a flow sequence '[' at offset {start}");
        }

        var items = new List<FlowItem>();
        var i = start + 1;
        var expectItem = true;
        while (true)
        {
            i = SkipBlank(text, i);
            if (i >= text.Length)
            {
                throw new FormatException($"unterminated flow sequence starting at offset {start}");
            }

            var c = text[i];
            if (c == ']')
            {
                return new FlowSequence(start, i + 1, items);
            }

            if (c == ',')
            {
                if (expectItem)
                {
                    throw new FormatException($"empty flow sequence item at offset {i}");
                }

                expectItem = true;
                i++;
                continue;
            }

            if (!expectItem)
            {
                throw new FormatException($"expected ',' or ']' at offset {i}");
            }

            if (c is '[' or '{')
            {
                throw new FormatException($"nested collection at offset {i}; tags must be scalars");
            }

            var item = c is '\'' or '"' ? ScanQuoted(text, i) : ScanPlain(text, i);
            items.Add(item);
            i = item.End;
            expectItem = false;
        }
    }

    private static int SkipBlank(string text, int i)
    {
        while (i < text.Length)
        {
            var c = text[i];
            if (c is ' ' or '\t' or '\r' or '\n')
            {
                i++;
            }
            else if (c == '#' && i > 0 && text[i - 1] is ' ' or '\t' or '\r' or '\n')
            {
                while (i < text.Length && text[i] != '\n')
                {
                    i++;
                }
            }
            else
            {
                break;
            }
        }

        return i;
    }

    private static FlowItem ScanQuoted(string text, int start)
    {
        var quote = text[start];
        var value = new System.Text.StringBuilder();
        var i = start + 1;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == quote)
            {
                if (quote == '\'' && i + 1 < text.Length && text[i + 1] == '\'')
                {
                    value.Append('\'');
                    i += 2;
                    continue;
                }

                return new FlowItem(value.ToString(), start, i + 1);
            }

            if (quote == '"' && c == '\\' && i + 1 < text.Length)
            {
                value.Append(text[i + 1]);
                i += 2;
                continue;
            }

            value.Append(c);
            i++;
        }

        throw new FormatException($"unterminated quoted scalar at offset {start}");
    }

    private static FlowItem ScanPlain(string text, int start)
    {
        var i = start;
        var end = start;
        while (i < text.Length)
        {
            var c = text[i];
            if (c is ',' or ']' or '\r' or '\n')
            {
                break;
            }

            if (c == '#' && i > start && text[i - 1] is ' ' or '\t')
            {
                break;
            }

            i++;
            if (c is not (' ' or '\t'))
            {
                end = i;
            }
        }

        return new FlowItem(text[start..end], start, end);
    }
}
