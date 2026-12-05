// -----------------------------------------------------------------------
// <copyright file="BlockRoundTripProperties.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.LanguageServer.Tests;

using System.Text.Json;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.LanguageServer.Blocks;
using OpaNet.Rego.LanguageServer.Documents;
using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.Rego.Syntax;

/// <summary>
/// A14 (implementation-plan Stage 6.4): a random valid <see cref="BlockEdit"/> changes the re-projected model by exactly
/// that edit, and every byte outside the edited block is unchanged. Seeds are committed so a failure replays.
/// </summary>
[TestClass]
public sealed class BlockRoundTripProperties
{
    private const int EditsPerSeed = 40;

    private static readonly int[] Seeds = [11, 23, 42, 97, 314, 2718, 4096, 65537];

    private static readonly string[] Modules =
    [
        "package roles\n\nimport rego.v2\n\nallow if {\n    input.user.role == \"admin\"\n    input.method == \"GET\" or input.method == \"HEAD\"\n}\n\naudit if not { input.user.internal == true }\n",
        "package p\n\nallow if input.a == 1 or input.b == 2\n\ndeny if input.c != 3\n",
        "package p\n\ndeny contains msg if {\n    some x in input.items\n    x.size > 10 # too big\n    msg := sprintf(\"big %v\", [x.name])\n}\n",
        "package p\n\nok if {\n    every x in input.xs {\n        x.a == 1\n        x.b != 2\n    }\n    input.c < 3\n}\n",
        "package p\n\ngate if {\n    input.a == 1 and input.b == 2\n    not { input.c == 3; input.d == 4 }\n    input.e >= 5 or input.f <= 6 or input.g == 7\n}\n",
    ];

    private static readonly string[] Operators = ["==", "!=", "<", "<=", ">", ">="];

    [TestMethod]
    public void RandomValidEdits_ChangeTheModelByExactlyThatEdit_AndNoBytesOutsideIt()
    {
        var failures = new List<string>();
        foreach (var seed in Seeds)
        {
            var random = new Random(seed);
            for (var n = 0; n < EditsPerSeed; n++)
            {
                var text = Modules[random.Next(Modules.Length)];
                var document = DocumentState.Create("file:///p.rego", 1, text, new ParserOptions(RegoVersion.V2));
                var model = Project(document);
                var (edit, expected, scope) = RandomEdit(random, model, n);
                var label = $"seed {seed} edit {n}: {edit.Op} {edit.Target ?? edit.Parent} {edit.Payload} on module {Array.IndexOf(Modules, text)}";
                try
                {
                    Check(document, edit, expected(model.Rules.Select(Shape.Of).ToList()), scope);
                }
                catch (Exception ex)
                {
                    failures.Add($"{label}: {ex.Message}");
                }
            }
        }

        failures.Should().BeEmpty();
    }

    private static void Check(DocumentState document, BlockEdit edit, List<Shape> expected, Rego.LanguageServer.Protocol.Range scope)
    {
        var result = new BlockEditPlanner(builtins: BuiltinCatalog.Opa_1_23_0).Plan(document, edit);
        var applied = result.Should().BeOfType<AppliedBlockEdit>((result as RejectedBlockEdit)?.Reason).Which;
        var before = document.SourceText;
        int Offset(Position p) => before.GetOffset(new LinePosition(p.Line, p.Character));
        var after = before.WithChanges(applied.Edits.Select(e => new TextChange(TextSpan.FromBounds(Offset(e.Range.Start), Offset(e.Range.End)), e.NewText))).ToString();

        // Prefix / suffix: the bytes before and after the edited block are identical.
        var (start, end) = (Offset(scope.Start), Offset(scope.End));
        after[..start].Should().Be(before.Text[..start], "the prefix before the edited block is unchanged");
        after[(after.Length - (before.Length - end))..].Should().Be(before.Text[end..], "the suffix after the edited block is unchanged");

        var reprojected = Project(DocumentState.Create("file:///p.rego", 2, after, new ParserOptions(RegoVersion.V2)));
        reprojected.StaleRuleIds.Should().BeEmpty();
        string.Join("\n", reprojected.Rules.Select(Shape.Of)).Should().Be(string.Join("\n", expected), $"the edit changes only its block; text:\n{after}");
    }

    // Picks one op and its expected effect on the shape of the model, and the range no byte outside of may change.
    private static (BlockEdit Edit, Func<List<Shape>, List<Shape>> Expected, Rego.LanguageServer.Protocol.Range Scope) RandomEdit(Random random, ModuleModel model, int n)
    {
        var blocks = model.Rules.Where(r => r.Body is not null).SelectMany(r => Descendants(r.Body!).Select(b => (Rule: r, b.Block, b.Parent))).ToList();
        var compares = blocks.Where(b => b.Block is CompareBlock).ToList();
        var groups = blocks.Where(b => b.Block is GroupBlock).Select(b => (b.Rule, Group: (GroupBlock)b.Block)).ToList();
        while (true)
        {
            switch (random.Next(4))
            {
                case 0:
                    {
                        var (_, block, _) = compares[random.Next(compares.Count)];
                        var compare = (CompareBlock)block;
                        var op = Operators.Where(o => o != compare.Op).ElementAt(random.Next(Operators.Length - 1));
                        return (Edit(BlockEditOp.SetOperator, target: compare.Id, payload: $$"""{ "op": "{{op}}" }"""),
                            shapes => Shape.Replace(shapes, compare.Id, s => s with { Label = $"compare({s.Children[0].Label} {op} {s.Children[1].Label})" }),
                            compare.Range);
                    }

                case 1:
                    {
                        var (_, block, _) = compares[random.Next(compares.Count)];
                        var compare = (CompareBlock)block;
                        var value = $"\"v{n}\"";
                        return (Edit(BlockEditOp.SetOperand, target: compare.Id, payload: $$"""{ "slot": "right", "operand": { "kind": "literal", "text": {{JsonSerializer.Serialize(value)}} } }"""),
                            shapes => Shape.Replace(shapes, compare.Id, s => s with { Label = $"compare({s.Children[0].Label} {compare.Op} {value})" }),
                            compare.Range);
                    }

                case 2:
                    {
                        // Only groups that stay groups: a rule body with two children, any other group with three.
                        var deletable = groups.Where(g => g.Group.Children.Count >= (g.Rule.Body == g.Group ? 2 : 3)).ToList();
                        if (deletable.Count == 0)
                        {
                            continue;
                        }

                        var (rule, group) = deletable[random.Next(deletable.Count)];
                        var child = group.Children[random.Next(group.Children.Count)];
                        return (Edit(BlockEditOp.Delete, target: child.Id),
                            shapes => Shape.Replace(shapes, group.Id, s => s with { Children = [.. s.Children.Where(c => c.Id != child.Id)] }),
                            rule.Body == group ? rule.Range : group.Range);
                    }

                default:
                    {
                        var (rule, group) = groups[random.Next(groups.Count)];
                        var at = random.Next(group.Children.Count + 1);
                        var value = $"input.n{n} == {n}";
                        return (Edit(BlockEditOp.Insert, parent: group.Id, index: at,
                                payload: $$"""{ "kind": "compare", "op": "==", "left": { "kind": "ref", "text": "input.n{{n}}" }, "right": { "kind": "literal", "text": "{{n}}" } }"""),
                            shapes => Shape.Replace(shapes, group.Id, s => s with { Children = [.. s.Children.Take(at), new Shape("+", $"compare(input.n{n} == {n})", []), .. s.Children.Skip(at)] }),
                            rule.Range);
                    }
            }
        }
    }

    private static IEnumerable<(ConditionBlock Block, ConditionBlock? Parent)> Descendants(ConditionBlock block, ConditionBlock? parent = null)
    {
        yield return (block, parent);
        IEnumerable<ConditionBlock> children = block switch
        {
            GroupBlock group => group.Children,
            IterateBlock { Body: { } body } => [body],
            _ => [],
        };
        foreach (var child in children.SelectMany(c => Descendants(c, block)))
        {
            yield return child;
        }
    }

    private static ModuleModel Project(DocumentState document) => new BlockProjector(builtins: BuiltinCatalog.Opa_1_23_0).Project(document).Model;

    private static BlockEdit Edit(BlockEditOp op, string? target = null, string? parent = null, int? index = null, string payload = "{}") =>
        new("file:///p.rego", 1, op, target, parent, index, JsonDocument.Parse(payload).RootElement.Clone());

    // The shape of a block without ids or ranges: what a block edit is allowed to change.
    private sealed record Shape(string Id, string Label, List<Shape> Children)
    {
        public static Shape Of(RuleBlock rule) => new(rule.Id, $"{rule.Kind} {rule.Name}", rule.Body is { } body ? [Of(body)] : []);

        public static Shape Of(ConditionBlock block) => block switch
        {
            GroupBlock g => new(g.Id, $"{g.GetConditionKind()}{(g.ExplicitBody ? "{}" : string.Empty)}", [.. g.Children.Select(Of)]),
            CompareBlock c => new(c.Id, $"compare({c.Left.Text} {c.Op} {c.Right.Text})", [new(string.Empty, c.Left.Text, []), new(string.Empty, c.Right.Text, [])]),
            IterateBlock i => new(i.Id, $"{i.Form} {string.Join(", ", i.Vars)} in {i.Domain.Text}", i.Body is { } body ? [Of(body)] : []),
            CallBlock c => new(c.Id, $"call {c.Name}({string.Join(", ", c.Args.Select(a => a.Text))})", []),
            AssignBlock a => new(a.Id, $"assign {a.Name} := {a.Value.Text}", []),
            CodeBlock k => new(k.Id, $"code {k.Text}", []),
            _ => throw new InvalidOperationException(block.GetType().Name),
        };

        public static List<Shape> Replace(List<Shape> shapes, string id, Func<Shape, Shape> change) =>
            [.. shapes.Select(s => s.Id == id ? change(s) : s with { Children = Replace(s.Children, id, change) })];

        public override string ToString() => this.Children.Count == 0 || this.Label.StartsWith("compare", StringComparison.Ordinal)
            ? this.Label
            : $"{this.Label}[{string.Join(", ", this.Children)}]";
    }
}
