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
        // A bare `{ ... }` operand reads as a set literal when it stands alone as a statement; `not { ... }` does not.
        private static bool BareBraces(ConditionBlock? block) => block is GroupBlock { ExplicitBody: true, Kind: not GroupKind.None };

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
                var members = items.Select(i => ((TextSpan?)i.Node.Span, this.Adapt(i.Block, this.Slice(i.Node.Span), Context.And))).ToList();
                members.Insert(at, (null, print(Context.And, this.IndentAt(operand.Span.Start))));
                return [this.Rewrite(operand.Span, $"({this.JoinKeepingComments(operand.Span, members, " and ")})")];
            }

            if (entry.IsRuleBody && (binds || children.Any(Binds)))
            {
                // A binder needs statements: `name if a and b` becomes a braced body. Bindings stand alone; the other
                // conditions stay `and` chains around them, so `{ ... } and b` keeps its braced operand (C-54).
                var indent = this.IndentAt(this.RuleNode(entry.Rule).Span.Start);
                var inner = indent + this.IndentUnit();
                var seq = items.Select(i => (Span: (TextSpan?)i.Node.Span, Block: (ConditionBlock?)i.Block, Binder: Binds(i.Block))).ToList();
                seq.Insert(at, (null, null, binds));
                bool Joined(int k) => k > 0 && k < seq.Count && !seq[k - 1].Binder && !seq[k].Binder;
                var chained = Enumerable.Range(0, seq.Count).Select(k => Joined(k) || Joined(k + 1)).ToList();
                if (Enumerable.Range(0, seq.Count).Any(k => !chained[k] && BareBraces(seq[k].Block)))
                {
                    // `{ ... }` reads as a set literal when it is a statement of its own.
                    throw Invalid($"A binding at index {at} would leave a braced body without an 'and' to belong to in '{this.Slice(layout.Node.Span)}'.");
                }

                var members = Enumerable.Range(0, seq.Count).Select(k => seq[k].Block is { } block
                    ? (seq[k].Span, chained[k] ? this.Adapt(block, this.Slice(seq[k].Span!.Value), Context.And) : this.Slice(seq[k].Span!.Value))
                    : (null, print(chained[k] ? Context.And : Context.Statement, inner))).ToList();
                var lines = this.JoinKeepingComments(layout.Node.Span, members, k => Joined(k) ? " and " : "\n" + inner, inner).TrimEnd(' ', '\t');
                return [this.Rewrite(layout.Node.Span, $"{{\n{inner}{lines}{(lines.EndsWith('\n') ? string.Empty : "\n")}{indent}}}")];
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
                    // the chain splits into statements around it (`a and b; x := 1; c`): each side stays one chain,
                    // keeping the requested child order and every comment between the members.
                    var chainIndent = this.IndentAt(literal.Span.Start);
                    var lineBased = !this.SameLine(open, literal.Span.Start);
                    var members = Enumerable.Range(0, anchors.Count)
                        .Select(i => (Index: i, Block: anchors[i], Node: this.Outer(anchors[i])))
                        .Where(m => StatementOf(m.Node, body).Span == literal.Span)
                        .ToList();
                    var before = members.Where(m => m.Index < at).ToList();
                    var after = members.Where(m => m.Index >= at).ToList();
                    if (new[] { before, after }.Any(side => side is [var only] && BareBraces(only.Block)))
                    {
                        // `{ ... }` reads as a set literal when it is a statement of its own.
                        throw Invalid($"A binding at index {at} would leave a braced body without an 'and' to belong to in '{this.Slice(literal.Span)}'.");
                    }

                    string Side(List<(int Index, ConditionBlock Block, SyntaxNode Node)> side, int end) => this.JoinKeepingComments(
                        TextSpan.FromBounds(side[0].Node.Span.Start, end), [.. side.Select(m => ((TextSpan?)m.Node.Span, this.Slice(m.Node.Span)))], " and ");

                    var split = lineBased ? "\n" + chainIndent : "; ";
                    var head = before.Count == 0 ? string.Empty : Side(before, after.Count > 0 ? after[0].Node.Span.Start : literal.Span.End).TrimEnd(' ', '\t');
                    var binder = print(Context.Statement, chainIndent) + this.Carry(lineBased);
                    var tail = after.Count > 0 ? split + Side(after, literal.Span.End) : string.Empty;
                    var joint = head.Length == 0 ? string.Empty : head.EndsWith('\n') ? chainIndent : split;
                    return this.Rewrite(literal.Span, head + joint + binder + tail);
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

        // A whole rule, its leading comment lines and the blank lines after it; the module's last rule takes the blank lines before it instead.
        // The comment lines go with the rule (as in InsertRule) so a `# METADATA` block never attaches to the next rule.
        private TextChange RuleRemoval(SyntaxNode rule)
        {
            var source = this.text.Text;
            var start = rule.Span.Start;
            var line = this.text.GetLineIndex(start);
            var lineStart = this.text.GetLineSpan(line).Start;
            if (string.IsNullOrWhiteSpace(this.text.ToString(TextSpan.FromBounds(lineStart, start))))
            {
                while (line > 0 && this.text.ToString(this.text.GetLineSpan(line - 1)).TrimStart().StartsWith('#'))
                {
                    line--;
                }

                if (this.text.GetLineSpan(line).Start < lineStart)
                {
                    start = this.text.GetLineSpan(line).Start;
                }
            }

            var next = rule.Span.End;
            while (next < source.Length && char.IsWhiteSpace(source[next]))
            {
                next++;
            }

            if (next < source.Length)
            {
                return new TextChange(TextSpan.FromBounds(start, this.text.GetLineSpan(this.text.GetLineIndex(next)).Start), string.Empty);
            }

            var previous = start;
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
