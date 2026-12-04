// -----------------------------------------------------------------------
// <copyright file="LinePosition.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

/// <summary>
/// A position in LSP coordinates (the LSP <c>Position</c>): 0-based line and 0-based character counted in
/// UTF-16 code units. Convert to and from OPA <see cref="Location"/> only through <see cref="SourceText"/>.
/// </summary>
/// <param name="Line">0-based line.</param>
/// <param name="Character">0-based UTF-16 code-unit offset within the line.</param>
public readonly record struct LinePosition(int Line, int Character) : IComparable<LinePosition>
{
    /// <inheritdoc/>
    public int CompareTo(LinePosition other) =>
        this.Line != other.Line ? this.Line.CompareTo(other.Line) : this.Character.CompareTo(other.Character);

    /// <inheritdoc/>
    public override string ToString() => $"{this.Line}:{this.Character}";
}

/// <summary>A range in LSP coordinates (the LSP <c>Range</c>), end exclusive.</summary>
/// <param name="Start">The start position.</param>
/// <param name="End">The exclusive end position.</param>
public readonly record struct LinePositionSpan(LinePosition Start, LinePosition End);
