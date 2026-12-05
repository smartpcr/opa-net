// -----------------------------------------------------------------------
// <copyright file="DocumentSymbolProvider.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.LanguageServer.Features;

using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.Rego.Syntax;

/// <summary>
/// <c>textDocument/documentSymbol</c> (architecture.md 4.4.1): the package with its rules as children, read from the
/// lossless tree so rules with syntax errors are still listed. Without a package path the rules are top level.
/// </summary>
internal static class DocumentSymbolProvider
{
    public static IReadOnlyList<DocumentSymbol> Symbols(SyntaxTree tree)
    {
        var source = tree.Source;
        var rules = SyntaxQueries.Rules(tree)
            .Select(r => new DocumentSymbol(
                r.Name,
                SyntaxQueries.Compact(r.Head.ToString()),
                r.IsFunction ? SymbolKind.Function : SymbolKind.Variable,
                LspText.ToRange(source, r.Node.Span),
                LspText.ToRange(source, r.NameNode.Span)))
            .ToList();

        if (SyntaxQueries.Package(tree) is not { } package)
        {
            return rules;
        }

        var declaration = package.Node.Parent!;
        var end = tree.Root.ChildNodes().Where(n => n.Kind != SyntaxKind.EndOfFileToken && !n.Span.IsEmpty).Select(n => n.Span.End).DefaultIfEmpty(declaration.Span.End).Max();
        return
        [
            new DocumentSymbol(
                package.Path,
                null,
                SymbolKind.Package,
                LspText.ToRange(source, TextSpan.FromBounds(declaration.Span.Start, end)),
                LspText.ToRange(source, package.Node.Span),
                rules),
        ];
    }
}

/// <summary><c>textDocument/formatting</c> and <c>rangeFormatting</c> via the <c>opa fmt</c> port (<see cref="Formatter"/>).</summary>
internal static class FormattingProvider
{
    /// <summary>Returns one edit replacing the whole text with its formatted form; none when formatted or broken.</summary>
    public static IReadOnlyList<TextEdit> Format(SyntaxTree tree)
    {
        var source = tree.Source;
        var formatted = Formatter.Format(tree);
        return string.Equals(formatted, source.Text, StringComparison.Ordinal)
            ? []
            : [new TextEdit(LspText.ToRange(source, new TextSpan(0, source.Length)), formatted)];
    }

    /// <summary>Returns the edits formatting the rules and expressions wholly inside <paramref name="range"/>.</summary>
    public static IReadOnlyList<TextEdit> FormatRange(SyntaxTree tree, Protocol.Range range)
    {
        var source = tree.Source;
        var span = TextSpan.FromBounds(LspText.ToOffset(source, range.Start), LspText.ToOffset(source, range.End));
        return [.. Formatter.FormatRange(tree, span).Select(c => new TextEdit(LspText.ToRange(source, c.Span), c.NewText))];
    }
}
