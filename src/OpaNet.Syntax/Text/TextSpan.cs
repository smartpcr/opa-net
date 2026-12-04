// -----------------------------------------------------------------------
// <copyright file="TextSpan.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

/// <summary>
/// A range of a <see cref="SourceText"/> in UTF-16 code-unit offsets, the internal coordinate system of the
/// syntax layer (architecture.md 3.1). Convert to OPA or LSP coordinates through <see cref="SourceText"/>.
/// </summary>
/// <param name="Start">0-based UTF-16 offset of the first character.</param>
/// <param name="Length">Number of UTF-16 code units.</param>
public readonly record struct TextSpan(int Start, int Length)
{
    /// <summary>Gets the exclusive end offset.</summary>
    public int End => this.Start + this.Length;

    /// <summary>Gets a value indicating whether the span is empty.</summary>
    public bool IsEmpty => this.Length == 0;

    /// <summary>Creates a span from inclusive <paramref name="start"/> to exclusive <paramref name="end"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The bounds are negative or reversed.</exception>
    public static TextSpan FromBounds(int start, int end)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfLessThan(end, start);
        return new TextSpan(start, end - start);
    }

    /// <summary>Returns whether <paramref name="offset"/> is inside the span (end exclusive).</summary>
    public bool Contains(int offset) => offset >= this.Start && offset < this.End;

    /// <summary>Returns whether <paramref name="span"/> lies entirely inside this span.</summary>
    public bool Contains(TextSpan span) => span.Start >= this.Start && span.End <= this.End;

    /// <summary>Returns whether the two spans share at least one character.</summary>
    public bool OverlapsWith(TextSpan span) => Math.Max(this.Start, span.Start) < Math.Min(this.End, span.End);

    /// <inheritdoc/>
    public override string ToString() => $"[{this.Start}..{this.End})";
}
