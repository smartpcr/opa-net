// -----------------------------------------------------------------------
// <copyright file="SafetyStageTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Compiler.Tests;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Pipeline;

/// <summary>
/// Stage 3.2: <c>RewriteRuleHeadRefs</c>, <c>RewriteLocalVars</c> and the safety stages. Expected messages, rows and
/// rewritten bodies are those OPA v1.23.0's compiler produces for the same modules (upstream prints <c>eq</c> infix).
/// </summary>
[TestClass]
public sealed class SafetyStageTests
{
    private static CompilerPipeline Pipeline => CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0);

    [TestMethod]
    public void UnboundVarInComparison_RaisesOneUnsafeVarError()
    {
        var result = Pipeline.Compile(PipelineTestModules.Parse("package x\n\np if { x > 1 }\n"));

        var error = result.Errors.Should().ContainSingle().Subject;
        error.Code.Should().Be(DiagnosticCodes.UnsafeVarError);
        error.Message.Should().Be("var x is unsafe");
        error.Location!.Row.Should().Be(3);
        result.ExecutedStages[^1].Should().Be("CheckSafetyRuleBodies");
    }

    [TestMethod]
    [DataRow("package x\n\nf(a) := b if { a > 1 }\n", "var b is unsafe")]
    [DataRow("package x\n\nq contains y if { true }\n", "var y is unsafe")]
    public void UnboundHeadVar_IsReportedByCheckSafetyRuleHeads(string source, string message)
    {
        var result = Pipeline.Compile(PipelineTestModules.Parse(source));

        var error = result.Errors.Should().ContainSingle().Subject;
        error.Code.Should().Be(DiagnosticCodes.UnsafeVarError);
        error.Message.Should().Be(message);
        error.Location!.Row.Should().Be(3);
        result.ExecutedStages[^1].Should().Be("CheckSafetyRuleHeads");
    }

    [TestMethod]
    public void RulesSharingARow_GetTheRuleScopeSuffix()
    {
        var result = Pipeline.Compile(PipelineTestModules.Parse("package x\n\na if { x }\nb if { y }\n"));

        result.Errors.Select(e => (e.Message, e.Location!.Row)).Should().Equal(("var x is unsafe", 3), ("var y is unsafe", 4));
    }

    [TestMethod]
    public void UnsafeWithValue_IsReported()
    {
        var result = Pipeline.Compile(PipelineTestModules.Parse("package x\n\np if { input.a with input as z }\n"));

        result.Errors.Select(e => e.Message).Should().Equal("var z is unsafe");
    }

    [TestMethod]
    public void UseBeforeAssignment_IsReferencedAbove()
    {
        var result = Pipeline.Compile(PipelineTestModules.Parse("package x\n\nr if { not z; z := 1 }\n"));

        var error = result.Errors.Should().ContainSingle().Subject;
        error.Code.Should().Be(DiagnosticCodes.CompileError);
        error.Message.Should().Be("var z referenced above");
        error.Location!.Row.Should().Be(3);
    }

    [TestMethod]
    [DataRow("package x\n\np if { x := 1; x == 1 }\n", "eq(__local0__, 1); equal(__local0__, 1)")]
    [DataRow("package x\n\np if { __local0__ = 1; x := 2; x == __local0__ }\n", "eq(__local0__, 1); eq(__local1__, 2); equal(__local1__, __local0__)")]
    [DataRow("package x\n\np if { x := input.a; not x == 1 }\n", "eq(__local0__, input.a); not equal(__local0__, 1)")]
    [DataRow("package x\n\np if { count(input.xs, n); n > 1 }\n", "count(input.xs, n); gt(n, 1)")]
    public void LocalVars_AreRewrittenToFreshGeneratedNames(string source, string body)
    {
        var result = Pipeline.StopAfter("RewriteLocalVars").Compile(PipelineTestModules.Parse(source));

        result.Errors.Should().BeEmpty();
        FormatBody(result, "p").Should().Be(body);
    }

    [TestMethod]
    public void Assignment_MarksTheRewrittenEqualityAndRecordsTheOriginalName()
    {
        var result = Pipeline.StopAfter("RewriteLocalVars").Compile(PipelineTestModules.Parse("package x\n\np if { x := 1; x == 1 }\n"));

        result.Errors.Should().BeEmpty();
        var first = result.Modules["m0.rego"].Rules.Single().Body.Exprs[0];
        first.FromAssignment.Should().BeTrue();
        result.RewrittenVars.Should().Contain("__local0__", "x");
    }

    [TestMethod]
    public void NonScalarHeadRefElement_IsBoundInTheBody()
    {
        var result = Pipeline.Compile(PipelineTestModules.Parse("package x\n\np[input.a] := 1\n"));

        result.Errors.Should().BeEmpty();
        var rule = result.Modules["m0.rego"].Rules.Single();
        RegoText.Format(rule.Head.Reference).Should().Be("p[__local0__]");
        FormatBody(result, "p").Should().Be("eq(__local0__, input.a)");
    }

    [TestMethod]
    public void HeadRefRewrite_IsReorderedAfterTheVarsItUses()
    {
        var result = Pipeline.Compile(PipelineTestModules.Parse("package x\n\np[[1, x]] := 1 if { x := 2 }\n"));

        result.Errors.Should().BeEmpty();
        RegoText.Format(result.Modules["m0.rego"].Rules.Single().Head.Reference).Should().Be("p[__local0__]");
        FormatBody(result, "p").Should().Be("eq(__local1__, 2); eq(__local0__, [1, __local1__])");
    }

    // Upstream also keeps the outer q a var: the every body's `q := x` is a declaration of the rule, so the
    // later `q == 1` is not resolved to data.x.q and is reported unsafe.
    [TestMethod]
    public void AssignmentInsideEvery_ShadowsThePackageRuleForTheWholeBody_AsUpstream()
    {
        var source = "package x\n\nq := 1\np if { every x in [1] { q := x }; q == 1 }\n";

        var resolved = Pipeline.StopAfter("ResolveRefs").Compile(PipelineTestModules.Parse(source));
        var p = resolved.Modules["m0.rego"].Rules.Single(r => r.Head.Name == "p");
        RegoText.FormatExpr(p.Body.Exprs[1]).Should().Be("equal(q, 1)");

        var result = Pipeline.Compile(PipelineTestModules.Parse(source));
        result.Errors.Select(e => (e.Code, e.Message, e.Location!.Row)).Should().Equal((DiagnosticCodes.UnsafeVarError, "var q is unsafe", 4));
    }

    [TestMethod]
    [DataRow("package x\n\np if { [a, b] = [1, c]; c = 2; b > a }\n", "eq(c, 2); eq([a, b], [1, c]); gt(b, a)")]
    [DataRow("package x\n\np if { a = b; b = 1 }\n", "eq(b, 1); eq(a, b)")]
    [DataRow("package x\n\np if { some y in input.xs; y > 1 }\n", "eq(__local2__, input.xs[__local1__]); gt(__local2__, 1)")]
    public void Body_IsReorderedSoVarsAreBoundBeforeUse(string source, string body)
    {
        var result = Pipeline.Compile(PipelineTestModules.Parse(source));

        result.Errors.Should().BeEmpty();
        FormatBody(result, "p").Should().Be(body);
    }

    [TestMethod]
    public void HeadComprehension_IsLiftedIntoTheBody()
    {
        var result = Pipeline.Compile(PipelineTestModules.Parse("package x\n\np := {k: v | some k; v := input.m[k]}\n"));

        result.Errors.Should().BeEmpty();
        RegoText.Format(result.Modules["m0.rego"].Rules.Single().Head.Value!).Should().Be("__local2__");
        FormatBody(result, "p").Should().Be("eq(__local2__, {__local0__: __local1__ | eq(__local1__, input.m[__local0__])})");
    }

    [TestMethod]
    [DataRow("package x\n\np := [y | y := x[_]]\n", new[] { "var _ is unsafe", "var x is unsafe" })]
    [DataRow("package x\n\np if { every v in input.xs { v > k }; k := 1 }\n", new[] { "var k is unsafe" })]
    [DataRow("package x\n\np if { contains > 1 }\n", new[] { "var contains is unsafe (hint: `import future.keywords.contains` to import a future keyword)" })]
    public void UnsafeVarsInClosures_AreReportedWithUpstreamText(string source, string[] messages)
    {
        var result = Pipeline.Compile(PipelineTestModules.Parse(source));

        result.Errors.Select(e => e.Message).Should().Equal(messages);
        result.Errors.Should().OnlyContain(e => e.Code == DiagnosticCodes.UnsafeVarError && e.Location!.Row == 3);
    }

    private static string FormatBody(CompileResult result, string rule) =>
        string.Join("; ", result.Modules["m0.rego"].Rules.Single(r => r.Head.Name == rule).Body.Exprs.Select(RegoText.FormatExpr));
}
