// -----------------------------------------------------------------------
// <copyright file="SyntaxTrivia.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

/// <summary>Whitespace, a line terminator, a comment or a byte-order mark attached to a token.</summary>
/// <param name="Kind">A trivia kind (<see cref="SyntaxFacts.IsTrivia"/>).</param>
/// <param name="Text">The exact source text.</param>
/// <param name="Span">Location in the source, in UTF-16 offsets.</param>
public readonly record struct SyntaxTrivia(SyntaxKind Kind, string Text, TextSpan Span);
