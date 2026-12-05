// -----------------------------------------------------------------------
// <copyright file="BlockProjectorTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.LanguageServer.Tests;

using System.Text.Json;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Pipeline;
using OpaNet.Rego.LanguageServer;
using OpaNet.Rego.LanguageServer.Blocks;
using OpaNet.Rego.LanguageServer.Documents;
using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.Rego.Syntax;
using StreamJsonRpc;
using StreamJsonRpc.Protocol;

/// <summary>Block projection (architecture.md 3.6.1-3.6.3) and the <c>rego/blockModel</c> request (4.4.2).</summary>
[TestClass]
public sealed class BlockProjectorTests
{
    private const string Uri = "file:///workspace/blocks.rego";

    [TestMethod]
    public void ConditionTree_ProjectsOrAsAnyAndNotBodyAsExplicitNone()
    {
        var model = Project("package p\n\nallow if input.a == 1 or (input.b == 2 and not { input.c == 3 })\n").Model;

        var body = model.Rules.Should().ContainSingle().Which.Body!;
        body.Kind.Should().Be(GroupKind.All);
        body.ExplicitBody.Should().BeFalse();
        var any = body.Children.Should().ContainSingle().Which.Should().BeOfType<GroupBlock>().Which;
        any.Kind.Should().Be(GroupKind.Any);
        any.Children.Should().HaveCount(2);
        any.Children[0].Should().BeOfType<CompareBlock>().Which.Op.Should().Be("==");
        var all = any.Children[1].Should().BeOfType<GroupBlock>().Which;
        all.Kind.Should().Be(GroupKind.All);
        all.Children.Should().HaveCount(2);
        all.Children[0].Should().BeOfType<CompareBlock>();
        var none = all.Children[1].Should().BeOfType<GroupBlock>().Which;
        none.Kind.Should().Be(GroupKind.None);
        none.ExplicitBody.Should().BeTrue();
        none.Children.Should().ContainSingle().Which.Should().BeOfType<CompareBlock>().Which.Op.Should().Be("==");
    }

    [TestMethod]
    public void BareReference_FallsBackToCode()
    {
        var model = Project("package p\n\nallow if input.a\n").Model;

        var body = model.Rules.Should().ContainSingle().Which.Body!;
        body.Kind.Should().Be(GroupKind.All);
        body.ExplicitBody.Should().BeFalse();
        body.Children.Should().ContainSingle().Which.Should().BeOfType<CodeBlock>().Which.Text.Should().Be("input.a");
    }

    [TestMethod]
    public void Leaves_ProjectAssignIterateAndCallInARuleBody()
    {
        var model = Project("package p\n\nallow if {\n\tx := input.a\n\tsome k in input.b\n\tstartswith(x, \"a\")\n}\n").Model;

        var children = model.Rules.Single().Body!.Children;
        children.Should().HaveCount(3);
        children[0].Should().BeOfType<AssignBlock>().Which.Name.Should().Be("x");
        var iterate = children[1].Should().BeOfType<IterateBlock>().Which;
        iterate.Form.Should().Be(IterateForm.Some);
        iterate.Vars.Should().Equal("k");
        iterate.Domain.Text.Should().Be("input.b");
        var call = children[2].Should().BeOfType<CallBlock>().Which;
        call.Name.Should().Be("startswith");
        call.Args.Select(a => a.Text).Should().Equal("x", "\"a\"");
    }

    [TestMethod]
    public void Slots_ProjectAsEmptyOperandsWithTheirExpectedType()
    {
        var text = "package p\n\nallow if {\n\t\"admin\" == __slot_1__\n\tstartswith(__slot_2__, \"a\")\n}\n";
        var children = Project(text, new BlockProjector(builtins: BuiltinCatalog.Opa_1_23_0)).Model.Rules.Single().Body!.Children;

        var compare = children[0].Should().BeOfType<CompareBlock>().Which;
        compare.Left.Type.Should().Be("string");
        compare.Right.Kind.Should().Be(OperandKind.Empty);
        compare.Right.ExpectedType.Should().Be("string");
        var slot = children[1].Should().BeOfType<CallBlock>().Which.Args[0];
        slot.Kind.Should().Be(OperandKind.Empty);
        slot.ExpectedType.Should().Be("string");
    }

    [TestMethod]
    public void BracedOperands_ProjectAsExplicitBodiesThatAdmitBindings()
    {
        var model = Project("package p\n\nallow if { x := 1; x == 1 } or input.a == 2\n\ndeny if not ({ y := 2; y == 3 } or input.b == 1)\n").Model;

        var any = model.Rules[0].Body!.Children.Should().ContainSingle().Which.Should().BeOfType<GroupBlock>().Which;
        any.Kind.Should().Be(GroupKind.Any);
        var braced = any.Children[0].Should().BeOfType<GroupBlock>().Which;
        braced.Kind.Should().Be(GroupKind.All);
        braced.ExplicitBody.Should().BeTrue();
        braced.Children[0].Should().BeOfType<AssignBlock>().Which.Name.Should().Be("x");
        braced.Children[1].Should().BeOfType<CompareBlock>();
        any.Children[1].Should().BeOfType<CompareBlock>();

        var none = model.Rules[1].Body!.Children.Should().ContainSingle().Which.Should().BeOfType<GroupBlock>().Which;
        none.Kind.Should().Be(GroupKind.None);
        none.ExplicitBody.Should().BeFalse();
        var inner = none.Children.Should().ContainSingle().Which.Should().BeOfType<GroupBlock>().Which;
        inner.Kind.Should().Be(GroupKind.Any);
        var negated = inner.Children[0].Should().BeOfType<GroupBlock>().Which;
        negated.ExplicitBody.Should().BeTrue();
        negated.Children[0].Should().BeOfType<AssignBlock>().Which.Name.Should().Be("y");
    }

    [TestMethod]
    public void Operands_TakeRuleAndUserFunctionTypesFromTheChecker()
    {
        var valid = DocumentState.Create(Uri, 1, "package p\n\nn := 1\n\nf(x) := x + 1\n\nallow if f(1) == n\n", Options);
        var env = CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0)
            .Compile(new Dictionary<string, Rego.Ast.Module> { [Uri] = valid.Module! }).Context.TypeEnv;
        env.Should().NotBeNull();
        var projector = new BlockProjector(env, BuiltinCatalog.Opa_1_23_0);
        var text = "package p\n\nn := 1\n\nf(x) := x + 1\n\nallow if f(1) == n\n\ndeny if f(__slot_1__) == n\n\nlocal if { n := \"s\"; n == \"s\" }\n";
        var rules = projector.Project(DocumentState.Create(Uri, 1, text, Options)).Model.Rules;

        var allow = rules.Single(r => r.Name == "allow").Body!.Children.Single().Should().BeOfType<CompareBlock>().Which;
        allow.Left.Kind.Should().Be(OperandKind.Call);
        allow.Left.Type.Should().Be("number");
        allow.Right.Type.Should().Be("number");
        var call = rules.Single(r => r.Name == "deny").Body!.Children.Single().Should().BeOfType<CompareBlock>().Which.Left;
        call.Type.Should().Be("number");
        var slot = projector.Project(DocumentState.Create(Uri, 1, "package p\n\nn := 1\n\nf(x) := x + 1\n\nok if f(__slot_1__)\n", Options))
            .Model.Rules.Single(r => r.Name == "ok").Body!.Children.Single().Should().BeOfType<CallBlock>().Which.Args.Single();
        slot.Kind.Should().Be(OperandKind.Empty);
        slot.ExpectedType.Should().Be("number");
        var shadowed = rules.Single(r => r.Name == "local").Body!.Children[1].Should().BeOfType<CompareBlock>().Which.Left;
        shadowed.Type.Should().BeNull("a rule-local `n` is not the rule data.p.n");
    }

    [TestMethod]
    public void UserFunctionShadowingABuiltin_TakesItsOwnSignature()
    {
        var valid = DocumentState.Create(Uri, 1, "package p\n\ncount(x) := upper(x)\n\nallow if count(\"a\") == \"A\"\n", Options);
        var compiled = CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0)
            .Compile(new Dictionary<string, Rego.Ast.Module> { [Uri] = valid.Module! });
        compiled.Errors.Should().BeEmpty();
        var projector = new BlockProjector(compiled.Context.TypeEnv, BuiltinCatalog.Opa_1_23_0);

        var allow = projector.Project(valid).Model.Rules.Single(r => r.Name == "allow").Body!.Children.Single()
            .Should().BeOfType<CompareBlock>().Which;
        allow.Left.Type.Should().Be("string", "the module's count is (string) => string, not the builtin");
        allow.Right.ExpectedType.Should().BeNull();
        var slot = projector.Project(DocumentState.Create(Uri, 1, "package p\n\ncount(x) := upper(x)\n\nok if count(__slot_1__)\n", Options))
            .Model.Rules.Single(r => r.Name == "ok").Body!.Children.Single().Should().BeOfType<CallBlock>().Which.Args.Single();
        slot.Kind.Should().Be(OperandKind.Empty);
        slot.ExpectedType.Should().Be("string");
        var builtin = projector.Project(DocumentState.Create(Uri, 1, "package p\n\nok if startswith(__slot_1__, \"a\")\n", Options))
            .Model.Rules.Single().Body!.Children.Single().Should().BeOfType<CallBlock>().Which.Args[0];
        builtin.ExpectedType.Should().Be("string", "names the module does not define still resolve to builtins");
    }

    [TestMethod]
    public void EveryBinding_ShadowsAModuleFunctionOnlyInsideItsBody()
    {
        const string Source = "package p\n\ncount(x) := upper(x)\n\nallow if {\n\tevery count in [\"a\"] { count == \"a\" }\n\tcount(\"a\") == \"A\"\n}\n";
        var valid = DocumentState.Create(Uri, 1, Source, Options);
        var compiled = CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0)
            .Compile(new Dictionary<string, Rego.Ast.Module> { [Uri] = valid.Module! });
        compiled.Errors.Should().BeEmpty();
        var projector = new BlockProjector(compiled.Context.TypeEnv, BuiltinCatalog.Opa_1_23_0);

        var body = projector.Project(valid).Model.Rules.Single(r => r.Name == "allow").Body!.Children;
        body[0].Should().BeOfType<IterateBlock>().Which.Body!.Children.Single().Should().BeOfType<CompareBlock>()
            .Which.Left.Type.Should().BeNull("inside the every body `count` is the bound element, not the function");
        body[1].Should().BeOfType<CompareBlock>().Which.Left.Type.Should().Be("string", "the every binding ends with its body");

        var slotted = Source.Replace("count(\"a\") == \"A\"", "count(__slot_1__)", StringComparison.Ordinal);
        var slot = projector.Project(DocumentState.Create(Uri, 1, slotted, Options)).Model.Rules.Single(r => r.Name == "allow").Body!
            .Children[1].Should().BeOfType<CallBlock>().Which.Args.Single();
        slot.ExpectedType.Should().Be("string");
    }

    [TestMethod]
    public void BrokenRule_ServesItsLastGoodProjectionReadOnly()
    {
        var v1 = DocumentState.Create(Uri, 1, "package p\n\nallow if input.a == 1\n\ndeny if { input.b == 2 }\n", Options);
        var first = Remember(v1, new BlockProjector().Project(v1));

        var v2 = first.WithChanges(2, [new TextDocumentContentChangeEvent(Range(4, 20, 4, 22), string.Empty)]);
        v2.SourceText.ToString().Should().Contain("deny if { input.b == }");
        var model = new BlockProjector().Project(v2).Model;

        var lastGood = first.LastGoodRules[BlockProjector.RuleKey("deny", 0)];
        model.StaleScope.Should().Be(StaleScope.Rules);
        model.StaleRuleIds.Should().Equal(lastGood.Id);
        model.Rules[1].Should().BeEquivalentTo(lastGood with { ReadOnly = true }, o => o.RespectingRuntimeTypes());
        model.Rules[0].ReadOnly.Should().BeFalse();
        model.Rules[0].Body!.Children.Should().ContainSingle().Which.Should().BeOfType<CompareBlock>();
    }

    [TestMethod]
    public void BrokenRuleWithoutHistory_IsAReadOnlyCodeRule()
    {
        var model = Project("package p\n\ndeny if { input.b == }\n").Model;

        var rule = model.Rules.Should().ContainSingle().Which;
        rule.Kind.Should().Be(RuleKind.Code);
        rule.ReadOnly.Should().BeTrue();
        rule.Text.Should().Be("deny if { input.b == }");
        model.StaleScope.Should().Be(StaleScope.None);
    }

    [TestMethod]
    public void BrokenPackage_MakesTheWholeModuleStale()
    {
        var model = Project("package\n\nallow if input.a == 1\n\ndeny if input.b == 2\n").Model;

        model.StaleScope.Should().Be(StaleScope.Module);
        model.Rules.Should().NotBeEmpty();
        model.StaleRuleIds.Should().BeEquivalentTo(model.Rules.Select(r => r.Id));
        model.Rules.Should().OnlyContain(r => r.ReadOnly);
    }

    [TestMethod]
    public void EditingOneRule_KeepsEveryIdOfTheOtherRule()
    {
        var v1 = DocumentState.Create(Uri, 1, "package p\n\nallow if {\n\tinput.a == 1\n\tnot input.b\n}\n\ndeny if input.c == 2\n", Options);
        var p1 = new BlockProjector().Project(v1);
        var v2 = Remember(v1, p1).WithChanges(2, [new TextDocumentContentChangeEvent(Range(7, 19, 7, 20), "3 or input.d")]);
        var p2 = new BlockProjector().Project(v2);

        v2.SourceText.ToString().Should().Contain("deny if input.c == 3 or input.d");
        BlockIdAllocator.IdsOf(p2.Model.Rules[0]).Should().Equal(BlockIdAllocator.IdsOf(p1.Model.Rules[0]));
        p2.Model.Rules[1].Id.Should().Be(p1.Model.Rules[1].Id);
        BlockIdAllocator.IdsOf(p2.Model.Rules[1]).Should().OnlyHaveUniqueItems().And.NotIntersectWith(BlockIdAllocator.IdsOf(p2.Model.Rules[0]));
    }

    [TestMethod]
    public void ReorderingAndRespacingConditions_KeepsEachIdWithItsNormalizedText()
    {
        var v1 = DocumentState.Create(Uri, 1, "package p\n\nallow if {\n\tinput.a == 1\n\tinput.b == 2\n}\n", Options);
        var p1 = new BlockProjector().Project(v1);

        // A full-text replacement reparses everything and the new spacing changes every green node, so rule (1)
        // cannot match; the swapped conditions can only keep their ids through rule (2).
        var v2 = Remember(v1, p1).WithChanges(2, [new TextDocumentContentChangeEvent(null, "package p\n\nallow if {\n\tinput.b==2\n\tinput.a  ==  1\n}\n")]);
        var p2 = new BlockProjector().Project(v2);

        var before = p1.Model.Rules.Single();
        var after = p2.Model.Rules.Single();
        after.Id.Should().Be(before.Id);
        after.Body!.Id.Should().Be(before.Body!.Id);
        after.Body.Children[0].Id.Should().Be(before.Body.Children[1].Id, "input.b==2 normalizes to the old input.b == 2");
        after.Body.Children[1].Id.Should().Be(before.Body.Children[0].Id, "input.a  ==  1 normalizes to the old input.a == 1");
    }

    [TestMethod]
    public void ChangingAnOperand_KeepsTheConditionIdByPosition()
    {
        var v1 = DocumentState.Create(Uri, 1, "package p\n\nallow if {\n\tinput.a == 1\n\tinput.b == 2\n}\n", Options);
        var p1 = new BlockProjector().Project(v1);
        var v2 = Remember(v1, p1).WithChanges(2, [new TextDocumentContentChangeEvent(Range(3, 12, 3, 13), "5")]);
        var p2 = new BlockProjector().Project(v2);

        v2.SourceText.ToString().Should().Contain("input.a == 5");
        var changed = p2.Model.Rules.Single().Body!.Children[0].Should().BeOfType<CompareBlock>().Which;
        changed.Right.Text.Should().Be("5");
        changed.Id.Should().Be(p1.Model.Rules.Single().Body!.Children[0].Id, "neither the green node nor the text matches, only the position");
        BlockIdAllocator.IdsOf(p2.Model.Rules.Single()).Should().Equal(BlockIdAllocator.IdsOf(p1.Model.Rules.Single()));
        p2.IdMap.Counter.Should().Be(p1.IdMap.Counter, "no block needed a fresh id");
    }

    [TestMethod]
    public void RepairingAStaleRule_GivesItBackItsClaimedIds()
    {
        var v1 = DocumentState.Create(Uri, 1, "package p\n\nallow if input.a == 1\n\ndeny if {\n\tinput.b == 2\n\tinput.c == 3\n}\n", Options);
        var p1 = new BlockProjector().Project(v1);
        var v2 = Remember(v1, p1).WithChanges(2, [new TextDocumentContentChangeEvent(Range(6, 12, 6, 13), string.Empty)]);
        var p2 = new BlockProjector().Project(v2);
        p2.Model.StaleScope.Should().Be(StaleScope.Rules);
        p2.Model.StaleRuleIds.Should().Equal(p1.Model.Rules[1].Id);

        var v3 = Remember(v2, p2).WithChanges(3, [new TextDocumentContentChangeEvent(Range(6, 12, 6, 12), "3")]);
        var p3 = new BlockProjector().Project(v3);

        v3.SourceText.ToString().Should().Be(v1.SourceText.ToString());
        p3.Model.StaleScope.Should().Be(StaleScope.None);
        p3.Model.Rules[1].ReadOnly.Should().BeFalse();
        BlockIdAllocator.IdsOf(p3.Model.Rules[1]).Should().Equal(BlockIdAllocator.IdsOf(p1.Model.Rules[1]));
        BlockIdAllocator.IdsOf(p3.Model.Rules[0]).Should().Equal(BlockIdAllocator.IdsOf(p1.Model.Rules[0]));
    }

    [TestMethod]
    public async Task BlockModelRequests_PersistIdsAndLastGoodRulesBetweenCalls()
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync();
        await harness.OpenAsync(Uri, "package p\n\nallow if input.a == 1\n\ndeny if input.b == 2\n");
        var request = new BlockModelParams(new TextDocumentIdentifier(Uri));
        var first = await harness.RequestAsync<JsonElement>("rego/blockModel", request);
        var allowId = first.GetProperty("rules")[0].GetProperty("id").GetString();
        var denyId = first.GetProperty("rules")[1].GetProperty("id").GetString();

        // A fresh allocator would number the swapped rules by position; the stored IdMap keeps each id with its text.
        await harness.ChangeAsync(Uri, 2, new TextDocumentContentChangeEvent(null, "package p\n\ndeny if input.b == 2\n\nallow if input.a == 1\n"));
        var second = await harness.RequestAsync<JsonElement>("rego/blockModel", request);
        var rules = second.GetProperty("rules");
        rules[0].GetProperty("name").GetString().Should().Be("deny");
        rules[0].GetProperty("id").GetString().Should().Be(denyId);
        rules[1].GetProperty("name").GetString().Should().Be("allow");
        rules[1].GetProperty("id").GetString().Should().Be(allowId);

        // The stored LastGoodRules serve the broken allow rule from the second call's projection.
        await harness.ChangeAsync(Uri, 3, new TextDocumentContentChangeEvent(Range(4, 20, 4, 21), string.Empty));
        var third = await harness.RequestAsync<JsonElement>("rego/blockModel", request);
        third.GetProperty("staleScope").GetString().Should().Be("rules");
        third.GetProperty("staleRuleIds").EnumerateArray().Select(e => e.GetString()).Should().Equal(allowId);
        var stale = third.GetProperty("rules")[1];
        stale.GetProperty("id").GetString().Should().Be(allowId);
        stale.GetProperty("readOnly").GetBoolean().Should().BeTrue();
        stale.GetProperty("body").GetProperty("children")[0].GetProperty("kind").GetString().Should().Be("compare");
    }

    [TestMethod]
    public async Task BlockModelRequest_ReturnsTheModelAndRejectsUnknownDocuments()
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync();
        await harness.OpenAsync(Uri, "package p\n\nallow if input.a == 1\n");

        var request = new BlockModelParams(new TextDocumentIdentifier(Uri));
        var model = await harness.Client.InvokeWithParameterObjectAsync<JsonElement>("rego/blockModel", request);
        model.GetProperty("uri").GetString().Should().Be(Uri);
        model.GetProperty("package").GetString().Should().Be("p");
        model.GetProperty("staleScope").GetString().Should().Be("none");
        var rule = model.GetProperty("rules").EnumerateArray().Should().ContainSingle().Which;
        rule.GetProperty("name").GetString().Should().Be("allow");
        rule.GetProperty("body").GetProperty("children")[0].GetProperty("kind").GetString().Should().Be("compare");
        var again = await harness.Client.InvokeWithParameterObjectAsync<JsonElement>("rego/blockModel", request);
        again.GetProperty("rules")[0].GetProperty("id").GetString().Should().Be(rule.GetProperty("id").GetString());

        var act = () => harness.Client.InvokeWithParameterObjectAsync<JsonElement>("rego/blockModel", new BlockModelParams(new TextDocumentIdentifier("file:///nope.rego")));
        (await act.Should().ThrowAsync<RemoteRpcException>()).Which.ErrorCode.Should().Be((JsonRpcErrorCode)LspErrorCodes.InvalidParams);
    }

    private static ParserOptions Options => new(RegoVersion.V2);

    private static BlockProjection Project(string text, BlockProjector? projector = null) =>
        (projector ?? new BlockProjector()).Project(DocumentState.Create(Uri, 1, text, Options));

    private static DocumentState Remember(DocumentState state, BlockProjection projection) =>
        state with { IdMap = projection.IdMap, LastGoodRules = projection.LastGoodRules };

    private static Rego.LanguageServer.Protocol.Range Range(int startLine, int startCharacter, int endLine, int endCharacter) =>
        new(new Position(startLine, startCharacter), new Position(endLine, endCharacter));
}
