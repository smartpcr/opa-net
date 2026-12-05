// -----------------------------------------------------------------------
// <copyright file="ValidationStageTests.cs" company="Microsoft Corp.">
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
using OpaNet.Rego.Syntax;

/// <summary>
/// Stage 3.2: <c>CheckRuleConflicts</c>, <c>CheckUndefinedFuncs</c>, <c>CheckVoidCalls</c>, <c>RewritePrintCalls</c>,
/// <c>BuildRequiredCapabilities</c> and the query compiler. Every expected message, row, rewritten body and
/// requirement is what OPA v1.23.0 produces for the same input (upstream prints <c>eq</c> infix).
/// </summary>
[TestClass]
public sealed class ValidationStageTests
{
    private static CompilerPipeline Pipeline => CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0);

    [TestMethod]
    [DataRow("p := 1\np contains 2\n", 3, "conflicting rules data.x.p found")]
    [DataRow("f(x) := 1\nf(x, y) := 2\n", 3, "conflicting rules data.x.f found")]
    [DataRow("p[x] := 1 if x := \"a\"\np[x] contains 2 if x := \"b\"\n", 3, "conflicting rules data.x.p[x] found")]
    [DataRow("p.q := 1\np.q.r := 2\n", 3, "rule data.x.p.q conflicts with:\n  rule data.x.p.q.r at x.rego:4")]
    [DataRow("p.q[x] := 1 if x := \"a\"\np.q.r.s(x) := 2\n", 3, "rule data.x.p.q[x] conflicts with:\n  rule data.x.p.q.r.s at x.rego:4")]
    [DataRow("default p := 1\ndefault p := 2\n", 1, "multiple default rules data.x.p found at x.rego:3, x.rego:4")]
    public void ConflictingRules_AreRejected(string rules, int row, string message)
    {
        var result = Compile(rules);

        AssertSingleError(result, DiagnosticCodes.TypeError, row, message);
        result.ExecutedStages[^1].Should().Be("CheckRuleConflicts");
    }

    [TestMethod]
    public void PackageInsideRuleExtent_ConflictsBothWays()
    {
        var result = Pipeline.Compile(PipelineTestModules.ParseNamed(
            ("m1.rego", "package x\n\np := 1\n"),
            ("m2.rego", "package x.p\n\nq := 1\n")));

        result.Errors.Select(e => (e.Location!.Row, e.Message)).Should().Equal(
            (1, "package x.p conflicts with rule p defined at m1.rego:3"),
            (3, "rule data.x.p conflicts with:\n  rule data.x.p.q at m2.rego:3"));
    }

    [TestMethod]
    [DataRow("p if nonexistent(1)\n", 3, "undefined function nonexistent")]
    [DataRow("p if { x := 1; x(1) }\n", 3, "undefined function x")]
    [DataRow("p if count(1, 2, 3)\n", 3, "count: arity mismatch")]
    [DataRow("f(x) := x\np if f(1, 2, 3)\n", 4, "function data.x.f has arity 1, got 3 arguments")]
    public void BadCalls_AreRejectedByCheckUndefinedFuncs(string rules, int row, string message)
    {
        var result = Compile(rules);

        AssertSingleError(result, DiagnosticCodes.TypeError, row, message);
        result.ExecutedStages[^1].Should().Be("CheckUndefinedFuncs");
    }

    [TestMethod]
    public void FunctionCallWithOutputOperand_IsAccepted()
    {
        Compile("f(x) := 1\np if f(1, 2)\n").Errors.Should().BeEmpty();
    }

    [TestMethod]
    public void VoidCallUsedAsValue_IsRejected()
    {
        var result = Compile("p if { x := print(1); x }\n");

        AssertSingleError(result, DiagnosticCodes.TypeError, 3, "print(1) used as value");
        result.ExecutedStages[^1].Should().Be("CheckVoidCalls");
    }

    [TestMethod]
    [DataRow("p if { x := input.a; print(\"x is\", x) }\n", "eq(__local0__, input.a)")]
    [DataRow("p if { print(1) }\n", "true")]
    public void PrintDisabled_ErasesPrintCalls(string rules, string body)
    {
        var result = Pipeline.StopAfter("RewritePrintCalls").Compile(Parse(rules));

        result.Errors.Should().BeEmpty();
        FormatBody(result).Should().Be(body);
    }

    [TestMethod]
    public void PrintDisabled_ErasesPrintInEveryBody()
    {
        var result = Pipeline.StopAfter("RewritePrintCalls").Compile(Parse("p if { every v in input.xs { print(v, z) } }\n"));

        result.Errors.Should().BeEmpty();
        var every = (Every)result.Modules["x.rego"].Rules.Single().Body.Exprs.Single().Terms;
        every.Body.Exprs.Select(RegoText.FormatExpr).Should().Equal("true");
    }

    [TestMethod]
    [DataRow(
        "p if { x := input.a; print(\"x is\", x) }\n",
        "eq(__local0__, input.a); internal.print([{__local1__ | eq(__local1__, \"x is\")}, {__local2__ | eq(__local2__, __local0__)}])")]
    [DataRow("p if { print(1) }\n", "internal.print([{__local0__ | eq(__local0__, 1)}])")]
    [DataRow(
        "f(a) := b if { print(a, input.c); b := a }\n",
        "internal.print([{__local2__ | eq(__local2__, __local0__)}, {__local3__ | eq(__local3__, input.c)}]); eq(__local1__, __local0__)")]
    public void PrintEnabled_RewritesToInternalPrint(string rules, string body)
    {
        var result = Pipeline.WithPrintStatements(true).StopAfter("RewritePrintCalls").Compile(Parse(rules));

        result.Errors.Should().BeEmpty();
        FormatBody(result).Should().Be(body);
    }

    [TestMethod]
    public void PrintEnabled_InHeadComprehension_CapturesGeneratedVar()
    {
        var result = Pipeline.WithPrintStatements(true).StopAfter("RewritePrintCalls").Compile(Parse("p := [x | x := input.xs[_]; print(x)]\n"));

        result.Errors.Should().BeEmpty();
        // RegoText prints the wildcard as $0 where upstream prints _.
        RegoText.Format(result.Modules["x.rego"].Rules.Single().Head.Value!)
            .Should().Be("[__local0__ | eq(__local0__, input.xs[$0]); internal.print([{__local1__ | eq(__local1__, __local0__)}])]");
    }

    [TestMethod]
    [DataRow("p if { print(y) }\n")]
    [DataRow("p if { every v in input.xs { print(v, y) } }\n")]
    public void PrintEnabled_UndeclaredOperand_IsRejected(string rules)
    {
        var result = Pipeline.WithPrintStatements(true).Compile(Parse(rules));

        AssertSingleError(result, DiagnosticCodes.CompileError, 3, "var y is undeclared");
    }

    [TestMethod]
    [DataRow("p if { x := input.a; x > 1; count([1]) > 0; print(x) }\n", new[] { "assign", "count", "eq", "gt", "print" })]
    [DataRow("p if { count([1, 2]) > 1 }\n", new[] { "count", "gt" })]
    [DataRow("f(a) := b if { b := a }\n", new[] { "assign", "eq" })]
    [DataRow("p := 1\n", new string[0])]
    public void RequiredCapabilities_ListBuiltinsAndFeatures(string rules, string[] builtins)
    {
        var v1 = Pipeline.Compile(PipelineTestModules.ParseNamed(new ParserOptions(RegoVersion.V1), ("x.rego", "package x\n\n" + rules))).RequiredCapabilities!;
        var v2 = Compile(rules).RequiredCapabilities!;

        v1.Builtins.Should().Equal(builtins);
        v1.Features.Should().Equal("rego_v1");
        v1.FutureKeywords.Should().BeEmpty();
        v2.Builtins.Should().Equal(builtins);
        v2.Features.Should().Equal("rego_v2");
    }

    [TestMethod]
    public void RequiredCapabilities_IncludeImportedFutureKeywords()
    {
        var required = Pipeline.Compile(PipelineTestModules.ParseNamed(
            new ParserOptions(RegoVersion.V1),
            ("x.rego", "package x\n\nimport future.keywords.not\n\np if { startswith(input.s, \"a\") }\n"))).RequiredCapabilities!;

        required.Builtins.Should().Equal("eq", "startswith");
        required.FutureKeywords.Should().Equal("not");
    }

    [TestMethod]
    public void QueryCompiler_RewritesLocalsAgainstPolicy()
    {
        var result = CompileQuery("x := data.x.p; x > 0");

        result.Errors.Should().BeEmpty();
        string.Join("; ", result.Query!.Exprs.Select(RegoText.FormatExpr)).Should().Be("eq(__localq0__, data.x.p); gt(__localq0__, 0)");
        result.RewrittenVars.Should().Equal(new Dictionary<string, string> { ["__localq0__"] = "x" });
    }

    [TestMethod]
    public void QueryCompiler_ErasesPrintAndRewritesComprehensions()
    {
        var result = CompileQuery("x := [y | y := input.a[_]]; print(x)");

        result.Errors.Should().BeEmpty();
        // RegoText prints the wildcard as $0 where upstream prints _.
        string.Join("; ", result.Query!.Exprs.Select(RegoText.FormatExpr)).Should().Be("eq(__localq1__, [__localq0__ | eq(__localq0__, input.a[$0])])");
        result.RewrittenVars.Should().Contain("__localq1__", "x").And.Contain("__localq0__", "y");
    }

    [TestMethod]
    [DataRow("y > 1", "rego_unsafe_var_error", "var y is unsafe")]
    [DataRow("nonexistent(1)", "rego_type_error", "undefined function nonexistent")]
    [DataRow("data.x.f(1, 2, 3)", "rego_type_error", "data.x.f: arity mismatch")]
    [DataRow("z := print(1)", "rego_type_error", "print(1) used as value")]
    public void QueryCompiler_ReportsUpstreamDiagnostics(string query, string code, string message)
    {
        var result = CompileQuery(query);

        result.Query.Should().BeNull();
        var error = result.Errors.Should().ContainSingle().Subject;
        (error.Code, error.Message).Should().Be((code, message));
    }

    [TestMethod]
    public void QueryCompiler_EmptyQuery_IsRejected()
    {
        var result = new QueryCompiler(Compile("p := 1\n")).Compile(new Body([]));

        result.Errors.Select(e => e.Message).Should().Equal("empty query cannot be compiled");
    }

    private static IReadOnlyDictionary<string, Module> Parse(string rules) =>
        PipelineTestModules.ParseNamed(("x.rego", "package x\n\n" + rules));

    private static CompileResult Compile(string rules) => Pipeline.Compile(Parse(rules));

    private static QueryCompileResult CompileQuery(string query)
    {
        var policy = Compile("p := 1\nf(a) := a\n");
        policy.Errors.Should().BeEmpty();

        // There is no query parser yet; take the parsed body of a rule.
        var body = PipelineTestModules.Parse($"package q\n\nr if {{ {query} }}\n")["m0.rego"].Rules.Single().Body;
        return new QueryCompiler(policy).Compile(body);
    }

    private static string FormatBody(CompileResult result) =>
        string.Join("; ", result.Modules["x.rego"].Rules.Single().Body.Exprs.Select(RegoText.FormatExpr));

    private static void AssertSingleError(CompileResult result, string code, int row, string message)
    {
        var error = result.Errors.Should().ContainSingle().Subject;
        (error.Code, error.Location!.Row, error.Message).Should().Be((code, row, message));
    }
}
