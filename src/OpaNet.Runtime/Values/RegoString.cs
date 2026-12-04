// -----------------------------------------------------------------------
// <copyright file="RegoString.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime;

using System.Text;

/// <summary>
/// Rego string. Ordering, length, indexing and substring are by Unicode code point (<see cref="Rune"/>),
/// not by UTF-16 unit (C-8). An unpaired surrogate counts as one code point.
/// </summary>
public sealed class RegoString : RegoValue
{
    private int codePointLength = -1;

    /// <summary>Initializes a new instance of the <see cref="RegoString"/> class.</summary>
    public RegoString(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        this.Value = value;
    }

    /// <summary>Gets the empty string.</summary>
    public static RegoString Empty { get; } = new(string.Empty);

    /// <summary>Gets the UTF-16 value.</summary>
    public string Value { get; }

    /// <inheritdoc/>
    public override RegoValueKind Kind => RegoValueKind.String;

    /// <summary>Gets the number of Unicode code points.</summary>
    public int CodePointLength
    {
        get
        {
            if (this.codePointLength < 0)
            {
                var count = 0;
                foreach (var unused in this.Value.EnumerateRunes())
                {
                    count++;
                }

                this.codePointLength = count;
            }

            return this.codePointLength;
        }
    }

    /// <summary>Compares two strings by Unicode code point (UTF-8 byte order), unlike <see cref="string.CompareOrdinal(string, string)"/>.</summary>
    public static int CompareCodePoints(string left, string right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        var mismatch = left.AsSpan().CommonPrefixLength(right);
        if (mismatch == left.Length || mismatch == right.Length)
        {
            return left.Length.CompareTo(right.Length);
        }

        return CodePointRank(left[mismatch]).CompareTo(CodePointRank(right[mismatch]));
    }

    /// <summary>Returns the code point at <paramref name="index"/> (a code-point index).</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside the string.</exception>
    public Rune GetCodePoint(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        foreach (var rune in this.Value.EnumerateRunes())
        {
            if (index-- == 0)
            {
                return rune;
            }
        }

        throw new ArgumentOutOfRangeException(nameof(index));
    }

    /// <summary>
    /// Returns up to <paramref name="length"/> code points starting at code point <paramref name="start"/>
    /// (OPA <c>substring</c>): a negative length takes the rest, a start past the end yields <c>""</c>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="start"/> is negative.</exception>
    public RegoString Substring(int start, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        var startUnit = this.Utf16Offset(0, start);
        var endUnit = length < 0 ? this.Value.Length : this.Utf16Offset(startUnit, length);
        return startUnit == 0 && endUnit == this.Value.Length
            ? this
            : new RegoString(this.Value[startUnit..endUnit]);
    }

    /// <inheritdoc/>
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(this.Value);

    /// <inheritdoc/>
    public override string ToString() => this.Value;

    private protected override int CompareSameKind(RegoValue other) => CompareCodePoints(this.Value, ((RegoString)other).Value);

    private protected override bool EqualsSameKind(RegoValue other) => string.Equals(this.Value, ((RegoString)other).Value, StringComparison.Ordinal);

    // Surrogates (U+D800..U+DFFF) encode code points above U+FFFF, so they must sort after U+E000..U+FFFF.
    private static int CodePointRank(char c) => c >= 0xE000 ? c - 0x800 : c >= 0xD800 ? c + 0x2000 : c;

    // UTF-16 offset reached by advancing count code points from fromUnit (clamped to the end).
    private int Utf16Offset(int fromUnit, int count)
    {
        var offset = fromUnit;
        var remaining = this.Value.AsSpan(fromUnit);
        while (count-- > 0 && !remaining.IsEmpty)
        {
            // An invalid sequence decodes as one replacement rune consuming its units, so offsets stay exact.
            Rune.DecodeFromUtf16(remaining, out _, out var consumed);
            offset += consumed;
            remaining = remaining[consumed..];
        }

        return offset;
    }
}
