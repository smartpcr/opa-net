// -----------------------------------------------------------------------
// <copyright file="BlockEditPlanner.Placement.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.LanguageServer.Blocks;

using OpaNet.Rego.Syntax;

/// <content>Where a condition is written into a group, and how one is taken out of it.</content>
public sealed partial class BlockEditPlanner
{
    /// <content>Placement and removal.</content>
    private sealed partial class Request
    {
        // Writes print(context, indent) as child `at` of `group`, whose other children are `children`.
        private List<TextChange> PlaceIn(
            GroupBlock group, Entry entry, IReadOnlyList<ConditionBlock> children, int at, bool binds, Func<Context, string, string> print)
        {
            var layout = this.LayoutOf(group, entry);
            if (layout.Statements is { } body)
            {
                return [this.PlaceInStatements(body, children.Count > 0 ? children : group.Children, at, binds, print)];
            }

            var items = children.Select(c => (Block: c, Node: this.Outer(c))).ToList();
            if (items.Count == 0)
            {
                throw Invalid($"'{group.Id}' has no position to write into.");
            }

            if (layout.Negated)
            {
                // `not x` / `not (a and b)`: the negated operand becomes `(a and b and new)`.
                var operand = layout.Node.ChildNodes().First();
                var texts = items.Select(i => this.Adapt(i.Block, this.Slice(i.Node.Span), Context.And)).ToList();
                texts.Insert(at, print(Context.And, this.IndentAt(operand.Span.Start)));
                return [this.Rewrite(operand.Span, $"({string.Join(" and ", texts)})")];
            }

            if (entry.IsRuleBody && (binds || children.Any(Binds)))
            {
                // A binder needs statements: `name if a and b` becomes `name if {` one statement per line `}`.
                var indent = this.IndentAt(this.RuleNode(entry.Rule).Span.Start);
                var inner = indent + this.IndentUnit();
                var texts = items.Select(i => this.Slice(i.Node.Span)).ToList();
                texts.Insert(at, print(Context.Statement, inner));
                return [this.Rewrite(layout.Node.Span, $"{{\n{string.Join("\n", texts.Select(t => inner + t))}\n{indent}}}")];
            }

            var operandContext = group.Kind == GroupKind.Any ? Context.Or : Context.And;
            if (group.Kind != GroupKind.Any && items is [{ Block: GroupBlock { Kind: GroupKind.Any, ExplicitBody: false } } single] &&
                single.Node.Kind != SyntaxKind.ParenthesizedExpression)
            {
                // `name if a or b` plus `new` must read `(a or b) and new`: `and` binds tighter than `or` (C-4).
                var texts = new List<string> { this.Adapt(single.Block, this.Slice(single.Node.Span), Context.And) };
                texts.Insert(at, print(Context.And, this.IndentAt(single.Node.Span.Start)));
                return [this.Rewrite(single.Node.Span, string.Join(" and ", texts))];
            }

            var printed = print(operandContext, this.IndentAt(items[Math.Min(at, items.Count - 1)].Node.Span.Start));
            return at < items.Count
                ? [new TextChange(new TextSpan(items[at].Node.Span.Start, 0), $"{printed} {layout.Keyword} ")]
                : [new TextChange(new TextSpan(items[^1].Node.Span.End, 0), $" {layout.Keyword} {printed}")];
        }

        // A braced body: one statement per literal, on its own line or after `; ` when the body is on one line.
        private TextChange PlaceInStatements(SyntaxNode body, IReadOnlyList<ConditionBlock> anchors, int at, bool binds, Func<Context, string, string> print)
        {
            var open = body.ChildTokens().First().Span.Start;
            if (at < anchors.Count)
            {
                var node = this.Outer(anchors[at]);
                var literal = StatementOf(node, body);
                if (literal.Span.Start != node.Span.Start && !binds)
                {
                    return new TextChange(new TextSpan(node.Span.Start, 0), $"{print(Context.And, this.IndentAt(node.Span.Start))} and ");
                }

                if (literal.Span.Start != node.Span.Start)
                {
                    // A binder cannot sit inside the `and` chain `a and b` or `(a and b)`; a body is a conjunction, so
                    // the literal is rewritten as one statement per chain member (`a; x := 1; b`), keeping the requested
                    // child order and every comment between the members.
                    var chainIndent = this.IndentAt(literal.Span.Start);
                    var lineBased = !this.SameLine(open, literal.Span.Start);
                    List<(TextSpan? Span, string Text)> members = [];
                    for (var i = 0; i < anchors.Count; i++)
                    {
                        var member = this.Outer(anchors[i]);
                        if (i == at)
                        {
                            members.Add((null, print(Context.Statement, chainIndent) + this.Carry(lineBased)));
                        }

                        if (StatementOf(member, body).Span == literal.Span)
                        {
                            members.Add((member.Span, this.Slice(member.Span)));
                        }
                    }

                    return this.Rewrite(literal.Span, this.JoinKeepingComments(literal.Span, members, lineBased ? "\n" + chainIndent : "; "));
                }

                var indent = this.IndentAt(literal.Span.Start);
                var sameLine = this.SameLine(open, literal.Span.Start);
                var separator = sameLine ? "; " : "\n" + indent;
                return new TextChange(new TextSpan(literal.Span.Start, 0), print(Context.Statement, indent) + this.Carry(!sameLine) + separator);
            }

            var last = StatementOf(this.Outer(anchors[^1]), body);
            var lastIndent = this.IndentAt(last.Span.Start);
            if (!this.SameLine(open, last.Span.Start))
            {
                // After the last statement's own trailing comment, so that comment stays with it.
                var lineEnd = this.text.GetLineSpan(this.text.GetLineIndex(last.Span.End)).End;
                var rest = this.text.ToString(TextSpan.FromBounds(last.Span.End, lineEnd)).TrimStart();
                if (rest.Length == 0 || rest[0] == '#')
                {
                    return new TextChange(new TextSpan(lineEnd, 0), "\n" + lastIndent + print(Context.Statement, lastIndent) + this.Carry(true));
                }
            }

            var lastSeparator = this.SameLine(open, last.Span.Start) ? "; " : "\n" + lastIndent;
            return new TextChange(new TextSpan(last.Span.End, 0), lastSeparator + print(Context.Statement, lastIndent));
        }

        // A moved statement's trailing comment travels with it when it lands on its own line; otherwise the removal
        // leaves the comment where it was (see Move).
        private string Carry(bool lineBased)
        {
            if (!lineBased || this.carried is not { } comment)
            {
                return string.Empty;
            }

            this.pending = this.carriedRemoval;
            this.carried = null;
            return " " + comment;
        }

        // The comment that ends the line `node` ends on, when only whitespace separates them.
        private (string Text, TextSpan Span)? TrailingComment(SyntaxNode node)
        {
            var lineEnd = this.text.GetLineSpan(this.text.GetLineIndex(node.Span.End)).End;
            var rest = this.text.ToString(TextSpan.FromBounds(node.Span.End, lineEnd));
            var start = rest.Length - rest.TrimStart().Length;
            return rest.TrimStart().StartsWith('#')
                ? (rest.Trim(), TextSpan.FromBounds(node.Span.End + start, lineEnd))
                : null;
        }

        // Takes `block` out of `group`, with exactly one separator; the last child leaves a placeholder (no empty bodies).
        private TextChange Removal(ConditionBlock block, GroupBlock group, Entry groupEntry)
        {
            var node = this.Outer(block);
            if (group.Children.Count == 1)
            {
                return new TextChange(node.Span, this.Placeholder());
            }

            if (this.LayoutOf(group, groupEntry).Statements is { } body && StatementOf(node, body).Span == node.Span)
            {
                // A statement alone on its line(s) takes those lines (and a trailing comment on its last line) and
                // nothing else: comment lines between statements belong to their neighbours.
                var first = this.text.GetLineIndex(node.Span.Start);
                var last = this.text.GetLineIndex(node.Span.End);
                var lineStart = this.text.LineStarts[first];
                var rest = this.text.ToString(TextSpan.FromBounds(node.Span.End, this.text.GetLineSpan(last).End)).TrimStart();
                if (string.IsNullOrWhiteSpace(this.text.ToString(TextSpan.FromBounds(lineStart, node.Span.Start))) &&
                    (rest.Length == 0 || rest[0] == '#') && last + 1 < this.text.LineCount)
                {
                    return new TextChange(TextSpan.FromBounds(lineStart, this.text.LineStarts[last + 1]), string.Empty);
                }

                var literals = Statements(body);
                var i = literals.FindIndex(l => l.Span == node.Span);
                if (i + 1 < literals.Count && this.IsPure(node.Span.End, literals[i + 1].Span.Start))
                {
                    return new TextChange(TextSpan.FromBounds(node.Span.Start, literals[i + 1].Span.Start), string.Empty);
                }

                if (i > 0 && this.IsPure(literals[i - 1].Span.End, node.Span.Start))
                {
                    return new TextChange(TextSpan.FromBounds(literals[i - 1].Span.End, node.Span.End), string.Empty);
                }

                throw Invalid($"'{block.Id}' cannot be removed without removing the comments around it; edit the text instead.");
            }

            var k = group.Children.ToList().FindIndex(c => c.Id == block.Id);
            if (k + 1 < group.Children.Count && this.Outer(group.Children[k + 1]) is var next && this.IsPure(node.Span.End, next.Span.Start))
            {
                return new TextChange(TextSpan.FromBounds(node.Span.Start, next.Span.Start), string.Empty);
            }

            if (k > 0 && this.Outer(group.Children[k - 1]) is var previous && this.IsPure(previous.Span.End, node.Span.Start))
            {
                return new TextChange(TextSpan.FromBounds(previous.Span.End, node.Span.End), string.Empty);
            }

            throw Invalid($"'{block.Id}' cannot be removed without removing the comments around it; edit the text instead.");
        }

        // A whole rule with the blank lines after it; the module's last rule takes the blank lines before it instead.
        private TextChange RuleRemoval(SyntaxNode rule)
        {
            var source = this.text.Text;
            var next = rule.Span.End;
            while (next < source.Length && char.IsWhiteSpace(source[next]))
            {
                next++;
            }

            if (next < source.Length)
            {
                return new TextChange(TextSpan.FromBounds(rule.Span.Start, this.text.GetLineSpan(this.text.GetLineIndex(next)).Start), string.Empty);
            }

            var previous = rule.Span.Start;
            while (previous > 0 && char.IsWhiteSpace(source[previous - 1]))
            {
                previous--;
            }

            return new TextChange(TextSpan.FromBounds(previous, rule.Span.End), string.Empty);
        }

        // The source of `span`, with the pending removal applied when it lies inside.
        private string Slice(TextSpan span)
        {
            var slice = this.text.ToString(span);
            if (this.pending is { } p && span.Contains(p.Span))
            {
                var at = p.Span.Start - span.Start;
                slice = slice[..at] + p.NewText + slice[(at + p.Span.Length)..];
            }

            return slice;
        }

        // Replaces `span`; a pending removal inside it is absorbed (its text was rebuilt without the removed block).
        private TextChange Rewrite(TextSpan span, string newText)
        {
            if (this.pending is { } p && p.Span.Start < span.End && span.Start < p.Span.End)
            {
                this.pendingAbsorbed = span.Contains(p.Span) ? true : throw Invalid("The move overlaps its destination; move it in two steps.");
            }

            return new TextChange(span, newText);
        }
    }
}
