// -----------------------------------------------------------------------
// <copyright file="BlockEditPlannerTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.LanguageServer.Tests;

using System.Diagnostics.Metrics;
using System.Text.Json;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.LanguageServer;
using OpaNet.Rego.LanguageServer.Blocks;
using OpaNet.Rego.LanguageServer.Documents;
using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.Rego.Syntax;
using StreamJsonRpc;
using StreamJsonRpc.Protocol;

/// <summary><c>BlockEditPlanner</c> and <c>rego/applyBlockEdit</c> (architecture.md 3.6.3, S4, S5; tech-spec 7.2).</summary>
[TestClass]
public sealed class BlockEditPlannerTests
{
    private const string Uri = "file:///workspace/roles.rego";

    private const string Roles =
        "package roles\n\nimport rego.v2\n\nallow if {\n    input.user.role == \"admin\"\n    input.method == \"GET\" or input.method == \"HEAD\"\n}\n\n" +
        "audit if not { input.user.internal }\n";

    private const string StaleMatrix = Roles +
        "\nreview if {\n    input.user.role == \"auditor\"\n    input.method == \"GET\" or input.method == \"POST\"\n}\n";

    private const string Compare = """{ "kind": "compare", "op": "==", "left": { "kind": "ref", "text": "input.user.role" }, "right": { "kind": "empty" } }""";

    [TestMethod]
    public void S4_InsertIntoTheBody_WritesOneCompareWithASlot()
    {
        var document = Open(Roles, version: 7);
        var body = Model(document).Rules[0].Body!;

        var result = Plan(document, BlockEditOp.Insert, parent: body.Id, index: 2, payload: Compare);

        result.Version.Should().Be(7);
        result.Should().BeOfType<AppliedBlockEdit>().Which.Edits.Should().ContainSingle().Which.NewText.Should().Contain("input.user.role == __slot_1__");
        var after = Apply(document, result);
        after.Should().StartWith(Roles[..Roles.IndexOf("\n}", StringComparison.Ordinal)]).And.EndWith(Roles[Roles.IndexOf("\n}", StringComparison.Ordinal)..]);
        var added = Model(Open(after, 8)).Rules[0].Body!.Children.Should().HaveCount(3).And.Subject.Last().Should().BeOfType<CompareBlock>().Which;
        added.Left.Text.Should().Be("input.user.role");
        added.Right.Kind.Should().Be(OperandKind.Empty);

        // E2E-P6-21: filling the slot replaces only the placeholder.
        var filled = Open(after, 8);
        var slotted = (CompareBlock)Model(filled).Rules[0].Body!.Children[2];
        var fill = Plan(filled, BlockEditOp.SetOperand, target: slotted.Id, payload: """{ "slot": "right", "operand": { "kind": "literal", "text": "\"auditor\"" } }""");
        Apply(filled, fill).Should().Be(after.Replace("__slot_1__", "\"auditor\"", StringComparison.Ordinal));
    }

    [TestMethod]
    [DataRow("""{ "kind": "iterate", "form": "some", "vars": ["x"], "domain": { "kind": "ref", "text": "input.items" } }""")]
    [DataRow("""{ "kind": "assign", "name": "x", "value": { "kind": "literal", "text": "1" } }""")]
    [DataRow("""{ "kind": "group", "groupKind": "all", "explicitBody": false, "children": [{ "kind": "assign", "name": "x" }] }""")]
    public void S5_ABinderIntoANonExplicitAny_IsRejectedWithAReason(string payload)
    {
        var document = Open(Roles);
        var any = Model(document).Rules[0].Body!.Children[1];

        var rejected = Plan(document, BlockEditOp.Insert, parent: any.Id, payload: payload).Should().BeOfType<RejectedBlockEdit>().Which;

        rejected.Code.Should().Be(BlockEditRejectionCodes.ScopeBindingInOperand);
        rejected.Reason.Should().Contain("not visible outside it");
    }

    [TestMethod]
    public void S5_TheSameIterateInAnExplicitBody_Applies()
    {
        var document = Open("package p\n\nallow if { input.a == 1 } or input.b == 2\n");
        var any = (GroupBlock)Model(document).Rules[0].Body!.Children[0];

        var result = Plan(document, BlockEditOp.Insert, parent: any.Children[0].Id,
            payload: """{ "kind": "iterate", "form": "some", "vars": ["x"], "domain": { "kind": "ref", "text": "input.items" } }""");

        var explicitBody = (GroupBlock)((GroupBlock)Model(Open(Apply(document, result), 2)).Rules[0].Body!.Children[0]).Children[0];
        explicitBody.ExplicitBody.Should().BeTrue();
        explicitBody.Children.Should().HaveCount(2).And.Subject.Last().Should().BeOfType<IterateBlock>();
    }

    [TestMethod]
    public void StaleRule_RejectsEveryIdThatLandsInIt_WhileAFreshRuleStaysEditable()
    {
        var v1 = Open(StaleMatrix);
        var model = Model(v1);
        var (allow, review) = (model.Rules[0].Body!, model.Rules[2].Body!);
        var a32 = (GroupBlock)review.Children[1];
        var (g1, c11, c13) = (allow.Id, allow.Children[0].Id, ((GroupBlock)allow.Children[1]).Children[0].Id);
        var (r3, g3, c31, c33, c34) = (model.Rules[2].Id, review.Id, review.Children[0].Id, a32.Children[0].Id, a32.Children[1].Id);
        var v2 = Remember(v1).WithChanges(2, [new TextDocumentContentChangeEvent(Range(13, 51, 13, 51), " ==")]);
        Model(v2).StaleRuleIds.Should().Equal(r3);

        var rows = new (BlockEditOp Op, string? Target, string? Parent, int? Index, string Payload, string Stale)[]
        {
            (BlockEditOp.Insert, null, g3, 0, Compare, g3),
            (BlockEditOp.Insert, null, a32.Id, 1, Compare, a32.Id),
            (BlockEditOp.Move, c31, g1, 0, "{}", c31),
            (BlockEditOp.Move, c11, a32.Id, 0, "{}", a32.Id),
            (BlockEditOp.Move, c33, a32.Id, 1, "{}", c33),
            (BlockEditOp.Delete, c34, null, null, "{}", c34),
            (BlockEditOp.Delete, r3, null, null, "{}", r3),
            (BlockEditOp.SetGroupKind, a32.Id, null, null, """{ "kind": "all" }""", a32.Id),
            (BlockEditOp.SetOperator, c31, null, null, """{ "op": "!=" }""", c31),
            (BlockEditOp.SetOperand, c33, null, null, """{ "slot": "right", "operand": { "kind": "literal", "text": "\"PUT\"" } }""", c33),
            (BlockEditOp.WrapInGroup, c31, null, null, $$"""{ "ids": ["{{c31}}", "{{a32.Id}}"], "groupKind": "any", "explicitBody": false }""", c31),
            (BlockEditOp.WrapInGroup, c11, null, null, $$"""{ "ids": ["{{c11}}", "{{c33}}"], "groupKind": "any", "explicitBody": false }""", c33),
        };
        foreach (var row in rows)
        {
            var rejected = Plan(v2, row.Op, row.Target, row.Parent, row.Index, row.Payload).Should().BeOfType<RejectedBlockEdit>().Which;
            rejected.Code.Should().Be(BlockEditRejectionCodes.StaleTarget, $"{row.Op} {row.Target ?? row.Parent}");
            rejected.Reason.Should().Contain(row.Stale);
        }

        var fresh = Plan(v2, BlockEditOp.SetOperator, target: c13, payload: """{ "op": "!=" }""");
        fresh.Should().BeOfType<AppliedBlockEdit>().Which.Edits.Should().ContainSingle().Which.NewText.Should().Be("!=");
        Apply(v2, fresh).Should().Be(v2.SourceText.ToString().Replace("method == \"GET\" or input.method == \"HEAD\"", "method != \"GET\" or input.method == \"HEAD\"", StringComparison.Ordinal));
    }

    [TestMethod]
    [DataRow(0, 0, 0, 7, "pack")]
    [DataRow(2, 12, 2, 14, "")]
    public void ModuleError_RejectsWithStaleModelBeforeAnyOtherCheck(int line, int start, int endLine, int end, string replacement)
    {
        var v1 = Open(StaleMatrix);
        var g1 = Model(v1).Rules[0].Body!.Id;
        var v2 = Remember(v1).WithChanges(2, [new TextDocumentContentChangeEvent(Range(line, start, endLine, end), replacement)]);

        Plan(v2, BlockEditOp.InsertRule, payload: """{ "kind": "boolean", "name": "deny" }""").Should().BeOfType<RejectedBlockEdit>().Which.Code.Should().Be(BlockEditRejectionCodes.StaleModel);
        Plan(v2, BlockEditOp.Insert, parent: g1, index: 0, payload: Compare).Should().BeOfType<RejectedBlockEdit>().Which.Code.Should().Be(BlockEditRejectionCodes.StaleModel);
        Plan(v2, BlockEditOp.Delete, target: "b999").Should().BeOfType<RejectedBlockEdit>().Which.Code.Should().Be(BlockEditRejectionCodes.StaleModel);
    }

    [TestMethod]
    public void TypedRejections_LeaveTheTextUntouched()
    {
        var document = Open("package p\n\nallow if {\n    input.a\n    input.b == 1\n}\n");
        var body = Model(document).Rules[0].Body!;

        Code(Plan(document, BlockEditOp.SetOperand, target: body.Children[0].Id, payload: """{ "slot": "left", "operand": { "kind": "ref", "text": "input.x" } }"""))
            .Should().Be(BlockEditRejectionCodes.UnmodelledTarget);
        Code(Plan(document, BlockEditOp.Delete, target: "b999")).Should().Be(BlockEditRejectionCodes.UnknownBlock);
        Code(Plan(document, BlockEditOp.Insert, target: body.Children[1].Id, parent: body.Id, payload: Compare)).Should().Be(BlockEditRejectionCodes.InvalidPayload);
        Code(Plan(document, BlockEditOp.Insert, parent: body.Id, payload: """{ "kind": "call", "name": "no_such_function" }""")).Should().Be(BlockEditRejectionCodes.InvalidPayload);
        Code(Plan(document, BlockEditOp.SetOperand, target: body.Children[1].Id, payload: """{ "slot": "right", "operand": { "kind": "literal", "text": "1 +" } }"""))
            .Should().Be(BlockEditRejectionCodes.InvalidPayload);
    }

    [TestMethod]
    public void AnOperandThatParsesAloneButBreaksInPlace_IsRejectedWouldBreakSyntax()
    {
        // `x in y` is a single term on its own, but as the domain of `some x in ...` it reads `some x in x in y`.
        var document = Open("package p\n\nok if {\n    some x in input.xs\n    x.a == 1\n}\n");
        var iterate = Model(document).Rules[0].Body!.Children[0];

        var rejected = Plan(document, BlockEditOp.SetOperand, target: iterate.Id, payload: """{ "slot": "domain", "operand": { "kind": "ref", "text": "x in y" } }""");

        Code(rejected).Should().Be(BlockEditRejectionCodes.WouldBreakSyntax);
    }

    [TestMethod]
    public void AnOperandCarryingAComment_IsRejectedInvalidPayload()
    {
        // Spliced inline, `# note` would comment out the rest of the line; in a multi-line body that still parses with
        // a different meaning, so the post-check cannot catch it and the payload check rejects every comment.
        var document = Open("package p\n\nallow if { input.a == 1 }\n");
        var compare = Model(document).Rules[0].Body!.Children[0];

        var rejected = Plan(document, BlockEditOp.SetOperand, target: compare.Id, payload: """{ "slot": "left", "operand": { "kind": "ref", "text": "input.x # note" } }""");

        Code(rejected).Should().Be(BlockEditRejectionCodes.InvalidPayload);
    }

    [TestMethod]
    public void PostCheck_RejectsNewErrorsEvenWhenAStaleSiblingKeepsTheErrorCountEqual()
    {
        var document = Open("package p\nok if {\n    some x in input.xs\n    x.a == 1\n}\nbad if input.x == ==\n");
        var iterate = Model(document).Rules[0].Body!.Children[0];

        var broken = Plan(document, BlockEditOp.SetOperand, target: iterate.Id, payload: """{ "slot": "domain", "operand": { "kind": "ref", "text": "x in y" } }""");
        var harmless = Plan(document, BlockEditOp.SetOperand, target: iterate.Id, payload: """{ "slot": "domain", "operand": { "kind": "ref", "text": "input.ys" } }""");

        Code(broken).Should().Be(BlockEditRejectionCodes.WouldBreakSyntax);
        Apply(document, harmless).Should().Be("package p\nok if {\n    some x in input.ys\n    x.a == 1\n}\nbad if input.x == ==\n", "the sibling's existing errors move with the text and are not new");
    }

    [TestMethod]
    public void ABinderInsertedOrMovedIntoAnAndChain_SplitsTheChainAndKeepsTheRequestedIndex()
    {
        var inline = Open("package p\n\nallow if { input.a == 1 and input.b == 2 }\n");
        var inserted = Apply(inline, Plan(inline, BlockEditOp.Insert, parent: Model(inline).Rules[0].Body!.Id, index: 1,
            payload: """{ "kind": "assign", "name": "x", "value": { "kind": "literal", "text": "1" } }"""));
        inserted.Should().Be("package p\n\nallow if { input.a == 1; x := 1; input.b == 2 }\n");

        var lines = Open("package p\n\nallow if {\n    input.a == 1 and input.b == 2\n    x := 1\n}\n");
        var body = Model(lines).Rules[0].Body!;
        var moved = Apply(lines, Plan(lines, BlockEditOp.Move, target: body.Children[2].Id, parent: body.Id, index: 1));
        moved.Should().Be("package p\n\nallow if {\n    input.a == 1\n    x := 1\n    input.b == 2\n}\n");

        foreach (var text in new[] { inserted, moved })
        {
            Model(Open(text, 2)).Rules[0].Body!.Children.Select(c => c.GetConditionKind()).Should().Equal("compare", "assign", "compare");
        }
    }

    [TestMethod]
    public void ABinderInsertedOrMovedIntoAParenthesisedAndChain_RewritesTheLiteralAndKeepsTheRequestedIndex()
    {
        var inline = Open("package p\n\nallow if { (input.a == 1 and input.b == 2) }\n");
        Model(inline).Rules[0].Body!.Children.Should().HaveCount(2, "the projector flattens the parenthesised chain into the body");
        var inserted = Apply(inline, Plan(inline, BlockEditOp.Insert, parent: Model(inline).Rules[0].Body!.Id, index: 1,
            payload: """{ "kind": "assign", "name": "x", "value": { "kind": "literal", "text": "1" } }"""));
        inserted.Should().Be("package p\n\nallow if { input.a == 1; x := 1; input.b == 2 }\n");

        var lines = Open("package p\n\nallow if {\n    (input.a == 1 and # why b\n        input.b == 2)\n    x := 1\n}\n");
        var body = Model(lines).Rules[0].Body!;
        var moved = Apply(lines, Plan(lines, BlockEditOp.Move, target: body.Children[2].Id, parent: body.Id, index: 0));
        moved.Should().Be("package p\n\nallow if {\n    x := 1\n    input.a == 1 and # why b\n        input.b == 2\n}\n");

        foreach (var (text, kinds) in new[] { (inserted, new[] { "compare", "assign", "compare" }), (moved, ["assign", "compare", "compare"]) })
        {
            Model(Open(text, 2)).Rules[0].Body!.Children.Select(c => c.GetConditionKind()).Should().Equal(kinds);
        }
    }

    [TestMethod]
    public void PlacementsThatRewriteAnExpression_KeepTheCommentsBetweenItsConditions()
    {
        var negated = Open("package p\n\nallow if not (input.a == 1 and # keep this explanation\n    input.b == 2)\n");
        var none = Model(negated).Rules[0].Body!.Children.Should().ContainSingle().Which.Should().BeOfType<GroupBlock>().Subject;
        none.Kind.Should().Be(GroupKind.None);
        Apply(negated, Plan(negated, BlockEditOp.Insert, parent: none.Id, index: 1, payload: Compare))
            .Should().Be("package p\n\nallow if not (input.a == 1 and # keep this explanation\n    input.user.role == __slot_1__ and input.b == 2)\n");

        var single = Open("package p\n\nallow if input.a == 1 and # keep this explanation\n    input.b == 2\n");
        var braced = Apply(single, Plan(single, BlockEditOp.Insert, parent: Model(single).Rules[0].Body!.Id, index: 1,
            payload: """{ "kind": "assign", "name": "x", "value": { "kind": "literal", "text": "1" } }"""));
        braced.Should().Be("package p\n\nallow if {\n    input.a == 1 # keep this explanation\n    x := 1\n    input.b == 2\n}\n");
        Model(Open(braced, 2)).Rules[0].Body!.Children.Select(c => c.GetConditionKind()).Should().Equal("compare", "assign", "compare");
    }

    [TestMethod]
    public void MovingAnAnnotatedBinderOutOfANestedBody_WritesItsCommentOnce()
    {
        var document = Open("package p\n\nallow if {\n    input.c == 3 and {\n        x := 1 # keep this explanation\n        input.a == 1\n    } and input.b == 2\n}\n");
        var body = Model(document).Rules[0].Body!;
        var nested = body.Children[1].Should().BeOfType<GroupBlock>().Subject;

        var moved = Apply(document, Plan(document, BlockEditOp.Move, target: nested.Children[0].Id, parent: body.Id, index: 2));
        moved.Should().Be("package p\n\nallow if {\n    input.c == 3 and {\n        input.a == 1\n    }\n    x := 1 # keep this explanation\n    input.b == 2\n}\n");
        moved.Split("# keep this explanation").Should().HaveCount(2, "the comment is written exactly once");
        Model(Open(moved, 2)).Rules[0].Body!.Children.Select(c => c.GetConditionKind()).Should().Equal("compare", "all", "assign", "compare");

        // `{ ... }` alone as a statement is a set literal, so [group, x, b] has no Rego text: rejected, nothing written.
        var alone = Open("package p\n\nallow if {\n    {\n        x := 1 # keep this explanation\n        input.a == 1\n    } and input.b == 2\n}\n");
        var aloneBody = Model(alone).Rules[0].Body!;
        var rejected = Plan(alone, BlockEditOp.Move, target: ((GroupBlock)aloneBody.Children[0]).Children[0].Id, parent: aloneBody.Id, index: 1)
            .Should().BeOfType<RejectedBlockEdit>().Which;
        rejected.Code.Should().Be(BlockEditRejectionCodes.InvalidPayload);
        rejected.Reason.Should().Contain("braced body");
    }

    [TestMethod]
    public void ABinderIntoAnInlineBodyWithABracedOperand_KeepsTheOperandAGroupOrIsRejected()
    {
        var document = Open("package p\n\nallow if { input.a == 1 } and input.b == 2 and input.c == 3\n\ndeny if {\n\ty := 2\n\tinput.d == 4\n}\n");
        var allow = Model(document).Rules[0].Body!;
        allow.Children.Select(c => c.GetConditionKind()).Should().Equal("all", "compare", "compare");
        const string Assign = """{ "kind": "assign", "name": "x", "value": { "kind": "literal", "text": "1" } }""";

        var inserted = Apply(document, Plan(document, BlockEditOp.Insert, parent: allow.Id, index: 0, payload: Assign));
        inserted.Should().StartWith("package p\n\nallow if {\n\tx := 1\n\t{ input.a == 1 } and input.b == 2 and input.c == 3\n}\n");
        Model(Open(inserted, 2)).Rules[0].Body!.Children.Select(c => c.GetConditionKind()).Should().Equal("assign", "all", "compare", "compare");

        var deny = Model(document).Rules[1].Body!;
        var moved = Apply(document, Plan(document, BlockEditOp.Move, target: deny.Children[0].Id, parent: allow.Id, index: 2));
        moved.Should().Be("package p\n\nallow if {\n\t{ input.a == 1 } and input.b == 2\n\ty := 2\n\tinput.c == 3\n}\n\ndeny if {\n\tinput.d == 4\n}\n");
        Model(Open(moved, 2)).Rules[0].Body!.Children.Select(c => c.GetConditionKind()).Should().Equal("all", "compare", "assign", "compare");

        // [group, x, b, c]: the braced operand would stand alone as a statement, where it reads as a set literal.
        var rejected = Plan(document, BlockEditOp.Insert, parent: allow.Id, index: 1, payload: Assign).Should().BeOfType<RejectedBlockEdit>().Which;
        rejected.Code.Should().Be(BlockEditRejectionCodes.InvalidPayload);
        rejected.Reason.Should().Contain("braced body");
        Plan(document, BlockEditOp.Move, target: deny.Children[0].Id, parent: allow.Id, index: 1)
            .Should().BeOfType<RejectedBlockEdit>().Which.Code.Should().Be(BlockEditRejectionCodes.InvalidPayload);
    }

    [TestMethod]
    public void ABinderBesideAnExplicitNegation_StandsBesideItAsAStatement()
    {
        const string Assign = """{ "kind": "assign", "name": "x", "value": { "kind": "literal", "text": "1" } }""";
        var inline = Open("package p\n\nallow if not { input.a == 1 }\n");
        var body = Model(inline).Rules[0].Body!;
        body.Children.Select(c => c.GetConditionKind()).Should().Equal("none");
        var inserted = Apply(inline, Plan(inline, BlockEditOp.Insert, parent: body.Id, index: 1, payload: Assign));
        inserted.Should().Be("package p\n\nallow if {\n\tnot { input.a == 1 }\n\tx := 1\n}\n");
        Model(Open(inserted, 2)).Rules[0].Body!.Children.Select(c => c.GetConditionKind()).Should().Equal("none", "assign");

        var braced = Open("package p\n\nallow if {\n\tnot { input.a == 1 } and input.b == 2\n}\n\ndeny if {\n\ty := 2\n\tinput.d == 4\n}\n");
        var allow = Model(braced).Rules[0].Body!;
        allow.Children.Select(c => c.GetConditionKind()).Should().Equal("none", "compare");
        var placed = Apply(braced, Plan(braced, BlockEditOp.Insert, parent: allow.Id, index: 1, payload: Assign));
        Model(Open(placed, 2)).Rules[0].Body!.Children.Select(c => c.GetConditionKind()).Should().Equal("none", "assign", "compare");

        var moved = Apply(braced, Plan(braced, BlockEditOp.Move, target: Model(braced).Rules[1].Body!.Children[0].Id, parent: allow.Id, index: 1));
        moved.Should().Contain("not { input.a == 1 }").And.Contain("y := 2").And.EndWith("deny if {\n\tinput.d == 4\n}\n");
        Model(Open(moved, 2)).Rules[0].Body!.Children.Select(c => c.GetConditionKind()).Should().Equal("none", "assign", "compare");
    }

    [TestMethod]
    public void MovingAStatement_KeepsItsTrailingComment()
    {
        var document = Open("package p\n\nallow if {\n    input.a == 1 # keep this explanation\n    input.b == 2 or input.c == 3\n}\n");
        var body = Model(document).Rules[0].Body!;

        Apply(document, Plan(document, BlockEditOp.Move, target: body.Children[0].Id, parent: body.Id, index: 1))
            .Should().Be("package p\n\nallow if {\n    input.b == 2 or input.c == 3\n    input.a == 1 # keep this explanation\n}\n", "the comment travels with its statement");
        Apply(document, Plan(document, BlockEditOp.Move, target: body.Children[0].Id, parent: body.Children[1].Id, index: 0))
            .Should().Be("package p\n\nallow if {\n    # keep this explanation\n    input.a == 1 or input.b == 2 or input.c == 3\n}\n", "inside a chain the comment stays on its line");
    }

    [TestMethod]
    public void GroupRewrites_KeepTheCommentsBetweenTheChildren()
    {
        var any = Open("package p\n\nallow if {\n    input.a == 1 or # keep this explanation\n    input.b == 2\n}\n");
        Apply(any, Plan(any, BlockEditOp.SetGroupKind, target: Model(any).Rules[0].Body!.Children[0].Id, payload: """{ "kind": "all" }"""))
            .Should().Be("package p\n\nallow if {\n    input.a == 1 and # keep this explanation\n    input.b == 2\n}\n");

        var statements = Open("package p\n\nallow if {\n    input.a == 1\n    # keep this explanation\n    input.b == 2\n}\n");
        var body = Model(statements).Rules[0].Body!;
        var wrapped = Apply(statements, Plan(statements, BlockEditOp.WrapInGroup, target: body.Children[0].Id,
            payload: $$"""{ "ids": ["{{body.Children[0].Id}}", "{{body.Children[1].Id}}"], "groupKind": "any", "explicitBody": false }"""));
        wrapped.Should().Be("package p\n\nallow if {\n    input.a == 1 or # keep this explanation\n    input.b == 2\n}\n");
        Model(Open(wrapped, 2)).Rules[0].Body!.Children.Should().ContainSingle().Which.Should().BeOfType<GroupBlock>().Which.Kind.Should().Be(GroupKind.Any);
    }

    [TestMethod]
    public void DeletingAStatement_KeepsTheCommentsOfItsNeighbours()
    {
        var document = Open("package p\n\nallow if {\n    input.a == 1 # about a\n    # keep for input.b\n    input.b == 2\n}\n");

        Apply(document, Plan(document, BlockEditOp.Delete, target: Model(document).Rules[0].Body!.Children[0].Id))
            .Should().Be("package p\n\nallow if {\n    # keep for input.b\n    input.b == 2\n}\n");
    }

    [TestMethod]
    public void SlotNumbers_StayAboveEveryNumberInTheText_PastFixedWidthIntegers()
    {
        var document = Open("package p\n\n# __slot_999999999999999999999__\nallow if input.a == 1\n");

        Apply(document, Plan(document, BlockEditOp.Insert, parent: Model(document).Rules[0].Body!.Id, payload: Compare))
            .Should().Contain("input.a == 1 and input.user.role == __slot_1000000000000000000000__");

        // `\d` would match U+0661 (ARABIC-INDIC DIGIT ONE), which no invariant number parser accepts.
        var unicode = Open("package p\n\n# __slot_\u0661__\nallow if input.a == 1\n");
        Apply(unicode, Plan(unicode, BlockEditOp.Insert, parent: Model(unicode).Rules[0].Body!.Id, payload: Compare))
            .Should().Contain("input.a == 1 and input.user.role == __slot_1__");
    }

    [TestMethod]
    [DataRow("""{ "kind": "iterate", "form": "every", "vars": ["x"], "domain": { "kind": "ref", "text": "input.xs" }, "body": "not-an-array" }""")]
    [DataRow("""{ "kind": "iterate", "form": "every", "vars": ["x"], "domain": { "kind": "ref", "text": "input.xs" }, "body": [5] }""")]
    [DataRow("""{ "kind": "iterate", "form": "every", "vars": ["x"], "domain": { "kind": "ref", "text": "input.xs" }, "body": [{ "kind": "compare", "op": "=~" }] }""")]
    public void MalformedNestedPayloads_AreInvalidPayload(string payload)
    {
        var document = Open("package p\n\nallow if input.a == 1\n");

        Code(Plan(document, BlockEditOp.Insert, parent: Model(document).Rules[0].Body!.Id, payload: payload)).Should().Be(BlockEditRejectionCodes.InvalidPayload);
    }

    [TestMethod]
    [DataRow("package p\n\nallow if {\n    input.method == \"GET\" or input.method == \"HEAD\"\n}\n", "all", "input.method == \"GET\" and input.method == \"HEAD\"")]
    [DataRow("package p\n\nallow if {\n    input.a and input.b or input.c\n}\n", "none", "not { input.a and input.b } or input.c")]
    [DataRow("package p\n\naudit if not { input.user.internal }\n", "all", "audit if input.user.internal")]
    public void SetGroupKind_RewritesTheGroupsOperators(string text, string kind, string expected)
    {
        var document = Open(text);
        var group = Model(document).Rules[0].Body!.Children[0] is GroupBlock { Kind: GroupKind.Any } any && kind == "none" ? any.Children[0] : Model(document).Rules[0].Body!.Children[0];

        Apply(document, Plan(document, BlockEditOp.SetGroupKind, target: group.Id, payload: $$"""{ "kind": "{{kind}}" }""")).Should().Contain(expected);
    }

    [TestMethod]
    public void NoOpEdits_ReturnNoChanges()
    {
        var document = Open(Roles);
        var body = Model(document).Rules[0].Body!;

        Plan(document, BlockEditOp.SetOperator, target: body.Children[0].Id, payload: """{ "op": "==" }""").Should().BeOfType<AppliedBlockEdit>().Which.Edits.Should().BeEmpty();
        Plan(document, BlockEditOp.Move, target: body.Children[0].Id, parent: body.Id, index: 0).Should().BeOfType<AppliedBlockEdit>().Which.Edits.Should().BeEmpty();
    }

    [TestMethod]
    public void StructuralOps_EditOnlyTheAffectedText()
    {
        var document = Open(Roles);
        var model = Model(document);
        var body = model.Rules[0].Body!;
        var any = (GroupBlock)body.Children[1];

        Apply(document, Plan(document, BlockEditOp.Delete, target: body.Children[0].Id))
            .Should().Be(Roles.Replace("    input.user.role == \"admin\"\n", string.Empty, StringComparison.Ordinal));
        Apply(document, Plan(document, BlockEditOp.Move, target: body.Children[1].Id, parent: body.Id, index: 0))
            .Should().Contain("allow if {\n    input.method == \"GET\" or input.method == \"HEAD\"\n    input.user.role == \"admin\"\n}");
        Apply(document, Plan(document, BlockEditOp.Delete, target: any.Children[1].Id)).Should().Contain("    input.method == \"GET\"\n}");
        Apply(document, Plan(document, BlockEditOp.Delete, target: model.Rules[1].Id)).Should().Be(Roles[..Roles.IndexOf("\n\naudit", StringComparison.Ordinal)] + "\n");
        Apply(document, Plan(document, BlockEditOp.WrapInGroup, target: body.Children[0].Id,
            payload: $$"""{ "ids": ["{{body.Children[0].Id}}", "{{any.Id}}"], "groupKind": "any", "explicitBody": false }"""))
            .Should().Contain("allow if {\n    input.user.role == \"admin\" or input.method == \"GET\" or input.method == \"HEAD\"\n}");

        var appended = Apply(document, Plan(document, BlockEditOp.InsertRule, payload: """{ "kind": "value", "name": "level" }"""));
        appended.Should().Be(Roles.TrimEnd('\n') + "\n\nlevel := __slot_1__ if __slot_2__ == __slot_3__\n");
        Model(Open(appended, 2)).Rules.Should().HaveCount(3).And.Subject.Last().Kind.Should().Be(RuleKind.Value);
        Apply(document, Plan(document, BlockEditOp.InsertRule, index: 0, payload: """{ "kind": "function", "name": "f", "args": ["x"] }"""))
            .Should().Contain("import rego.v2\n\nf(x) := __slot_1__ if __slot_2__ == __slot_3__\n\nallow if {");
    }

    [TestMethod]
    public void InsertedGroupsAndBinders_ParseWithTheIntendedStructure()
    {
        var document = Open("package p\n\nallow if input.a == 1\n");
        var body = Model(document).Rules[0].Body!;

        var any = Apply(document, Plan(document, BlockEditOp.Insert, parent: body.Id, payload: """{ "kind": "group", "groupKind": "any", "explicitBody": false }"""));
        any.Should().Contain("allow if input.a == 1 and (__slot_1__ == __slot_2__ or __slot_3__ == __slot_4__)");
        var binder = Apply(document, Plan(document, BlockEditOp.Insert, parent: body.Id, payload: """{ "kind": "assign", "name": "x" }"""));
        Model(Open(binder, 2)).Rules[0].Body!.Children.Select(c => c.GetConditionKind()).Should().Equal("compare", "assign");
        var call = Apply(document, Plan(document, BlockEditOp.Insert, parent: body.Id, index: 0, payload: """{ "kind": "call", "name": "startswith" }"""));
        call.Should().Contain("allow if startswith(__slot_1__, __slot_2__) and input.a == 1");
    }

    [TestMethod]
    public async Task ApplyBlockEditRequest_PlansPurelyCountsRejectionsAndRejectsStaleVersions()
    {
        await using var harness = LspTestHarness.Create();
        var rejections = new List<string?>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (ReferenceEquals(instrument.Meter, harness.Meter) && instrument.Name == LanguageServerMetrics.BlockEditRejections)
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, _, tags, _) => rejections.Add(tags[0].Value as string));
        listener.Start();
        await harness.InitializeAsync();
        await harness.OpenAsync(Uri, Roles, version: 7);
        var model = await harness.RequestAsync<JsonElement>("rego/blockModel", new BlockModelParams(new TextDocumentIdentifier(Uri)));
        var body = model.GetProperty("rules")[0].GetProperty("body");

        var applied = await harness.RequestAsync<JsonElement>("rego/applyBlockEdit", Edit(BlockEditOp.Insert, 7, parent: body.GetProperty("id").GetString(), index: 2, payload: Compare));
        applied.GetProperty("kind").GetString().Should().Be("applied");
        applied.GetProperty("version").GetInt32().Should().Be(7);
        var again = await harness.RequestAsync<JsonElement>("rego/blockModel", new BlockModelParams(new TextDocumentIdentifier(Uri)));
        again.GetProperty("rules")[0].GetProperty("body").GetProperty("children").GetArrayLength().Should().Be(2);

        var rejected = await harness.RequestAsync<JsonElement>("rego/applyBlockEdit", Edit(BlockEditOp.Delete, 7, target: "b999"));
        rejected.GetProperty("code").GetString().Should().Be(BlockEditRejectionCodes.UnknownBlock);
        rejections.Should().Equal(BlockEditRejectionCodes.UnknownBlock);

        var ruleId = model.GetProperty("rules")[0].GetProperty("id").GetString();
        var onRule = await harness.RequestAsync<JsonElement>("rego/applyBlockEdit", Edit(BlockEditOp.SetOperand, 7, target: ruleId,
            payload: """{ "slot": "left", "operand": { "kind": "ref", "text": "input.x" } }"""));
        onRule.GetProperty("code").GetString().Should().Be(BlockEditRejectionCodes.InvalidPayload);
        rejections.Should().Equal(BlockEditRejectionCodes.UnknownBlock, BlockEditRejectionCodes.InvalidPayload);

        var act = () => harness.RequestAsync<JsonElement>("rego/applyBlockEdit", Edit(BlockEditOp.Delete, 6, target: "b999"));
        (await act.Should().ThrowAsync<RemoteRpcException>()).Which.ErrorCode.Should().Be((JsonRpcErrorCode)LspErrorCodes.ContentModified);
    }

    private static ParserOptions Options => new(RegoVersion.V2);

    private static DocumentState Open(string text, int version = 1) => DocumentState.Create(Uri, version, text, Options);

    private static ModuleModel Model(DocumentState document) => new BlockProjector().Project(document).Model;

    private static DocumentState Remember(DocumentState state)
    {
        var projection = new BlockProjector().Project(state);
        return state with { IdMap = projection.IdMap, LastGoodRules = projection.LastGoodRules };
    }

    private static BlockEdit Edit(BlockEditOp op, int version, string? target = null, string? parent = null, int? index = null, string payload = "{}") =>
        new(Uri, version, op, target, parent, index, JsonDocument.Parse(payload).RootElement.Clone());

    private static BlockEditResult Plan(DocumentState document, BlockEditOp op, string? target = null, string? parent = null, int? index = null, string payload = "{}") =>
        new BlockEditPlanner(builtins: BuiltinCatalog.Opa_1_23_0).Plan(document, Edit(op, document.Version, target, parent, index, payload));

    private static string Code(BlockEditResult result) => result.Should().BeOfType<RejectedBlockEdit>().Which.Code;

    private static string Apply(DocumentState document, BlockEditResult result)
    {
        var text = document.SourceText;
        int Offset(Position p) => text.GetOffset(new LinePosition(p.Line, p.Character));
        return text.WithChanges(result.Should().BeOfType<AppliedBlockEdit>((result as RejectedBlockEdit)?.Reason).Which.Edits
            .Select(e => new TextChange(TextSpan.FromBounds(Offset(e.Range.Start), Offset(e.Range.End)), e.NewText))).ToString();
    }

    private static Rego.LanguageServer.Protocol.Range Range(int startLine, int startCharacter, int endLine, int endCharacter) =>
        new(new Position(startLine, startCharacter), new Position(endLine, endCharacter));
}
