// -----------------------------------------------------------------------
// <copyright file="BlockEditPlanner.Printer.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.LanguageServer.Blocks;

using System.Text.RegularExpressions;
using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.Rego.Syntax;

/// <content>Printing of synthesised conditions and rules (tech-spec 7.2.2, 7.2.3) and the syntax layout of groups.</content>
public sealed partial class BlockEditPlanner
{
    // Where printed text lands: a body statement, an `and` / `or` operand, or the operand of `not`.
    private enum Context
    {
        Statement,
        And,
        Or,
        Not,
    }

    // ASCII digits only: `\d` also matches other Unicode digits, which the invariant number parser rejects.
    [GeneratedRegex(@"__slot_([0-9]+)__", RegexOptions.CultureInvariant)]
    private static partial Regex SlotPattern();

    [GeneratedRegex(@"^[\s;]*(?:\b(?:and|or)\b)?[\s;]*$", RegexOptions.CultureInvariant)]
    private static partial Regex PureSeparator();

    // How a group's children are laid out: statements of a braced body, a chain joined by `and` / `or`, or the single
    // operand of `not (...)`.
    private sealed record Layout(SyntaxNode Node, SyntaxNode? Statements, string Keyword, bool Negated);

    /// <content>Printing and syntax lookup for one request.</content>
    private sealed partial class Request
    {
        // A fresh `__slot_<n>__` above every slot already in the document, comments and strings included (C-53).
        // Arbitrary precision: the document may name a slot past any fixed-width integer.
        private string Slot()
        {
            this.nextSlot ??= SlotPattern().Matches(this.text.Text)
                .Select(m => System.Numerics.BigInteger.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))
                .DefaultIfEmpty(System.Numerics.BigInteger.Zero).Max() + 1;
            return $"__slot_{this.nextSlot++}__";
        }

        private string Placeholder() => $"{this.Slot()} == {this.Slot()}";

        private string Print(OperandInput operand) => operand.Kind == OperandKind.Empty ? this.Slot() : operand.Text!;

        private string Print(NewCondition condition, Context context, string indent)
        {
            switch (condition)
            {
                case NewCompare compare:
                    return $"{this.Print(compare.Left)} {compare.Op} {this.Print(compare.Right)}";
                case NewCall call:
                    return $"{call.Name}({string.Join(", ", call.Args.Select(this.Print))})";
                case NewAssign assign:
                    return $"{assign.Name} := {this.Print(assign.Value)}";
                case NewIterate { Form: IterateForm.Some } some:
                    return $"some {string.Join(", ", some.Vars)} in {this.Print(some.Domain)}";
                case NewIterate every:
                    var head = $"every {string.Join(", ", every.Vars)} in {this.Print(every.Domain)}";
                    return $"{head} {this.Block(every.Body, indent)}";
                case NewGroup { Kind: GroupKind.None } none:
                    return $"not {this.Block(none.Children, indent)}";
                case NewGroup group:
                    var children = group.Children.ToList();
                    while (children.Count < 2)
                    {
                        children.Add(new NewCompare("==", new OperandInput(OperandKind.Empty, null), new OperandInput(OperandKind.Empty, null)));
                    }

                    var operand = group.Kind == GroupKind.All ? Context.And : Context.Or;
                    var parts = children.Select(c => group.ExplicitBody ? $"{{ {this.Print(c, Context.Statement, indent)} }}" : this.Print(c, operand, indent));
                    var joined = string.Join(group.Kind == GroupKind.All ? " and " : " or ", parts);
                    return NeedsParens(group.Kind, context) ? $"({joined})" : joined;
                default:
                    throw Invalid("Unknown condition.");
            }
        }

        // `{`, one condition per line one level deeper, `}`; an empty body gets one placeholder (tech-spec 7.2.2).
        private string Block(IReadOnlyList<NewCondition> body, string indent)
        {
            var inner = indent + this.IndentUnit();
            var lines = body.Count == 0 ? [this.Placeholder()] : body.Select(c => this.Print(c, Context.Statement, inner)).ToList();
            return $"{{\n{string.Join("\n", lines.Select(l => inner + l))}\n{indent}}}";
        }

        private static bool NeedsParens(GroupKind kind, Context context) =>
            context == Context.Not || (kind == GroupKind.Any && context == Context.And);

        // tech-spec 7.2.3: every rule in v2 syntax with a placeholder body.
        private string Print(NewRule rule) => rule.Kind switch
        {
            RuleKind.Boolean => $"{rule.Name} if {this.Placeholder()}",
            RuleKind.Value => $"{rule.Name} := {this.Slot()} if {this.Placeholder()}",
            RuleKind.Set => $"{rule.Name} contains {this.Slot()} if {this.Placeholder()}",
            RuleKind.Object => $"{rule.Name}[{this.Slot()}] := {this.Slot()} if {this.Placeholder()}",
            RuleKind.Function => $"{rule.Name}({string.Join(", ", rule.Args)}) := {this.Slot()} if {this.Placeholder()}",
            _ => $"default {rule.Name} := false",
        };

        // An existing condition's source text, made safe for its new context.
        private string Adapt(ConditionBlock block, string source, Context context) =>
            block is GroupBlock { ExplicitBody: false, Kind: GroupKind.All or GroupKind.Any } group && group.Children.Count > 1 &&
            !source.StartsWith('(') && NeedsParens(group.Kind, context)
                ? $"({source})"
                : source;

        // An existing group's children re-joined as `kind` (setGroupKind, wrapInGroup; e2e P6-26). `whole` is the text
        // being replaced: every comment in it outside the children is kept.
        private string PrintGroup(
            GroupKind kind, bool explicitBody, TextSpan whole, IReadOnlyList<(ConditionBlock Block, TextSpan Span, string Text)> items, Context context, bool parenthesised)
        {
            List<(TextSpan? Span, string Text)> Each(Func<(ConditionBlock Block, TextSpan Span, string Text), string> text) =>
                [.. items.Select(i => ((TextSpan?)i.Span, text(i)))];

            if (kind == GroupKind.None)
            {
                if (explicitBody)
                {
                    var binds = items.Any(i => Binds(i.Block));
                    var body = this.JoinKeepingComments(whole, Each(i => binds ? i.Text : this.Adapt(i.Block, i.Text, Context.And)), binds ? "; " : " and ");
                    return $"not {{ {body} }}";
                }

                return items.Count == 1 ? $"not {this.JoinKeepingComments(whole, Each(i => this.Adapt(i.Block, i.Text, Context.Not)), string.Empty)}"
                    : $"not ({this.JoinKeepingComments(whole, Each(i => this.Adapt(i.Block, i.Text, Context.And)), " and ")})";
            }

            var keyword = kind == GroupKind.All ? " and " : " or ";
            var operand = kind == GroupKind.All ? Context.And : Context.Or;
            var joined = this.JoinKeepingComments(whole, Each(i => explicitBody ? $"{{ {i.Text} }}" : this.Adapt(i.Block, i.Text, operand)), keyword);
            return items.Count > 1 && !parenthesised && NeedsParens(kind, context) ? $"({joined})" : joined;
        }

        // `items` joined by `separator`, keeping every comment of `whole` that lies outside the items (lossless trivia).
        // A comment between two existing items stays right after the earlier one, ending the separator's line, even when
        // new items (those without a span) are written into that gap; one before the first or after the last keeps its side.
        private string JoinKeepingComments(TextSpan whole, IReadOnlyList<(TextSpan? Span, string Text)> items, string separator, string? lineIndent = null) =>
            this.JoinKeepingComments(whole, items, _ => separator, lineIndent);

        // As above, with `separator(k)` written before item k.
        private string JoinKeepingComments(TextSpan whole, IReadOnlyList<(TextSpan? Span, string Text)> items, Func<int, string> separatorBefore, string? lineIndent = null)
        {
            var builder = new System.Text.StringBuilder();
            int? previousEnd = null;
            var afterExisting = false;
            for (var k = 0; k < items.Count; k++)
            {
                var next = items.Skip(k).Select(i => i.Span).FirstOrDefault(s => s is not null);
                List<string> comments = k == 0 && next is { } first ? this.CommentsIn(whole.Start, first.Start)
                    : afterExisting && next is { } following ? this.CommentsIn(previousEnd!.Value, following.Start)
                    : [];
                if (k > 0)
                {
                    var separator = separatorBefore(k);
                    builder.Append(comments.Count == 0 ? separator : separator.TrimEnd());
                }

                if (comments.Count > 0)
                {
                    var indent = lineIndent ?? this.IndentAt(next!.Value.Start);
                    builder.Append(k > 0 ? " " : string.Empty).AppendJoin("\n" + indent, comments).Append('\n').Append(indent);
                }

                builder.Append(items[k].Text);
                afterExisting = items[k].Span is not null;
                previousEnd = items[k].Span?.End ?? previousEnd;
            }

            var trailing = this.CommentsIn(previousEnd ?? whole.Start, whole.End);
            if (trailing.Count > 0)
            {
                var indent = lineIndent ?? this.IndentAt(whole.End);
                builder.Append(' ').AppendJoin("\n" + indent, trailing).Append('\n').Append(indent);
            }

            return builder.ToString();
        }

        private List<string> CommentsIn(int start, int end) =>
            [.. this.tree.Root.DescendantTokens()
                .SelectMany(t => t.LeadingTrivia.Concat(t.TrailingTrivia))
                .Where(t => t.Kind == SyntaxKind.CommentTrivia && t.Span.Start >= start && t.Span.End <= end)
                .DistinctBy(t => t.Span.Start)
                .OrderBy(t => t.Span.Start)
                .Select(t => t.Text.TrimEnd())];

        private static bool Binds(ConditionBlock block) => block is AssignBlock or IterateBlock;

        private TextSpan SpanOf(Range range) => TextSpan.FromBounds(
            this.text.GetOffset(new LinePosition(range.Start.Line, range.Start.Character)),
            this.text.GetOffset(new LinePosition(range.End.Line, range.End.Character)));

        // The deepest node whose span is exactly `span`.
        private SyntaxNode Innermost(TextSpan span)
        {
            SyntaxNode? found = null;
            var node = this.tree.Root;
            while (node is not null)
            {
                if (node.Span == span)
                {
                    found = node;
                }

                node = node.ChildNodes().FirstOrDefault(c => c.Span.Contains(span) && (!c.Span.IsEmpty || span.IsEmpty));
            }

            return found ?? throw Invalid("The block no longer matches the text.");
        }

        // A condition's node including the parentheses that wrap exactly it.
        private SyntaxNode Outer(ConditionBlock block)
        {
            var node = this.Innermost(this.SpanOf(block.Range));
            while (node.Parent is { Kind: SyntaxKind.ParenthesizedExpression } parens)
            {
                node = parens;
            }

            return node;
        }

        private SyntaxNode RuleNode(RuleBlock rule) =>
            this.Innermost(this.SpanOf(rule.Range)).Ancestors().Prepend(this.Innermost(this.SpanOf(rule.Range))).First(n => n.Kind == SyntaxKind.Rule);

        private Layout LayoutOf(GroupBlock group, Entry entry)
        {
            var node = entry.IsRuleBody
                ? this.RuleNode(entry.Rule).ChildNodes().First(n => n.Kind == SyntaxKind.RuleBody).ChildNodes().First()
                : this.Innermost(this.SpanOf(group.Range));
            var statements = node.Kind == SyntaxKind.BracedBody ? node
                : node.Kind == SyntaxKind.NotExpression && node.ChildNodes().FirstOrDefault() is { Kind: SyntaxKind.BracedBody } body ? body
                : null;
            return new Layout(node, statements, group.Kind == GroupKind.Any ? "or" : "and", statements is null && group.Kind == GroupKind.None);
        }

        // The context a child of `group` (whose outer node is `child`) is printed in.
        private Context ContextOf(GroupBlock group, Entry entry, SyntaxNode child)
        {
            var layout = this.LayoutOf(group, entry);
            if (layout.Negated)
            {
                return group.Children.Count == 1 ? Context.Not : Context.And;
            }

            if (layout.Statements is { } body)
            {
                return StatementOf(child, body).Span == child.Span ? Context.Statement : Context.And;
            }

            return entry.IsRuleBody && group.Children.Count == 1 ? Context.Statement
                : group.Kind == GroupKind.Any ? Context.Or
                : Context.And;
        }

        // The body literal (a child of the body's query) that holds `node`.
        private static SyntaxNode StatementOf(SyntaxNode node, SyntaxNode body)
        {
            var query = body.ChildNodes().First(n => n.Kind == SyntaxKind.Query);
            return node.Ancestors().Prepend(node).First(n => n.Parent is { } p && p.Span == query.Span && p.Kind == SyntaxKind.Query);
        }

        private static List<SyntaxNode> Statements(SyntaxNode body) =>
            [.. body.ChildNodes().First(n => n.Kind == SyntaxKind.Query).ChildNodes()];

        private string IndentAt(int offset)
        {
            var line = this.text.GetLineSpan(this.text.GetLineIndex(offset));
            var end = line.Start;
            while (end < line.End && this.text[end] is ' ' or '\t')
            {
                end++;
            }

            return this.text.ToString(TextSpan.FromBounds(line.Start, end));
        }

        // The document's indentation unit: the leading whitespace of its first indented line, else a tab (opa fmt).
        private string IndentUnit()
        {
            for (var i = 0; i < this.text.LineCount; i++)
            {
                if (this.IndentAt(this.text.GetLineSpan(i).Start) is { Length: > 0 } indent)
                {
                    return indent;
                }
            }

            return "\t";
        }

        private bool SameLine(int a, int b) => this.text.GetLineIndex(a) == this.text.GetLineIndex(b);

        private bool IsPure(int start, int end) => start <= end && PureSeparator().IsMatch(this.text.ToString(TextSpan.FromBounds(start, end)));
    }
}
