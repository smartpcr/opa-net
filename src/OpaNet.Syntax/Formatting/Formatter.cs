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
    /// Formats the outermost top-level rules and body expressions lying wholly inside <paramref name="span"/>, leaving
    /// every byte outside them (and so outside the span) untouched. Used by LSP range formatting and BlockEditPlanner.
    /// </summary>
    /// <param name="tree">The parsed module.</param>
    /// <param name="span">The range to format.</param>
    /// <returns>
    /// Non-overlapping changes in source order: one per run of consecutive covered rules and one per covered expression
    /// outside them; empty when nothing changes or the module cannot be formatted.
    /// </returns>
    public static IReadOnlyList<TextChange> FormatRange(SyntaxTree tree, TextSpan span)
    {
        ArgumentNullException.ThrowIfNull(tree);
        var source = tree.Source.Text;
        var formatted = Format(tree);
        if (formatted == source)
        {
            return [];
        }

        var formattedTree = Parser.ParseText(formatted, tree.Options);
        if (formattedTree.ContainsErrors)
        {
            return [];
        }

        var before = Units.Of(tree);
        var after = Units.Of(formattedTree);
        var rulesMatch = before.Rules.Count == after.Rules.Count;
        var literalsMatch = before.Literals.Count == after.Literals.Count;

        var changes = new List<TextChange>();
        var covered = new List<TextSpan>();
        if (rulesMatch)
        {
            for (var i = 0; i < before.Rules.Count; i++)
            {
                if (!span.Contains(before.Rules[i].Span))
                {
                    continue;
                }

                var last = i;
                while (last + 1 < before.Rules.Count && span.Contains(before.Rules[last + 1].Span))
                {
                    last++;
                }

                var oldSpan = TextSpan.FromBounds(before.Rules[i].Span.Start, before.Rules[last].Span.End);
                var newSpan = TextSpan.FromBounds(after.Rules[i].Span.Start, after.Rules[last].Span.End);
                covered.Add(oldSpan);
                AddChange(changes, source, oldSpan, formatted.Substring(newSpan.Start, newSpan.Length));
                i = last;
            }
        }

        if (literalsMatch)
        {
            for (var i = 0; i < before.Literals.Count; i++)
            {
                var old = before.Literals[i];
                if (!span.Contains(old.Span) || covered.Exists(c => c.Contains(old.Span)))
                {
                    continue;
                }

                var formattedUnit = after.Literals[i];
                if (old.Shape != formattedUnit.Shape)
                {
                    return [];
                }

                covered.Add(old.Span);
                var text = Reindent(formatted, formattedUnit, LineIndent(source, old.Span.Start), formattedTree);
                AddChange(changes, source, old.Span, text);
            }
        }

        changes.Sort((x, y) => x.Span.Start.CompareTo(y.Span.Start));
        return changes;
    }

    private static void AddChange(List<TextChange> changes, string source, TextSpan oldSpan, string newText)
    {
        if (newText != source.Substring(oldSpan.Start, oldSpan.Length))
        {
            changes.Add(new TextChange(oldSpan, newText));
        }
    }

    private static string LineIndent(string text, int offset)
    {
        var lineStart = text.LastIndexOf('\n', Math.Max(0, offset - 1)) + 1;
        if (offset == 0)
        {
            lineStart = 0;
        }

        var end = lineStart;
        while (end < offset && (text[end] == ' ' || text[end] == '\t'))
        {
            end++;
        }

        return text[lineStart..end];
    }

    // Moves the continuation lines of a formatted expression from its formatted indentation to the original one,
    // leaving lines that start inside a multi-line token (raw strings, templates) byte for byte.
    private static string Reindent(string formatted, Unit unit, string indent, SyntaxTree formattedTree)
    {
        var text = formatted.Substring(unit.Span.Start, unit.Span.Length);
        var formattedIndent = LineIndent(formatted, unit.Span.Start);
        if (formattedIndent == indent || !text.Contains('\n', StringComparison.Ordinal))
        {
            return text;
        }

        var protectedRanges = Units.MultiLineTokens(formattedTree, unit.Span);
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
            var absolute = unit.Span.Start + lineStart;
            if (!protectedRanges.Exists(r => absolute > r.Start && absolute < r.End)
                && string.CompareOrdinal(text, lineStart, formattedIndent, 0, formattedIndent.Length) == 0)
            {
                sb.Append(indent);
                lineStart += formattedIndent.Length;
            }
        }

        return sb.ToString();
    }

    private readonly record struct Unit(TextSpan Span, string Shape);

    // The rules (top level) and body expressions (all depths) of a tree, in source order, with spans excluding trivia.
    private sealed class Units
    {
        public List<Unit> Rules { get; } = [];

        public List<Unit> Literals { get; } = [];

        public static Units Of(SyntaxTree tree)
        {
            var units = new Units();
            var pos = 0;
            foreach (var child in tree.GreenRoot.Children)
            {
                if (child.Kind == SyntaxKind.Rule)
                {
                    units.Rules.Add(Make(child, pos));
                }

                units.Walk(child, pos);
                pos += child.FullWidth;
            }

            return units;
        }

        public static List<TextSpan> MultiLineTokens(SyntaxTree tree, TextSpan within)
        {
            var ranges = new List<TextSpan>();
            var pos = 0;
            foreach (var token in tree.GreenRoot.DescendantTokens())
            {
                var start = pos + token.LeadingWidth;
                if (token.Text.Contains('\n', StringComparison.Ordinal) && within.OverlapsWith(new TextSpan(start, token.Text.Length)))
                {
                    ranges.Add(new TextSpan(start, token.Text.Length));
                }

                pos += token.FullWidth;
            }

            return ranges;
        }

        // The node kinds along the first-child chain identify an expression's shape well enough to reject a mismatch.
        private static Unit Make(GreenNode node, int pos)
        {
            var shape = new StringBuilder();
            for (var n = node; n is not null && !n.IsToken; n = n.Children.Count > 0 ? n.Children[0] : null)
            {
                shape.Append((int)n.Kind).Append('/');
            }

            return new Unit(new TextSpan(pos + node.LeadingTriviaWidth, node.Width), shape.ToString());
        }

        private void Walk(GreenNode node, int pos)
        {
            if (node.IsToken)
            {
                return;
            }

            if (node.Kind == SyntaxKind.Literal)
            {
                this.Literals.Add(Make(node, pos));
            }

            foreach (var child in node.Children)
            {
                this.Walk(child, pos);
                pos += child.FullWidth;
            }
        }
    }
}
