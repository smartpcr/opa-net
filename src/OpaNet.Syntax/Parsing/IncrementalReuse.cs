// -----------------------------------------------------------------------
// <copyright file="IncrementalReuse.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

/// <summary>
/// The top-level statements of a previous tree that a reparse may take over unchanged. <see cref="SourceText"/> does
/// not record its edits, so the changed region is the text between the common prefix and the common suffix of the
/// old and new text. A statement is reused only when it is error-free, lies wholly outside that region, and its tokens
/// plus the two tokens after it (everything the parser looks at to end a statement) lex the same as before, so the
/// result equals a full parse.
/// </summary>
internal sealed class IncrementalReuse
{
    private const int Lookahead = 2;

    private readonly IReadOnlyList<LexerToken> oldTokens;
    private readonly IReadOnlyList<LexerToken> newTokens;
    private readonly Dictionary<int, (GreenNode Node, int OldIndex, int TokenCount)> candidates = [];

    private IncrementalReuse(IReadOnlyList<LexerToken> oldTokens, IReadOnlyList<LexerToken> newTokens)
    {
        this.oldTokens = oldTokens;
        this.newTokens = newTokens;
    }

    /// <summary>Returns the reusable statements of <paramref name="old"/>, or null when nothing can be reused.</summary>
    public static IncrementalReuse? Create(SyntaxTree old, SourceText text, LexerResult lexed)
    {
        if (old.Tokens is not { } oldTokens || old.Keywords is not { } oldKeywords || !SameKeywords(oldKeywords, lexed.Keywords))
        {
            return null;
        }

        var oldText = old.Source.ToString();
        var newText = text.ToString();
        var limit = Math.Min(oldText.Length, newText.Length);
        var prefix = 0;
        while (prefix < limit && oldText[prefix] == newText[prefix])
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < limit - prefix && oldText[^(suffix + 1)] == newText[^(suffix + 1)])
        {
            suffix++;
        }

        var tokenAt = new Dictionary<int, int>();
        for (var i = 0; i < oldTokens.Count; i++)
        {
            tokenAt.TryAdd(oldTokens[i].FullSpan.Start, i);
        }

        var reuse = new IncrementalReuse(oldTokens, lexed.Tokens);
        var statements = old.GreenRoot.Children;
        var position = 0;
        for (var k = 0; k < statements.Count - 1; k++)
        {
            var node = statements[k];
            var start = position;
            position += node.FullWidth;
            var next = statements[k + 1];
            if (node.ContainsErrors || node.Kind == SyntaxKind.ErrorNode || next.Kind == SyntaxKind.ErrorNode
                || !tokenAt.TryGetValue(start, out var oldIndex))
            {
                continue;
            }

            int newStart;
            if (position <= prefix)
            {
                newStart = start;
            }
            else if (start >= oldText.Length - suffix)
            {
                newStart = start + newText.Length - oldText.Length;
            }
            else
            {
                continue;
            }

            reuse.candidates[newStart] = (node, oldIndex, node.DescendantTokens().Count());
        }

        return reuse.candidates.Count == 0 ? null : reuse;
    }

    /// <summary>Returns the old statement that starts at new token <paramref name="index"/> and parses the same.</summary>
    public (GreenNode Node, int TokenCount)? TryReuse(int index)
    {
        if (!this.candidates.TryGetValue(this.newTokens[index].FullSpan.Start, out var candidate))
        {
            return null;
        }

        for (var j = 0; j < candidate.TokenCount + Lookahead; j++)
        {
            var oldIndex = candidate.OldIndex + j;
            var newIndex = index + j;
            if (oldIndex >= this.oldTokens.Count || newIndex >= this.newTokens.Count)
            {
                if (oldIndex >= this.oldTokens.Count && newIndex >= this.newTokens.Count && j >= candidate.TokenCount)
                {
                    break;
                }

                return null;
            }

            var before = this.oldTokens[oldIndex];
            var after = this.newTokens[newIndex];
            var same = j < candidate.TokenCount
                ? before.Kind == after.Kind && before.ToFullString() == after.ToFullString() && before.Diagnostics.Count == 0
                    && after.Diagnostics.Count == 0
                : before.Kind == after.Kind && before.HasLeadingNewline == after.HasLeadingNewline
                    && (before.LeadingTrivia.Count == 0) == (after.LeadingTrivia.Count == 0)
                    && (before.TrailingTrivia.Count == 0) == (after.TrailingTrivia.Count == 0);
            if (!same)
            {
                return null;
            }
        }

        return (candidate.Node, candidate.TokenCount);
    }

    private static bool SameKeywords(KeywordSet a, KeywordSet b) =>
        a.Baseline == b.Baseline && a.LogicalAnd == b.LogicalAnd && a.LogicalOr == b.LogicalOr && a.NotBodies == b.NotBodies
        && a.HasRegoV2Import == b.HasRegoV2Import;
}
