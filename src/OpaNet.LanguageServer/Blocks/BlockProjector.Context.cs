// -----------------------------------------------------------------------
// <copyright file="BlockProjector.Context.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.LanguageServer.Blocks;

using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Types;
using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.Rego.Syntax;

/// <content>The projection rules of architecture.md 3.6.1, applied to one document.</content>
public sealed partial class BlockProjector
{
    private sealed class Context(BlockProjector owner, SourceText text, BlockIdAllocator ids, SyntaxNode root)
    {
        private readonly Lazy<ModuleScope> scope = new(() => ModuleScope.Of(root));
        private List<Binding> locals = [];

        public BlockIdAllocator Ids => ids;

        public RuleBlock CodeRule(SyntaxNode rule, string? name, int index) =>
            new(ids.Allocate(BlockIdAllocator.RuleKindName, null, index, rule), RuleKind.Code, name, this.RangeOf(rule), null, rule.ToString(), ReadOnly: true);

        public RuleBlock ProjectRule(SyntaxNode rule, string? name, int index)
        {
            var kind = KindOf(rule);
            if (kind == RuleKind.Code)
            {
                return this.CodeRule(rule, name, index);
            }

            var id = ids.Allocate(BlockIdAllocator.RuleKindName, null, index, rule);
            this.locals = Bindings(rule);
            var bodyNode = rule.ChildNodes().FirstOrDefault(n => n.Kind == SyntaxKind.RuleBody)?.ChildNodes().FirstOrDefault();
            GroupBlock? body = null;
            if (bodyNode is not null)
            {
                var bodyId = ids.Allocate(ConditionKinds.All, id, 0, bodyNode);
                var children = new List<ConditionBlock>();
                if (bodyNode.Kind == SyntaxKind.BracedBody)
                {
                    this.AddStatements(bodyNode, bodyId, BlockContainer.RuleBody, children);
                }
                else
                {
                    this.Add(bodyNode, bodyId, GroupKind.All, BlockContainer.RuleBody, children);
                }

                body = new GroupBlock(bodyId, GroupKind.All, ExplicitBody: false, children, this.RangeOf(bodyNode));
            }

            return new RuleBlock(id, kind, name, this.RangeOf(rule), body, null, ReadOnly: false);
        }

        private static RuleKind KindOf(SyntaxNode rule)
        {
            var nodes = rule.ChildNodes().ToList();
            if (nodes.Count(n => n.Kind == SyntaxKind.RuleBody) > 1 || nodes.Any(n => n.Kind == SyntaxKind.ElseClause) ||
                nodes.FirstOrDefault(n => n.Kind == SyntaxKind.RuleHead) is not { } head)
            {
                return RuleKind.Code;
            }

            var target = head.ChildNodes().FirstOrDefault();
            var tokens = head.ChildTokens().Select(t => t.Kind).ToList();
            var hasValue = tokens.Contains(SyntaxKind.ColonEqualsToken) || tokens.Contains(SyntaxKind.EqualsToken);
            if (target?.Kind == SyntaxKind.Ref)
            {
                // Only the classic partial object `name[key] := value` is modelled; other ref heads are code.
                var segments = target.ChildNodes().Skip(1).ToList();
                var isObject = rule.ChildTokens().All(t => t.Kind != SyntaxKind.DefaultKeyword) &&
                    target.ChildNodes().First().Kind == SyntaxKind.Variable &&
                    segments is [{ Kind: SyntaxKind.BracketRefSegment }] &&
                    !tokens.Contains(SyntaxKind.ContainsKeyword);
                return isObject ? RuleKind.Object : RuleKind.Code;
            }

            if (target?.Kind != SyntaxKind.Variable)
            {
                return RuleKind.Code;
            }

            return rule.ChildTokens().Any(t => t.Kind == SyntaxKind.DefaultKeyword) ? RuleKind.Default
                : head.ChildNodes().Any(n => n.Kind == SyntaxKind.RuleArguments) ? RuleKind.Function
                : tokens.Contains(SyntaxKind.ContainsKeyword) ? RuleKind.Set
                : hasValue ? RuleKind.Value
                : RuleKind.Boolean;
        }

        // The literals of a braced body `{ ... }`, each a child of the receiving group.
        private void AddStatements(SyntaxNode bracedBody, string parentId, BlockContainer container, List<ConditionBlock> sink)
        {
            var query = bracedBody.ChildNodes().FirstOrDefault(n => n.Kind == SyntaxKind.Query);
            foreach (var literal in query?.ChildNodes() ?? [])
            {
                this.Add(literal, parentId, GroupKind.All, container, sink);
            }
        }

        // Projects one condition into sink. Chains of the receiving group's own operator are flattened into it.
        private void Add(SyntaxNode node, string parentId, GroupKind parentKind, BlockContainer container, List<ConditionBlock> sink)
        {
            if (node.Kind == SyntaxKind.Literal)
            {
                var parts = node.ChildNodes().ToList();
                if (parts is not [var expression] || expression.Kind == SyntaxKind.WithModifier)
                {
                    sink.Add(this.Code(node, parentId, sink.Count));
                    return;
                }

                node = expression;
            }

            while (node.Kind == SyntaxKind.ParenthesizedExpression && node.ChildNodes().FirstOrDefault() is { } inner)
            {
                node = inner;
            }

            switch (node.Kind)
            {
                case SyntaxKind.LogicalAndExpression or SyntaxKind.LogicalOrExpression:
                    var kind = node.Kind == SyntaxKind.LogicalAndExpression ? GroupKind.All : GroupKind.Any;
                    var flattens = kind == parentKind || (kind == GroupKind.All && parentKind == GroupKind.None);
                    if (flattens)
                    {
                        foreach (var operand in node.ChildNodes())
                        {
                            this.Add(operand, parentId, parentKind, BlockContainer.Operand, sink);
                        }

                        return;
                    }

                    var groupId = ids.Allocate(kind == GroupKind.All ? ConditionKinds.All : ConditionKinds.Any, parentId, sink.Count, node);
                    var children = new List<ConditionBlock>();
                    foreach (var operand in node.ChildNodes())
                    {
                        this.Add(operand, groupId, kind, BlockContainer.Operand, children);
                    }

                    sink.Add(new GroupBlock(groupId, kind, ExplicitBody: false, children, this.RangeOf(node)));
                    return;
                case SyntaxKind.NotExpression when node.ChildNodes().FirstOrDefault() is { } negated:
                    var noneId = ids.Allocate(ConditionKinds.None, parentId, sink.Count, node);
                    var negatedChildren = new List<ConditionBlock>();
                    var explicitBody = negated.Kind == SyntaxKind.BracedBody;
                    if (explicitBody)
                    {
                        this.AddStatements(negated, noneId, BlockContainer.ExplicitBody, negatedChildren);
                    }
                    else
                    {
                        this.Add(negated, noneId, GroupKind.None, BlockContainer.Operand, negatedChildren);
                    }

                    sink.Add(new GroupBlock(noneId, GroupKind.None, explicitBody, negatedChildren, this.RangeOf(node)));
                    return;
                case SyntaxKind.BracedBody:
                    // An explicit `{ ... }` operand is its own body: never flattened, and it re-admits iterate/assign (C-54).
                    var bodyId = ids.Allocate(ConditionKinds.All, parentId, sink.Count, node);
                    var statements = new List<ConditionBlock>();
                    this.AddStatements(node, bodyId, BlockContainer.ExplicitBody, statements);
                    sink.Add(new GroupBlock(bodyId, GroupKind.All, ExplicitBody: true, statements, this.RangeOf(node)));
                    return;
                default:
                    sink.Add(this.Leaf(node, parentId, container, sink.Count));
                    return;
            }
        }

        // compare / call / iterate / assign, or code for anything else and for bindings outside a body (C-54).
        private ConditionBlock Leaf(SyntaxNode node, string parentId, BlockContainer container, int index)
        {
            var nodes = node.ChildNodes().ToList();
            var tokens = node.ChildTokens().Select(t => t.Kind).ToList();
            switch (node.Kind)
            {
                case SyntaxKind.BinaryExpression when nodes.Count == 2 && tokens.Count == 1 && CompareOperator(tokens[0]) is { } op:
                {
                    var id = ids.Allocate(ConditionKinds.Compare, parentId, index, node);
                    var (left, right) = (this.Operand(nodes[0]), this.Operand(nodes[1]));
                    if (op != "in")
                    {
                        (left, right) = (WithExpected(left, right.Type), WithExpected(right, left.Type));
                    }

                    return new CompareBlock(id, op, left, right, this.RangeOf(node));
                }

                case SyntaxKind.BinaryExpression when nodes is [{ Kind: SyntaxKind.Variable } name, var value] &&
                    tokens is [SyntaxKind.ColonEqualsToken] && BlockScopeRules.IsAllowed(ConditionKinds.Assign, container):
                    return new AssignBlock(ids.Allocate(ConditionKinds.Assign, parentId, index, node), name.ToString(), this.Operand(value), this.RangeOf(node));
                case SyntaxKind.Call when this.CallParts(node) is ({ } callee, { } args):
                {
                    var id = ids.Allocate(ConditionKinds.Call, parentId, index, node);
                    return new CallBlock(id, callee.ToString(), this.Arguments(callee, args), this.RangeOf(node));
                }

                case SyntaxKind.SomeDeclaration or SyntaxKind.EveryExpression when
                    BlockScopeRules.IsAllowed(ConditionKinds.Iterate, container) && tokens.Contains(SyntaxKind.InKeyword) &&
                    nodes.Count >= 2 && nodes[0].Kind == SyntaxKind.TermList && nodes[0].ChildNodes().All(v => v.Kind == SyntaxKind.Variable):
                {
                    var every = node.Kind == SyntaxKind.EveryExpression;
                    if (every && (nodes.Count != 3 || nodes[2].Kind != SyntaxKind.BracedBody))
                    {
                        break;
                    }

                    var id = ids.Allocate(ConditionKinds.Iterate, parentId, index, node);
                    var vars = nodes[0].ChildNodes().Select(v => v.ToString()).ToList();
                    var domain = this.Operand(nodes[1]);
                    GroupBlock? body = null;
                    if (every)
                    {
                        var bodyId = ids.Allocate(ConditionKinds.All, id, 0, nodes[2]);
                        var children = new List<ConditionBlock>();
                        this.AddStatements(nodes[2], bodyId, BlockContainer.ExplicitBody, children);
                        body = new GroupBlock(bodyId, GroupKind.All, ExplicitBody: true, children, this.RangeOf(nodes[2]));
                    }

                    return new IterateBlock(id, every ? IterateForm.Every : IterateForm.Some, vars, domain, body, this.RangeOf(node));
                }
            }

            return this.Code(node, parentId, index);
        }

        private CodeBlock Code(SyntaxNode node, string parentId, int index) =>
            new(ids.Allocate(ConditionKinds.Code, parentId, index, node), node.ToString(), this.RangeOf(node));

        private static string? CompareOperator(SyntaxKind token) => token switch
        {
            SyntaxKind.EqualsEqualsToken => "==",
            SyntaxKind.ExclamationEqualsToken => "!=",
            SyntaxKind.LessThanToken => "<",
            SyntaxKind.LessThanEqualsToken => "<=",
            SyntaxKind.GreaterThanToken => ">",
            SyntaxKind.GreaterThanEqualsToken => ">=",
            SyntaxKind.InKeyword => "in",
            _ => null,
        };

        // An empty slot expects the type of the value it is compared with (3.6.3).
        private static Operand WithExpected(Operand operand, string? expected) =>
            operand.Kind == OperandKind.Empty && expected is not null ? operand with { ExpectedType = expected } : operand;

        private (SyntaxNode Callee, IReadOnlyList<SyntaxNode> Args)? CallParts(SyntaxNode call)
        {
            var nodes = call.ChildNodes().ToList();
            if (nodes is not [{ Kind: SyntaxKind.Variable or SyntaxKind.Ref } callee, { Kind: SyntaxKind.ArgumentList } list])
            {
                return null;
            }

            var args = list.ChildNodes().FirstOrDefault(n => n.Kind == SyntaxKind.TermList)?.ChildNodes().ToList() ?? [];
            return (callee, args);
        }

        private List<Operand> Arguments(SyntaxNode callee, IReadOnlyList<SyntaxNode> args)
        {
            var declared = this.Signature(callee)?.Args ?? [];
            return [.. args.Select((arg, i) => WithExpected(this.Operand(arg), i < declared.Count ? declared[i]?.ToString() : null))];
        }

        // The callee's own rule or import shadows a builtin of the same name, so resolve it first (user function type
        // from the checker, null when unknown); only a name the module does not define is a builtin.
        private FunctionType? Signature(SyntaxNode callee) =>
            this.Resolve(callee) is { } path ? owner.types?.GetByRef(new Ref(path)) as FunctionType
                : owner.builtins is not null && owner.builtins.TryGet(callee.ToString(), out var builtin) ? builtin.Decl
                : null;

        private Operand Operand(SyntaxNode node)
        {
            var range = this.RangeOf(node);
            var source = node.ToString();
            switch (node.Kind)
            {
                case SyntaxKind.Variable when SlotVariable().IsMatch(source):
                    return new Operand(OperandKind.Empty, source, null, null, range);
                case SyntaxKind.Variable:
                case SyntaxKind.Ref when node.ChildNodes().FirstOrDefault()?.Kind == SyntaxKind.Variable:
                    return new Operand(OperandKind.Ref, source, this.RefType(node), null, range);
                case SyntaxKind.ScalarLiteral:
                    var scalar = node.ChildTokens().FirstOrDefault()?.Kind switch
                    {
                        SyntaxKind.NumberToken => "number",
                        SyntaxKind.StringToken or SyntaxKind.RawStringToken => "string",
                        SyntaxKind.TrueKeyword or SyntaxKind.FalseKeyword => "boolean",
                        SyntaxKind.NullKeyword => "null",
                        _ => null,
                    };
                    return new Operand(OperandKind.Literal, source, scalar, null, range);
                case SyntaxKind.Call when this.CallParts(node) is ({ } callee, _):
                    var result = this.Signature(callee)?.Result?.ToString();
                    return new Operand(OperandKind.Call, source, result, null, range);
                case SyntaxKind.TemplateString:
                    return new Operand(OperandKind.Template, source, "string", null, range);
                default:
                    return new Operand(OperandKind.Code, source, null, null, range);
            }
        }

        // The checker's type of a ref with static segments: input/data paths, the module's rules and imports.
        private string? RefType(SyntaxNode node) =>
            owner.types is not null && this.Resolve(node) is { } path ? owner.types.GetByRef(new Ref(path))?.ToString() : null;

        // The absolute path of a ref or variable, or null for rule-local variables and dynamic segments.
        private List<Term>? Resolve(SyntaxNode node)
        {
            if (StaticPath(node) is not [{ Value: Var head }, ..] path)
            {
                return null;
            }

            if (head.Name is "input" or "data")
            {
                return path;
            }

            var scope = this.scope.Value;
            IReadOnlyList<Term>? prefix = this.IsLocal(node, head.Name) ? null
                : scope.Imports.TryGetValue(head.Name, out var imported) ? imported
                : scope.Package is { } package && scope.Rules.Contains(head.Name) ? [.. package, new Term(new StringValue(head.Name))]
                : null;
            return prefix is null ? null : [.. prefix, .. path.Skip(1)];
        }

        // Whether `name` at `occurrence` is a variable bound by an enclosing scope rather than a rule or import.
        private bool IsLocal(SyntaxNode occurrence, string name) =>
            this.locals.Any(b => b.Name == name && b.Scope.Contains(occurrence.Span));

        // Variables a rule binds (function args, `:=`, `some`, `every`) with the span they are visible in: args the
        // whole rule, `:=`/`some` their enclosing body or comprehension, `every` vars only the every body.
        private static List<Binding> Bindings(SyntaxNode rule)
        {
            var bindings = new List<Binding>();
            foreach (var node in rule.DescendantNodesAndSelf())
            {
                var (bound, scope) = node.Kind switch
                {
                    SyntaxKind.RuleArguments => (node, rule),
                    SyntaxKind.BinaryExpression when node.ChildTokens().Any(t => t.Kind == SyntaxKind.ColonEqualsToken) &&
                        !node.Ancestors().Any(a => a.Kind == SyntaxKind.RuleHead) => (node.ChildNodes().FirstOrDefault(), EnclosingBody(node, rule)),
                    SyntaxKind.SomeDeclaration => (node.ChildNodes().FirstOrDefault(n => n.Kind == SyntaxKind.TermList), EnclosingBody(node, rule)),
                    SyntaxKind.EveryExpression => (node.ChildNodes().FirstOrDefault(n => n.Kind == SyntaxKind.TermList),
                        node.ChildNodes().LastOrDefault(n => n.Kind == SyntaxKind.BracedBody)),
                    _ => default((SyntaxNode?, SyntaxNode?)),
                };
                if (bound is not null && scope is not null)
                {
                    bindings.AddRange(bound.DescendantNodesAndSelf().Where(n => n.Kind == SyntaxKind.Variable)
                        .Select(v => new Binding(v.ToString(), scope.Span)));
                }
            }

            return bindings;
        }

        private static SyntaxNode EnclosingBody(SyntaxNode node, SyntaxNode rule) =>
            node.Ancestors().FirstOrDefault(a => a.Kind is SyntaxKind.BracedBody or SyntaxKind.RuleBody or SyntaxKind.Rule
                or SyntaxKind.ArrayComprehension or SyntaxKind.SetComprehension or SyntaxKind.ObjectComprehension) ?? rule;

        private sealed record Binding(string Name, TextSpan Scope);

        private Range RangeOf(SyntaxNode node)
        {
            var span = text.GetLinePositionSpan(node.Span);
            return new Range(new Position(span.Start.Line, span.Start.Character), new Position(span.End.Line, span.End.Character));
        }
    }
}
