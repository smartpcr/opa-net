// -----------------------------------------------------------------------
// <copyright file="GreenTrivia.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

/// <summary>Position-free trivia (whitespace, newline, comment, byte-order mark) held by a <see cref="GreenToken"/>.</summary>
/// <param name="Kind">A trivia kind (<see cref="SyntaxFacts.IsTrivia"/>).</param>
/// <param name="Text">The exact source text.</param>
public sealed record GreenTrivia(SyntaxKind Kind, string Text);

/// <summary>
/// A diagnostic stored on a green node, positioned relative to that node's full start so the node stays
/// position-free and re-usable. <see cref="SyntaxTree.Diagnostics"/> turns it into an absolute <see cref="Diagnostic"/>.
/// </summary>
/// <param name="Code">OPA error code, e.g. <see cref="DiagnosticCodes.ParseError"/>.</param>
/// <param name="Message">Message text, verbatim from upstream (C-9).</param>
/// <param name="Offset">Start relative to the full start of the owning green node, in UTF-16 units.</param>
/// <param name="Length">Length of the located text, in UTF-16 units.</param>
public readonly record struct GreenDiagnostic(string Code, string Message, int Offset, int Length)
{
    /// <summary>Gets a value indicating whether OPA reports this error without a parser detail (<see cref="Diagnostic.OmitsParserDetail"/>).</summary>
    public bool OmitsParserDetail { get; init; }

    /// <summary>Creates a <c>rego_parse_error</c> at <paramref name="offset"/> relative to the owning node.</summary>
    public static GreenDiagnostic ParseError(string message, int offset, int length = 0) =>
        new(DiagnosticCodes.ParseError, message, offset, length);

    /// <summary>Rebases an absolute diagnostic (e.g. from the lexer) to a node whose full start is <paramref name="fullStart"/>.</summary>
    public static GreenDiagnostic FromAbsolute(Diagnostic diagnostic, int fullStart)
    {
        ArgumentNullException.ThrowIfNull(diagnostic);
        var span = diagnostic.Span ?? new TextSpan(fullStart, 0);
        return new GreenDiagnostic(diagnostic.Code, diagnostic.Message, span.Start - fullStart, span.Length)
        {
            OmitsParserDetail = diagnostic.OmitsParserDetail,
        };
    }
}
