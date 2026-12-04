// -----------------------------------------------------------------------
// <copyright file="SourceText.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

using System.Collections.ObjectModel;
using System.Text;

/// <summary>
/// Immutable Rego source text with a line map (architecture.md 2.1, 3.1). Internally every position is a UTF-16
/// offset (<see cref="TextSpan"/>); this class is the <b>only</b> place that converts those offsets to the two
/// external coordinate systems:
/// <list type="bullet">
/// <item>OPA <see cref="Location"/>: 1-based row, 1-based column counted in UTF-8 bytes, byte offset.</item>
/// <item>LSP <see cref="LinePosition"/>: 0-based line, 0-based character counted in UTF-16 code units.</item>
/// </list>
/// Lines are terminated by <c>\n</c> (so <c>\r\n</c> too); a lone <c>\r</c> does not end a line, matching how
/// OPA's scanner counts rows. Instances are thread-safe.
/// </summary>
public sealed class SourceText
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    private readonly string text;
    private readonly int[] lineStarts;
    private readonly int[] lineByteStarts;

    private SourceText(string text, string? uri, int? version)
    {
        this.text = text;
        this.Uri = uri;
        this.Version = version;

        var starts = new List<int> { 0 };
        var byteStarts = new List<int> { 0 };
        var lineStart = 0;
        var byteOffset = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                byteOffset += Utf8.GetByteCount(text.AsSpan(lineStart, i + 1 - lineStart));
                lineStart = i + 1;
                starts.Add(lineStart);
                byteStarts.Add(byteOffset);
            }
        }

        this.lineStarts = [.. starts];
        this.lineByteStarts = [.. byteStarts];
        this.LineStarts = new ReadOnlyCollection<int>(this.lineStarts);
    }

    /// <summary>Gets the document URI or module path; <see cref="Location.File"/> is taken from it.</summary>
    public string? Uri { get; }

    /// <summary>Gets the LSP document version, if the text came from an editor.</summary>
    public int? Version { get; }

    /// <summary>Gets the full text.</summary>
    public string Text => this.text;

    /// <summary>Gets the length in UTF-16 code units.</summary>
    public int Length => this.text.Length;

    /// <summary>Gets the UTF-16 offset at which each line starts; the first entry is always 0.</summary>
    public IReadOnlyList<int> LineStarts { get; }

    /// <summary>Gets the number of lines (one more than the number of <c>\n</c> characters).</summary>
    public int LineCount => this.lineStarts.Length;

    /// <summary>Gets the UTF-16 code unit at <paramref name="offset"/>.</summary>
    public char this[int offset] => this.text[offset];

    /// <summary>Creates a source text from a string.</summary>
    public static SourceText From(string text, string? uri = null, int? version = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new SourceText(text, uri, version);
    }

    /// <summary>
    /// Creates a source text from UTF-8 bytes. A leading byte-order mark is kept as U+FEFF so the text still
    /// round-trips to the original bytes; invalid sequences decode to U+FFFD.
    /// </summary>
    public static SourceText From(ReadOnlySpan<byte> utf8, string? uri = null, int? version = null) =>
        new(Utf8.GetString(utf8), uri, version);

    /// <summary>Returns the UTF-8 encoding of the text (no byte-order mark is added).</summary>
    public byte[] ToUtf8Bytes() => Utf8.GetBytes(this.text);

    /// <inheritdoc/>
    public override string ToString() => this.text;

    /// <summary>Returns the text of <paramref name="span"/>.</summary>
    public string ToString(TextSpan span)
    {
        this.CheckSpan(span);
        return this.text.Substring(span.Start, span.Length);
    }

    /// <summary>Returns the 0-based line containing UTF-16 <paramref name="offset"/> (0..<see cref="Length"/>).</summary>
    public int GetLineIndex(int offset)
    {
        this.CheckOffset(offset);
        var index = Array.BinarySearch(this.lineStarts, offset);
        return index >= 0 ? index : ~index - 1;
    }

    /// <summary>Returns the span of line <paramref name="line"/> excluding its terminator (<c>\n</c> or <c>\r\n</c>).</summary>
    public TextSpan GetLineSpan(int line)
    {
        this.CheckLine(line);
        var start = this.lineStarts[line];
        if (line + 1 == this.lineStarts.Length)
        {
            return TextSpan.FromBounds(start, this.text.Length);
        }

        var end = this.lineStarts[line + 1] - 1;
        if (end > start && this.text[end - 1] == '\r')
        {
            end--;
        }

        return TextSpan.FromBounds(start, end);
    }

    /// <summary>Converts a UTF-16 offset to an LSP position.</summary>
    public LinePosition GetLinePosition(int offset)
    {
        var line = this.GetLineIndex(offset);
        return new LinePosition(line, offset - this.lineStarts[line]);
    }

    /// <summary>Converts a span to an LSP range.</summary>
    public LinePositionSpan GetLinePositionSpan(TextSpan span)
    {
        this.CheckSpan(span);
        return new LinePositionSpan(this.GetLinePosition(span.Start), this.GetLinePosition(span.End));
    }

    /// <summary>
    /// Converts an LSP position to a UTF-16 offset. As LSP specifies, a character past the end of the line
    /// resolves to the end of the line.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The line does not exist or a component is negative.</exception>
    public int GetOffset(LinePosition position)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(position.Character, nameof(position));
        var line = this.GetLineSpan(position.Line);
        return line.Start + Math.Min(position.Character, line.Length);
    }

    /// <summary>Returns the 0-based UTF-8 byte offset of UTF-16 <paramref name="offset"/>.</summary>
    public int GetByteOffset(int offset)
    {
        var line = this.GetLineIndex(offset);
        return this.lineByteStarts[line] + this.ByteCount(this.lineStarts[line], offset);
    }

    /// <summary>
    /// Returns the OPA location of <paramref name="span"/>: the row, byte column and byte offset of its start,
    /// and its text.
    /// </summary>
    public Location GetLocation(TextSpan span)
    {
        this.CheckSpan(span);
        var line = this.GetLineIndex(span.Start);
        var lineStart = this.lineStarts[line];
        var column = this.ByteCount(lineStart, span.Start);
        return new Location(
            this.Uri ?? string.Empty,
            line + 1,
            column + 1,
            this.lineByteStarts[line] + column,
            this.text.Substring(span.Start, span.Length));
    }

    /// <summary>Converts an LSP position to an (empty-text) OPA location.</summary>
    public Location ToLocation(LinePosition position) => this.GetLocation(new TextSpan(this.GetOffset(position), 0));

    /// <summary>
    /// Converts an OPA location to an LSP position using its <see cref="Location.Row"/> and byte
    /// <see cref="Location.Col"/>. A column inside a multi-byte character resolves to that character's start;
    /// a column past the end of the line resolves to the end of the line.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The row does not exist or the column is less than 1.</exception>
    public LinePosition ToLinePosition(Location location)
    {
        ArgumentNullException.ThrowIfNull(location);
        ArgumentOutOfRangeException.ThrowIfLessThan(location.Col, 1, nameof(location));
        var line = location.Row - 1;
        var span = this.GetLineSpan(line);

        var remaining = location.Col - 1;
        var offset = span.Start;
        while (offset < span.End && remaining > 0)
        {
            Rune.DecodeFromUtf16(this.text.AsSpan(offset, span.End - offset), out var rune, out var consumed);
            var bytes = rune.Utf8SequenceLength;
            if (bytes > remaining)
            {
                break;
            }

            remaining -= bytes;
            offset += consumed;
        }

        return new LinePosition(line, offset - span.Start);
    }

    /// <summary>Converts an OPA location (row and byte column) to a UTF-16 offset.</summary>
    public int GetOffset(Location location) => this.GetOffset(this.ToLinePosition(location));

    /// <summary>
    /// Returns a new text with <paramref name="changes"/> applied. Every span is relative to this text; spans must
    /// not overlap (they may touch). Uri and version are kept. To apply LSP <c>didChange</c> events, which are
    /// sequential, call this once per event.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A span lies outside this text.</exception>
    /// <exception cref="ArgumentException">Two spans overlap.</exception>
    public SourceText WithChanges(params TextChange[] changes) => this.WithChanges((IEnumerable<TextChange>)changes);

    /// <inheritdoc cref="WithChanges(TextChange[])"/>
    public SourceText WithChanges(IEnumerable<TextChange> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var ordered = changes.Select((change, index) => (change, index))
            .OrderBy(c => c.change.Span.Start)
            .ThenBy(c => c.index)
            .Select(c => c.change)
            .ToArray();
        if (ordered.Length == 0)
        {
            return this;
        }

        var builder = new StringBuilder(this.text.Length);
        var position = 0;
        foreach (var change in ordered)
        {
            this.CheckSpan(change.Span);
            if (change.Span.Start < position)
            {
                throw new ArgumentException($"Text change {change.Span} overlaps a preceding change.", nameof(changes));
            }

            builder.Append(this.text, position, change.Span.Start - position).Append(change.NewText);
            position = change.Span.End;
        }

        builder.Append(this.text, position, this.text.Length - position);
        return new SourceText(builder.ToString(), this.Uri, this.Version);
    }

    /// <summary>Returns the same text with another LSP document version.</summary>
    public SourceText WithVersion(int? version) => // additive
        version == this.Version ? this : new SourceText(this.text, this.Uri, version);

    private int ByteCount(int start, int end) => Utf8.GetByteCount(this.text.AsSpan(start, end - start));

    private void CheckOffset(int offset)
    {
        if ((uint)offset > (uint)this.text.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), offset, $"Offset must be between 0 and {this.text.Length}.");
        }
    }

    private void CheckSpan(TextSpan span)
    {
        if (span.Start < 0 || span.Length < 0 || span.End > this.text.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(span), span, $"Span must lie within 0..{this.text.Length}.");
        }
    }

    private void CheckLine(int line)
    {
        if ((uint)line >= (uint)this.lineStarts.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(line), line, $"Line must be between 0 and {this.lineStarts.Length - 1}.");
        }
    }
}
