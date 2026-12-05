// -----------------------------------------------------------------------
// <copyright file="SlotGuard.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Designer.Eval;

using System.Text.RegularExpressions;
using OpaNet.Rego.Syntax;

/// <summary>
/// Finds the designer's reserved <c>__slot_&lt;n&gt;__</c> placeholders (architecture.md 3.6.3, C-53). The compiler
/// only reports an unbound slot (as <c>rego_unsafe_var_error</c>), but <c>/api/v1/eval</c> must refuse while any slot
/// remains, so a bound one (<c>__slot_3__ := 1</c>) is reported here with the same code. Only identifier tokens
/// count; the same text inside a string or comment is not a slot.
/// </summary>
internal static partial class SlotGuard
{
    /// <summary>Returns one <c>rego_unsafe_var_error</c> per slot identifier in the modules or the query.</summary>
    /// <param name="modules">The modules to compile, keyed by path.</param>
    /// <param name="query">The query text.</param>
    /// <param name="version">The baseline Rego version.</param>
    /// <returns>The slot diagnostics, in path then source order.</returns>
    public static IReadOnlyList<Diagnostic> Find(IReadOnlyDictionary<string, string> modules, string query, RegoVersion version)
    {
        var found = new List<Diagnostic>();
        foreach (var (path, text) in modules.OrderBy(m => m.Key, StringComparer.Ordinal))
        {
            Scan(SourceText.From(text, path), version, found);
        }

        Scan(SourceText.From(query), version, found);
        return found;
    }

    /// <summary>Appends the slots the compiler did not already report at the same position.</summary>
    /// <param name="errors">The compile errors.</param>
    /// <param name="slots">The slot diagnostics from <see cref="Find"/>.</param>
    /// <returns>The merged errors.</returns>
    public static IEnumerable<Diagnostic> Merge(IReadOnlyList<Diagnostic> errors, IReadOnlyList<Diagnostic> slots)
    {
        var reported = errors
            .Where(e => e.Code == DiagnosticCodes.UnsafeVarError && e.Location is not null)
            .Select(e => (e.Location!.File, e.Location.Row, e.Location.Col))
            .ToHashSet();
        return errors.Concat(slots.Where(s => !reported.Contains((s.Location!.File, s.Location.Row, s.Location.Col))));
    }

    private static void Scan(SourceText source, RegoVersion version, List<Diagnostic> found)
    {
        foreach (var token in Lexer.Lex(source, version).Tokens)
        {
            if (token.Kind == SyntaxKind.IdentifierToken && SlotPattern().IsMatch(token.Text))
            {
                found.Add(Diagnostic.Error(
                    DiagnosticCodes.UnsafeVarError,
                    $"var {token.Text} is unsafe",
                    source.GetLocation(token.Span),
                    token.Span));
            }
        }
    }

    [GeneratedRegex(@"^__slot_[0-9]+__$", RegexOptions.CultureInvariant)]
    private static partial Regex SlotPattern();
}
