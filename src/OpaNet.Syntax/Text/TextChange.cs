// -----------------------------------------------------------------------
// <copyright file="TextChange.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

/// <summary>Replaces <see cref="Span"/> of a <see cref="SourceText"/> with <see cref="NewText"/>.</summary>
/// <param name="Span">The replaced range, in UTF-16 offsets of the text the change is applied to.</param>
/// <param name="NewText">The replacement text; empty for a deletion.</param>
public readonly record struct TextChange(TextSpan Span, string NewText);
