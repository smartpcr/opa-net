// -----------------------------------------------------------------------
// <copyright file="BlockEditPlanner.Ops.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.LanguageServer.Blocks;

using System.Text.Json;
using OpaNet.Rego.Syntax;

/// <content>The eight ops of tech-spec 7.2.1, each planned as minimal changes on the lossless tree.</content>
public sealed partial class BlockEditPlanner
{
    /// <content>Op planning.</content>
    private sealed partial class Request
    {
        // A removal not yet emitted (move): a rewrite whose region holds it absorbs it instead.
        private TextChange? pending;
        private bool pendingAbsorbed;
        private string? carried;
        private string? carriedText;
        private TextChange? carriedRemoval;

        private IReadOnlyList<TextChange> Insert()
        {
            var (group, entry) = this.Group(this.edit.Parent!);
            var condition = this.ReadCondition(this.edit.Payload);
            var at = this.edit.Index ?? group.Children.Count;
            if (at > group.Children.Count)
            {
                throw Invalid($"Index {at} is past the end of '{group.Id}' ({group.Children.Count} children).");
            }

            this.CheckScope(condition, BlockScopeRules.ContainerOf(group, entry.IsRuleBody), group.Kind);
            return this.PlaceIn(group, entry, group.Children, at, condition.Binds, (context, indent) => this.Print(condition, context, indent));
        }

        private IReadOnlyList<TextChange> Move()
        {
            var (block, source, sourceEntry) = this.Condition(this.edit.Target!);
            var (destination, destinationEntry) = this.Group(this.edit.Parent!);
            for (var e = destinationEntry; e.Block is not null; e = e.Parent is null ? new Entry(e.Rule, null, null, false, false) : this.index[e.Parent.Id])
            {
                if (e.Block.Id == block.Id)
                {
                    throw Invalid($"'{block.Id}' cannot be moved into itself.");
                }
            }

            var siblings = destination.Children.Where(c => c.Id != block.Id).ToList();
            var at = this.edit.Index!.Value;
            if (at > siblings.Count)
            {
                throw Invalid($"Index {at} is past the end of '{destination.Id}' ({siblings.Count} other children).");
            }

            if (source.Id == destination.Id && source.Children.ToList().FindIndex(c => c.Id == block.Id) == at)
            {
                return [];
            }

            this.CheckScope(block, BlockScopeRules.ContainerOf(destination, destinationEntry.IsRuleBody), destination.Kind);
            var moved = this.text.ToString(this.Outer(block).Span);
            this.pending = this.Removal(block, source, sourceEntry);
            if (this.TrailingComment(this.Outer(block)) is { } comment && this.pending.Value.Span.Contains(comment.Span))
            {
                // The removal takes the statement's line with its comment. Until a placement carries the comment
                // along (Carry), the removal leaves it on a line of its own.
                this.carried = comment.Text;
                this.carriedText = comment.Text;
                this.carriedRemoval = this.pending;
                var line = this.text.GetLineIndex(comment.Span.Start);
                this.pending = this.pending.Value with
                {
                    NewText = this.IndentAt(comment.Span.Start) + comment.Text +
                        this.text.ToString(TextSpan.FromBounds(this.text.GetLineSpan(line).End, this.pending.Value.Span.End)),
                };
            }

            List<TextChange> Place() =>
                this.PlaceIn(destination, destinationEntry, siblings, at, Binds(block), (context, _) => this.Adapt(block, moved, context));

            var placed = Place();
            if (this.carriedRemoval is { } full && this.carried is null)
            {
                // The placement took the comment along, so the removal must take it too. Members reconstructed before
                // that decision were sliced with the comment-keeping removal; plan again with the comment's owner
                // fixed from the start so the comment is written exactly once.
                this.pending = full;
                this.pendingAbsorbed = false;
                this.carried = this.carriedText;
                placed = Place();
            }

            return this.pendingAbsorbed ? placed : [.. placed, this.pending.Value];
        }

        private IReadOnlyList<TextChange> Delete()
        {
            var entry = this.index[this.edit.Target!];
            if (entry.Block is null)
            {
                return [this.RuleRemoval(this.RuleNode(entry.Rule))];
            }

            var (block, group, groupEntry) = this.Condition(block: entry);
            return [this.Removal(block, group, groupEntry)];
        }

        private IReadOnlyList<TextChange> SetGroupKind()
        {
            var entry = this.index[this.edit.Target!];
            if (entry.Block is not GroupBlock group || entry.IsRuleBody || entry.IsEveryBody)
            {
                throw Invalid($"'{this.edit.Target}' is not a group whose kind can change (rule and every bodies are always 'all').");
            }

            var kind = ReadGroupKind(String(this.edit.Payload, "kind"));
            var explicitBody = Bool(this.edit.Payload, "explicitBody") ?? kind == GroupKind.None;
            if (kind == group.Kind && explicitBody == group.ExplicitBody)
            {
                return [];
            }

            this.CheckChildren(group.Children, kind, explicitBody);
            var node = this.Innermost(this.SpanOf(group.Range));
            var parent = (GroupBlock)entry.Parent!;
            var context = this.ContextOf(parent, this.index[parent.Id], this.Outer(group));
            var items = group.Children.Select(c => (c, this.Outer(c).Span, this.text.ToString(this.Outer(c).Span))).ToList();
            var parenthesised = node.Parent?.Kind == SyntaxKind.ParenthesizedExpression;
            return [new TextChange(node.Span, this.PrintGroup(kind, explicitBody, node.Span, items, context, parenthesised))];
        }

        private IReadOnlyList<TextChange> SetOperator()
        {
            if (this.index[this.edit.Target!].Block is not CompareBlock compare)
            {
                throw Invalid($"'{this.edit.Target}' is not a compare block.");
            }

            var op = String(this.edit.Payload, "op");
            if (op is null || !CompareOperators.All.Contains(op))
            {
                throw Invalid($"'{op}' is not a comparison operator.");
            }

            if (op == compare.Op)
            {
                return [];
            }

            var token = this.Innermost(this.SpanOf(compare.Range)).ChildTokens().First(t => !t.Span.IsEmpty);
            return [new TextChange(token.Span, op)];
        }

        private IReadOnlyList<TextChange> SetOperand()
        {
            var block = this.index[this.edit.Target!].Block is ConditionBlock { } b and not GroupBlock
                ? b
                : throw Invalid($"'{this.edit.Target}' is not a condition with operands; 'setOperand' targets a compare, call, assign or iterate block.");
            var slot = String(this.edit.Payload, "slot");
            var operand = Property(this.edit.Payload, "operand") is { ValueKind: JsonValueKind.Object } value
                ? this.ReadOperandValue(value)
                : throw Invalid("'setOperand' needs an 'operand'.");
            var nodes = this.Innermost(this.SpanOf(block.Range)).ChildNodes().ToList();
            var target = (block, slot) switch
            {
                (CompareBlock, "left") => nodes[0],
                (CompareBlock, "right") => nodes[1],
                (AssignBlock, "value") => nodes[1],
                (IterateBlock, "domain") => nodes[1],
                (CallBlock call, _) when slot?.StartsWith("arg:", StringComparison.Ordinal) == true &&
                    int.TryParse(slot.AsSpan(4), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var i) &&
                    i < call.Args.Count => nodes[1].ChildNodes().First(n => n.Kind == SyntaxKind.TermList).ChildNodes().ElementAt(i),
                _ => throw Invalid($"'{block.GetConditionKind()}' block '{block.Id}' has no slot '{slot}'."),
            };
            var replacement = this.Print(operand);
            return replacement == target.ToString() ? [] : [new TextChange(target.Span, replacement)];
        }

        private IReadOnlyList<TextChange> InsertRule()
        {
            var rule = this.ReadRule(this.edit.Payload);
            var rules = this.tree.Root.ChildNodes().Where(n => n.Kind == SyntaxKind.Rule).ToList();
            var at = this.edit.Index ?? rules.Count;
            if (at > rules.Count)
            {
                throw Invalid($"Index {at} is past the end of the module's {rules.Count} rules.");
            }

            var printed = this.Print(rule);
            if (at < rules.Count)
            {
                // Before the rule's leading comment lines, so a comment stays with the rule it documents.
                var line = this.text.GetLineIndex(rules[at].Span.Start);
                while (line > 0 && this.text.ToString(this.text.GetLineSpan(line - 1)).TrimStart().StartsWith('#'))
                {
                    line--;
                }

                return [new TextChange(new TextSpan(this.text.GetLineSpan(line).Start, 0), printed + "\n\n")];
            }

            var last = rules.Count > 0 ? rules[^1]
                : this.tree.Root.ChildNodes().Last(n => n.Kind is SyntaxKind.PackageDeclaration or SyntaxKind.ImportDeclaration);
            return [new TextChange(new TextSpan(last.Span.End, 0), "\n\n" + printed)];
        }

        private IReadOnlyList<TextChange> WrapInGroup()
        {
            var (block, parent, parentEntry) = this.Condition(this.edit.Target!);
            var ids = Property(this.edit.Payload, "ids")!.Value.EnumerateArray().Select(e => e.GetString()!).ToList();
            var kind = ReadGroupKind(String(this.edit.Payload, "groupKind"));
            var explicitBody = Bool(this.edit.Payload, "explicitBody") ?? false;
            var start = parent.Children.ToList().FindIndex(c => c.Id == block.Id);
            if (ids[0] != block.Id || start + ids.Count > parent.Children.Count ||
                ids.Where((id, i) => parent.Children[start + i].Id != id).Any())
            {
                throw Invalid("'ids' must be contiguous siblings that start with 'target'.");
            }

            if (ids.Count < 2 && kind != GroupKind.None)
            {
                throw Invalid($"An '{kind.ToString().ToLowerInvariant()}' group needs at least two conditions.");
            }

            var children = parent.Children.Skip(start).Take(ids.Count).ToList();
            this.CheckChildren(children, kind, explicitBody);
            var (first, last) = (this.Outer(children[0]), this.Outer(children[^1]));
            var context = this.ContextOf(parent, parentEntry, first);
            var items = children.Select(c => (c, this.Outer(c).Span, this.text.ToString(this.Outer(c).Span))).ToList();
            var whole = TextSpan.FromBounds(first.Span.Start, last.Span.End);
            return [new TextChange(whole, this.PrintGroup(kind, explicitBody, whole, items, context, false))];
        }

        private (GroupBlock Group, Entry Entry) Group(string id) =>
            this.index[id] is { Block: GroupBlock group } entry ? (group, entry) : throw Invalid($"Block '{id}' is not a group.");

        // A condition with its containing group; rule and every bodies are not conditions of a group.
        private (ConditionBlock Block, GroupBlock Group, Entry GroupEntry) Condition(string? id = null, Entry? block = null)
        {
            var entry = block ?? this.index[id!];
            if (entry is not { Block: { } condition, Parent: GroupBlock group } || entry.IsRuleBody || entry.IsEveryBody)
            {
                throw Invalid($"'{entry.Block?.Id ?? entry.Rule.Id}' is a rule or a body, not a condition of a group.");
            }

            return (condition, group, this.index[group.Id]);
        }

        // C-54 / S5: iterate and assign only directly in a rule body or an explicit body; nested payloads recursively.
        private void CheckScope(NewCondition condition, BlockContainer container, GroupKind kind)
        {
            var name = condition switch { NewAssign => ConditionKinds.Assign, NewIterate => ConditionKinds.Iterate, _ => ConditionKinds.Compare };
            if (!BlockScopeRules.IsAllowed(name, container))
            {
                throw ScopeRejection(kind);
            }

            var (children, inner, innerKind) = condition switch
            {
                NewGroup g => (g.Children, g.ExplicitBody || g.Kind == GroupKind.None ? BlockContainer.ExplicitBody : BlockContainer.Operand, g.Kind),
                NewIterate i => (i.Body, BlockContainer.ExplicitBody, GroupKind.All),
                _ => ((IReadOnlyList<NewCondition>)[], container, kind),
            };
            foreach (var child in children)
            {
                this.CheckScope(child, inner, innerKind);
            }
        }

        private void CheckScope(ConditionBlock block, BlockContainer container, GroupKind kind)
        {
            if (Binds(block) && !BlockScopeRules.IsAllowed(block.GetConditionKind(), container))
            {
                throw ScopeRejection(kind);
            }
        }

        // The children of a group re-written as `kind`: binders need a braced body.
        private void CheckChildren(IEnumerable<ConditionBlock> children, GroupKind kind, bool explicitBody)
        {
            foreach (var child in children)
            {
                this.CheckScope(child, explicitBody ? BlockContainer.ExplicitBody : BlockContainer.Operand, kind);
            }
        }

        private static Rejection ScopeRejection(GroupKind kind) => Reject(
            BlockEditRejectionCodes.ScopeBindingInOperand,
            $"Variables bound inside an '{(kind == GroupKind.Any ? "or" : kind == GroupKind.None ? "not" : "and")}' operand are not visible " +
            "outside it; wrap the operand in { } first.");
    }
}
