// -----------------------------------------------------------------------
// <copyright file="Formatter.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

using System;
using System.Collections.Generic;
using System.Text;

/// <summary>
/// The Rego formatter: a port of upstream <c>v1/format/format.go</c> (<c>opa fmt</c>, Rego v1 target) printing from
/// the lossless tree (implementation-plan Stage 2.4, A7, C-11).
/// </summary>
public static class Formatter
{
    /// <summary>Formats a module as <c>opa fmt</c> does.</summary>
    /// <param name="tree">The parsed module.</param>
    /// <returns>
    /// The formatted text; the unchanged source when the tree has errors or upstream would refuse to format it.
    /// </returns>
    public static string Format(SyntaxTree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        var source = tree.Source.Text;
        if (tree.ContainsErrors)
        {
            return source;
        }

        try
        {
            return FmtWriter.Write(FmtLowering.Lower(tree)) ?? source;
        }
        catch (NotSupportedException)
        {
            return source;
        }
    }

    /// <summary>
    /// Formats the outermost top-level rules and expressions lying wholly inside <paramref name="span"/>, leaving every
    /// byte outside them (and so outside the span) untouched. Used by LSP range formatting and BlockEditPlanner.
    /// </summary>
    /// <remarks>
    /// Each unit (a run of consecutive rules, or one expression: a body literal, a logical operand, a term) is formatted
    /// on its own inside a synthetic module made of the original package and imports, so formatting decisions elsewhere
    /// in the module never disable it, and comments inside the unit move with it. An edit is kept only if applying it
    /// still parses and the result formats to what the whole original module formats to, ignoring only the number of
    /// blank lines between lines (which upstream derives from source rows); this rejects any local result that would
    /// mean something else in context (for example dropped grouping parentheses) or lose a comment.
    /// </remarks>
    /// <param name="tree">The parsed module.</param>
    /// <param name="span">The range to format.</param>
    /// <returns>Non-overlapping changes in source order; empty when nothing changes or the module has errors.</returns>
    public static IReadOnlyList<TextChange> FormatRange(SyntaxTree tree, TextSpan span)
    {
        ArgumentNullException.ThrowIfNull(tree);
        var source = tree.Source.Text;
        var expected = Format(tree);
        if (tree.ContainsErrors || expected == source)
        {
            return [];
        }

        var (headerEnd, units) = SelectUnits(tree, span);
        var header = source[..headerEnd];
        var changes = new List<TextChange>();
        foreach (var unit in units)
        {
            if (FormatUnit(header, source, unit, tree.Options) is not { } text
                || text == source.Substring(unit.Span.Start, unit.Span.Length))
            {
                continue;
            }

            var change = new TextChange(unit.Span, text);
            if (IsEquivalent(tree, [change], expected))
            {
                changes.Add(change);
            }
        }

        return changes.Count <= 1 || IsEquivalent(tree, changes, expected) ? changes : [];
    }

    private static bool IsEquivalent(SyntaxTree tree, List<TextChange> changes, string expected)
    {
        var result = Parser.ParseText(tree.Source.WithChanges(changes).Text, tree.Options);
        if (result.ContainsErrors)
        {
            return false;
        }

        var actual = Format(result);
        return actual == expected || LayoutFingerprint(actual, tree.Options) == LayoutFingerprint(expected, tree.Options);
    }

    // Formatted text with runs of blank lines collapsed: upstream separates rules by a blank line depending on the
    // source rows of neighbouring rules, which a range edit legitimately changes. Tokens (raw strings included),
    // comments, line breaks and indentation stay exact, so any difference in meaning or comments still fails.
    private static string LayoutFingerprint(string formatted, ParserOptions options)
    {
        var builder = new StringBuilder(formatted.Length);
        foreach (var token in Parser.ParseText(formatted, options).GreenRoot.DescendantTokens())
        {
            AppendTrivia(builder, token.LeadingTrivia);
            builder.Append(token.Text);
            AppendTrivia(builder, token.TrailingTrivia);
        }

        return builder.ToString();

        static void AppendTrivia(StringBuilder builder, IReadOnlyList<GreenTrivia> trivia)
        {
            foreach (var item in trivia)
            {
                if (item.Kind != SyntaxKind.NewlineTrivia || builder.Length == 0 || builder[^1] != '\n')
                {
                    builder.Append(item.Kind == SyntaxKind.NewlineTrivia ? "\n" : item.Text);
                }
            }
        }
    }

    private static readonly HashSet<SyntaxKind> ExpressionKinds =
    [
        SyntaxKind.Literal, SyntaxKind.NotExpression, SyntaxKind.LogicalAndExpression, SyntaxKind.LogicalOrExpression,
        SyntaxKind.BinaryExpression, SyntaxKind.UnaryExpression, SyntaxKind.ParenthesizedExpression,
        SyntaxKind.EveryExpression, SyntaxKind.Ref, SyntaxKind.Call, SyntaxKind.ArrayLiteral, SyntaxKind.ObjectLiteral,
        SyntaxKind.SetLiteral, SyntaxKind.ArrayComprehension, SyntaxKind.ObjectComprehension,
        SyntaxKind.SetComprehension, SyntaxKind.TemplateString,
    ];

    private readonly record struct Unit(TextSpan Span, bool IsRule);

    // The end of the package/import header, and the outermost formattable units inside the span in source order.
    private static (int HeaderEnd, List<Unit> Units) SelectUnits(SyntaxTree tree, TextSpan span)
    {
        var units = new List<Unit>();
        var headerEnd = 0;
        var pos = 0;
        var previousWasSelectedRule = false;
        foreach (var child in tree.GreenRoot.Children)
        {
            var childSpan = new TextSpan(pos + child.LeadingTriviaWidth, child.Width);
            if (child.Kind is SyntaxKind.PackageDeclaration or SyntaxKind.ImportDeclaration)
            {
                headerEnd = childSpan.End;
            }

            var selected = child.Kind == SyntaxKind.Rule && childSpan.Length > 0 && span.Contains(childSpan);
            if (selected && previousWasSelectedRule)
            {
                units[^1] = new Unit(TextSpan.FromBounds(units[^1].Span.Start, childSpan.End), IsRule: true);
            }
            else if (selected)
            {
                units.Add(new Unit(childSpan, IsRule: true));
            }
            else if (child.Kind == SyntaxKind.Rule)
            {
                CollectExpressions(child, pos, span, units);
            }

            previousWasSelectedRule = selected;
            pos += child.FullWidth;
        }

        return (headerEnd, units);
    }

    private static void CollectExpressions(GreenNode node, int pos, TextSpan span, List<Unit> units)
    {
        if (node.IsToken)
        {
            return;
        }

        var nodeSpan = new TextSpan(pos + node.LeadingTriviaWidth, node.Width);
        if (!nodeSpan.OverlapsWith(span))
        {
            return;
        }

        if (ExpressionKinds.Contains(node.Kind) && nodeSpan.Length > 0 && span.Contains(nodeSpan))
        {
            units.Add(new Unit(nodeSpan, IsRule: false));
            return;
        }

        foreach (var child in node.Children)
        {
            CollectExpressions(child, pos, span, units);
            pos += child.FullWidth;
        }
    }

    private const string RuleSentinel = "__fmt_range_rule";
    private const string LeadSentinel = "__fmt_range_lead";

    // Formats one unit inside `header + unit` and returns its formatted text re-indented to the unit's position.
    private static string? FormatUnit(string header, string source, Unit unit, ParserOptions options)
    {
        var unitText = source.Substring(unit.Span.Start, unit.Span.Length);
        var synthetic = unit.IsRule
            ? header + "\n\n" + unitText + "\n"
            : header + "\n\n" + RuleSentinel + " if {\n\t" + LeadSentinel + "\n" + unitText + "\n}\n";
        var syntheticTree = Parser.ParseText(synthetic, options);
        if (syntheticTree.ContainsErrors)
        {
            return null;
        }

        var formatted = Format(syntheticTree);
        var formattedTree = Parser.ParseText(formatted, options);
        if (formattedTree.ContainsErrors)
        {
            return null;
        }

        int start, end;
        string formattedIndent;
        if (unit.IsRule)
        {
            var (formattedHeaderEnd, _) = SelectUnits(formattedTree, default);
            start = formattedHeaderEnd;
            while (start < formatted.Length && char.IsWhiteSpace(formatted[start]))
            {
                start++;
            }

            end = formatted.TrimEnd().Length;
            formattedIndent = string.Empty;
        }
        else
        {
            const string Lead = "\n\t" + LeadSentinel + "\n\t";
            const string Tail = "\n}\n";
            var lead = formatted.IndexOf(Lead, StringComparison.Ordinal);
            if (lead < 0 || !formatted.EndsWith(Tail, StringComparison.Ordinal))
            {
                return null;
            }

            start = lead + Lead.Length;
            end = formatted.Length - Tail.Length;
            formattedIndent = "\t";
        }

        if (end <= start)
        {
            return null;
        }

        var protectedRanges = MultiLineTokens(formattedTree, TextSpan.FromBounds(start, end));
        var text = Reindent(formatted, TextSpan.FromBounds(start, end), formattedIndent, LineIndent(source, unit.Span.Start), protectedRanges);

        // A grouping the formatter drops at the top level of a literal is still needed in context.
        return unitText.StartsWith('(') && !text.StartsWith('(') ? "(" + text + ")" : text;
    }

    private static string LineIndent(string text, int offset)
    {
        var lineStart = offset == 0 ? 0 : text.LastIndexOf('\n', offset - 1) + 1;
        var end = lineStart;
        while (end < offset && (text[end] == ' ' || text[end] == '\t'))
        {
            end++;
        }

        return text[lineStart..end];
    }

    // Moves continuation lines from the formatted indentation to the original one, leaving lines that start inside a
    // multi-line token (raw strings, templates) byte for byte.
    private static string Reindent(string formatted, TextSpan span, string formattedIndent, string indent, List<TextSpan> protectedRanges)
    {
        var text = formatted.Substring(span.Start, span.Length);
        if (formattedIndent == indent || !text.Contains('\n', StringComparison.Ordinal))
        {
            return text;
        }

        var sb = new StringBuilder(text.Length);
        var lineStart = 0;
        while (true)
        {
            var nl = text.IndexOf('\n', lineStart);
            if (nl < 0)
            {
                sb.Append(text, lineStart, text.Length - lineStart);
                break;
            }

            sb.Append(text, lineStart, nl + 1 - lineStart);
            lineStart = nl + 1;
            var absolute = span.Start + lineStart;
            if (lineStart < text.Length
                && text[lineStart] != '\n'
                && !protectedRanges.Exists(r => absolute > r.Start && absolute < r.End)
                && string.CompareOrdinal(text, lineStart, formattedIndent, 0, formattedIndent.Length) == 0)
            {
                sb.Append(indent);
                lineStart += formattedIndent.Length;
            }
        }

        return sb.ToString();
    }

    private static List<TextSpan> MultiLineTokens(SyntaxTree tree, TextSpan within)
    {
        var ranges = new List<TextSpan>();
        var pos = 0;
        foreach (var token in tree.GreenRoot.DescendantTokens())
        {
            var tokenSpan = new TextSpan(pos + token.LeadingWidth, token.Text.Length);
            if (token.Text.Contains('\n', StringComparison.Ordinal) && within.OverlapsWith(tokenSpan))
            {
                ranges.Add(tokenSpan);
            }

            pos += token.FullWidth;
        }

        return ranges;
    }
}
