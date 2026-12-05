// -----------------------------------------------------------------------
// <copyright file="DiagnosticMapper.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.LanguageServer.Analysis;

using System.Text.RegularExpressions;
using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.Rego.Syntax;

/// <summary>
/// Converts engine <see cref="Diagnostic"/>s to LSP diagnostics (architecture.md 4.4.1): the OPA error code becomes
/// the LSP <c>code</c>, ranges are UTF-16, and an unsafe empty slot is relabelled for the designer (C-53).
/// </summary>
public static partial class DiagnosticMapper
{
    /// <summary>The <c>source</c> of every published diagnostic.</summary>
    public const string Source = "opanet";

    /// <summary>The message that replaces <c>var __slot_&lt;n&gt;__ is unsafe</c> (C-53).</summary>
    public const string EmptySlotMessage = "Empty slot: choose a value";

    /// <summary>Maps <paramref name="diagnostic"/> against the text it was reported on.</summary>
    /// <param name="diagnostic">The engine diagnostic.</param>
    /// <param name="text">The document text.</param>
    /// <returns>The LSP diagnostic.</returns>
    public static LspDiagnostic ToLsp(Diagnostic diagnostic, SourceText text)
    {
        ArgumentNullException.ThrowIfNull(diagnostic);
        ArgumentNullException.ThrowIfNull(text);
        var span = SpanOf(diagnostic, text);
        var message = diagnostic.Message;

        if (diagnostic.Code == DiagnosticCodes.UnsafeVarError && SlotVar().Match(message) is { Success: true } slot)
        {
            message = EmptySlotMessage;

            // OPA reports the unsafe expression; narrow the range to the slot itself so the designer can mark it.
            var name = slot.Groups[1].Value;
            var index = text.Text.IndexOf(name, span.Start, StringComparison.Ordinal);
            if (index < 0 || index + name.Length > Math.Max(span.End, span.Start + name.Length))
            {
                index = text.Text.IndexOf(name, StringComparison.Ordinal);
            }

            if (index >= 0)
            {
                span = new TextSpan(index, name.Length);
            }
        }

        var range = text.GetLinePositionSpan(span);
        return new LspDiagnostic(
            new Protocol.Range(ToPosition(range.Start), ToPosition(range.End)),
            ToSeverity(diagnostic.Severity),
            diagnostic.Code,
            Source,
            message);
    }

    private static TextSpan SpanOf(Diagnostic diagnostic, SourceText text)
    {
        var length = text.Text.Length;
        if (diagnostic.Span is { } span && span.Start >= 0 && span.End <= length)
        {
            return span;
        }

        if (diagnostic.Location is { Row: >= 1, Col: >= 1 } location && location.Row <= text.LineCount)
        {
            var start = text.GetOffset(location);
            var end = Math.Min(length, start + (location.Text?.Length ?? 0));
            return TextSpan.FromBounds(start, end);
        }

        return new TextSpan(0, 0);
    }

    private static Position ToPosition(LinePosition position) => new(position.Line, position.Character);

    private static int ToSeverity(DiagnosticSeverity severity) => severity switch
    {
        DiagnosticSeverity.Error => 1,
        DiagnosticSeverity.Warning => 2,
        _ => 3,
    };

    [GeneratedRegex(@"^var (__slot_\d+__) is unsafe", RegexOptions.CultureInvariant)]
    private static partial Regex SlotVar();
}
