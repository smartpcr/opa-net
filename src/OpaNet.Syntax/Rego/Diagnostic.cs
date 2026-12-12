// -----------------------------------------------------------------------
// <copyright file="Diagnostic.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego;

using System.Globalization;
using OpaNet.Rego.Syntax;

/// <summary>
/// One error or warning, flowing unchanged from the parser and compiler to <see cref="RegoCompileException"/>,
/// CLI output, HTTP bodies and LSP diagnostics (architecture.md 3.1, 6.4).
/// </summary>
/// <param name="Code">OPA error code, e.g. <see cref="DiagnosticCodes.ParseError"/> (tech-spec 7.1).</param>
/// <param name="Message">Message text, ported verbatim from OPA (C-9).</param>
/// <param name="Location">OPA location (1-based row, code-point column); <see langword="null"/> when the error has none.</param>
/// <param name="Severity">Severity.</param>
/// <param name="Span">The same range in UTF-16 offsets, used for LSP ranges.</param>
public sealed record Diagnostic(string Code, string Message, Location? Location, DiagnosticSeverity Severity,
                                TextSpan? Span = null)
{
    /// <summary>Creates an error diagnostic.</summary>
    public static Diagnostic Error(string code, string message, Location? location = null, TextSpan? span = null) => // additive
        new(code, message, location, DiagnosticSeverity.Error, span);

    /// <summary>
    /// Gets the detail lines OPA's <c>ast.ErrorDetails.Lines()</c> attaches (e.g. a type error's <c>left  : ...</c>
    /// and <c>right : ...</c>); empty when there are none.
    /// </summary>
    public IReadOnlyList<string> Details { get; init; } = []; // additive

    /// <summary>
    /// Gets a value indicating whether OPA reports this parse error without a <c>ParserErrorDetail</c> (the source
    /// line and caret), as for errors built with <c>ast.NewError</c> rather than by the parser itself (e.g. the
    /// rego.v1 rule checks of <c>rego_v1.go checkRegoV1Rule</c>).
    /// </summary>
    public bool OmitsParserDetail { get; init; } // additive

    /// <summary>
    /// Formats the diagnostic as OPA's <c>ast.Error.Error()</c> does: <c>file:row: code: message</c> when the
    /// location has a file, <c>row:col: code: message</c> when it does not, and <c>code: message</c> without one,
    /// followed by each detail line on its own tab-indented line.
    /// </summary>
    public override string ToString()
    {
        var message = this.Code + ": " + this.Message + string.Concat(this.Details.Select(d => "\n\t" + d));
        if (this.Location is not { } location)
        {
            return message;
        }

        var prefix = location.File.Length > 0
            ? location.File + ":" + location.Row.ToString(CultureInfo.InvariantCulture)
            : location.Row.ToString(CultureInfo.InvariantCulture) + ":" + location.Col.ToString(CultureInfo.InvariantCulture);
        return prefix + ": " + message;
    }
}
