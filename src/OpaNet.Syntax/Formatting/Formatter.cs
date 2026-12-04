// -----------------------------------------------------------------------
// <copyright file="Formatter.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

using System;
using System.Collections.Generic;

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
    /// Formats the top-level rules lying wholly inside <paramref name="span"/>, leaving every byte outside it untouched.
    /// </summary>
    /// <param name="tree">The parsed module.</param>
    /// <param name="span">The range to format.</param>
    /// <returns>At most one change, replacing the covered rules with their formatted text; empty when nothing changes.</returns>
    public static IReadOnlyList<TextChange> FormatRange(SyntaxTree tree, TextSpan span)
    {
        ArgumentNullException.ThrowIfNull(tree);
        var formatted = Format(tree);
        if (formatted == tree.Source.Text)
        {
            return [];
        }

        var formattedTree = Parser.ParseText(formatted, tree.Options);
        var before = RuleSpans(tree);
        var after = RuleSpans(formattedTree);
        if (formattedTree.ContainsErrors || before.Count != after.Count)
        {
            return [];
        }

        int first = -1, last = -1;
        for (var i = 0; i < before.Count; i++)
        {
            if (before[i].Start >= span.Start && before[i].End <= span.End)
            {
                first = first < 0 ? i : first;
                last = i;
            }
        }

        if (first < 0)
        {
            return [];
        }

        var oldSpan = TextSpan.FromBounds(before[first].Start, before[last].End);
        var newText = formatted[after[first].Start..after[last].End];
        return newText == tree.Source.Text.Substring(oldSpan.Start, oldSpan.Length) ? [] : [new TextChange(oldSpan, newText)];
    }

    private static List<TextSpan> RuleSpans(SyntaxTree tree)
    {
        var spans = new List<TextSpan>();
        var pos = 0;
        foreach (var child in tree.GreenRoot.Children)
        {
            if (child.Kind == SyntaxKind.Rule)
            {
                var start = pos + child.LeadingTriviaWidth;
                spans.Add(new TextSpan(start, child.Width));
            }

            pos += child.FullWidth;
        }

        return spans;
    }
}
