// -----------------------------------------------------------------------
// <copyright file="ExprTermsStageTests.cs" company="Microsoft Corp.">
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
/// Stage 3.2: <c>RewriteExprTerms</c>, <c>RewriteWithValues</c>, <c>RewriteEquals</c> and <c>RewriteDynamicTerms</c>.
/// Every expected body, message and row is what OPA v1.23.0 produces after the same stage (upstream prints
/// <c>eq</c> infix and wildcards as <c>_</c>).
/// </summary>
[TestClass]
public sealed class ExprTermsStageTests
{
    private static CompilerPipeline Pipeline => CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0);

    [TestMethod]
    [DataRow("p if { count([1, 2]) > abs(-1) }\n", "count([1, 2], __local0__); abs(-1, __local1__); gt(__local0__, __local1__)")]
    [DataRow("p if { every v in [1, count(input.xs)] { v > 0 } }\n", "count(input.xs, __local3__); eq(__local2__, [1, __local3__]); every __local0__, __local1__ in __local2__ { gt(__local1__, 0) }")]
    [DataRow("p if { [1, 2][0] == 1 }\n", "eq(__local0__, [1, 2]); equal(__local0__[0], 1)")]
    [DataRow("p if { x := {upper(\"a\"): count([1])}; x }\n", "upper(\"a\", __local1__); count([1], __local2__); eq(__local0__, {__local1__: __local2__}); __local0__")]
    [DataRow("p if { input.a == 1 with input as {\"a\": count([1])} }\n", "count([1], __local0__); equal(input.a, 1) with input as {\"a\": __local0__}")]
    public void RewriteExprTerms_LowersNestedCallsInEvaluationOrder(string rules, string body)
    {
        var result = StopAfter("RewriteExprTerms", rules);

        result.Errors.Should().BeEmpty();
        FormatBody(Rule(result, "p")).Should().Be(body);
    }

    [TestMethod]
    public void RewriteExprTerms_MovesHeadCallsIntoTheBody()
    {
        var result = StopAfter("RewriteExprTerms", "f(x) := upper(x)\np contains lower(input.y) if { true }\n");

        result.Errors.Should().BeEmpty();
        var f = Rule(result, "f");
        (RegoText.Format(f.Head.Args[0].Value), RegoText.Format(f.Head.Value!.Value), FormatBody(f))
            .Should().Be(("__local0__", "__local1__", "upper(__local0__, __local1__)"));
        var p = Rule(result, "p");
        (RegoText.Format(p.Head.Key!.Value), FormatBody(p)).Should().Be(("__local2__", "lower(input.y, __local2__)"));
    }

    [TestMethod]
    public void RewriteExprTerms_LowersCallsInsideHeadComprehensions()
    {
        var result = StopAfter("RewriteExprTerms", "p := [y | some y in input.xs; y > count([1])]\n");

        result.Errors.Should().BeEmpty();
        var p = Rule(result, "p");
        (RegoText.Format(p.Head.Value!.Value), FormatBody(p)).Should().Be(
            ("[__local2__ | eq(__local2__, input.xs[__local1__]); count([1], __local3__); gt(__local2__, __local3__)]", "true"));
    }

    [TestMethod]
    [DataRow("q := input.a\np if { q with input.a as data.x.r }\nr := 1\n", "eq(__local1__, data.x.r); data.x.q with input.a as __local1__")]
    [DataRow("q := input.a\np if { q with input as [x | x := 1] }\n", "eq(__local2__, [__local0__ | eq(__local0__, 1)]); data.x.q with input as __local2__")]
    [DataRow("f(x) := x\ng(x) := 1\np if { f(1) with f as g }\n", "data.x.f(1) with data.x.f as data.x.g")]
    [DataRow("p if { count([1]) with count as 2 }\n", "count([1]) with count as 2")]
    [DataRow("f(x) := x\np if { count([1]) with count as f }\n", "count([1]) with count as data.x.f")]
    [DataRow("p if { count([1]) with count as upper }\n", "count([1]) with count as upper")]
    public void RewriteWithValues_BindsValuesThatNeedEvaluation(string rules, string body)
    {
        var result = StopAfter("RewriteWithValues", rules);

        result.Errors.Should().BeEmpty();
        FormatBody(Rule(result, "p")).Should().Be(body);
    }

    [TestMethod]
    [DataRow("q := 1\np if { true with data.x.q.r as 2 }\n", "rego_compile_error", 4, "with keyword cannot partially replace virtual document(s)")]
    [DataRow("p if { true with foo as 1 }\n", "rego_type_error", 3, "with keyword target must reference existing input, data, or a function")]
    [DataRow("p if { true with print as 1 }\n", "rego_compile_error", 3, "with keyword replacing built-in function: target must not be a void function")]
    [DataRow("p if { true with eq as 1 }\n", "rego_compile_error", 3, "with keyword replacing built-in function: replacement of \"eq\" invalid")]
    [DataRow("p if { true with internal.print as 1 }\n", "rego_compile_error", 3, "with keyword replacing built-in function: replacement of internal function \"internal.print\" invalid")]
    [DataRow("p if { 1 with walk as 1 }\n", "rego_compile_error", 3, "with keyword replacing built-in function: target must not be a relation")]
    public void RewriteWithValues_RejectsInvalidTargets(string rules, string code, int row, string message)
    {
        var result = Pipeline.Compile(Parse(rules));

        var error = result.Errors.Should().ContainSingle().Subject;
        (error.Code, error.Location!.Row, error.Message).Should().Be((code, row, message));
        result.ExecutedStages[^1].Should().Be("RewriteWithValues");
    }

    [TestMethod]
    [DataRow("p if { count(input.a) > input.b }\n", "eq(__local1__, input.a); count(__local1__, __local0__); eq(__local2__, input.b); gt(__local0__, __local2__)")]
    [DataRow("p if { input.a[input.b] == 1 }\n", "eq(__local0__, input.b); eq(input.a[__local0__], 1)")]
    [DataRow("p if { x := input.a; x[input.b] }\n", "eq(__local0__, input.a); eq(__local1__, input.b); __local0__[__local1__]")]
    [DataRow("p if { count([x | x := input.a[_]]) > 0 }\n", "eq(__local2__, [__local0__ | eq(__local0__, input.a[$0])]); count(__local2__, __local1__); gt(__local1__, 0)")]
    [DataRow("p if { every v in input.xs { v > input.min } }\n", "eq(__local2__, input.xs); every __local0__, __local1__ in __local2__ { eq(__local3__, input.min); gt(__local1__, __local3__) }")]
    [DataRow("p if { not input.a == 1 }\n", "not eq(input.a, 1)")]
    [DataRow("p if { x := 1; x == 1 }\n", "eq(__local0__, 1); eq(__local0__, 1)")]
    public void RewriteDynamicTermsAndEquals_BindOperandsBeforeUse(string rules, string body)
    {
        var result = StopAfter("RewriteDynamicTerms", rules);

        result.Errors.Should().BeEmpty();
        FormatBody(Rule(result, "p")).Should().Be(body);
    }

    [TestMethod]
    public void RequiredCapabilities_IncludeEqualAndGeneratedUnifications()
    {
        var required = Pipeline.Compile(Parse("p := concat(\",\", [\"a\"])\nq if { p == \"a\"; input.x[_] == 1 }\n")).RequiredCapabilities!;

        required.Builtins.Should().Equal("concat", "eq", "equal");
    }

    [TestMethod]
    public void QueryCompiler_LowersExpressionsWithValuesAndDynamicTerms()
    {
        var result = CompileQuery("y := count(input.a) + 1; y with input as {\"a\": [data.x.p]}");

        result.Errors.Should().BeEmpty();
        string.Join("; ", result.Query!.Exprs.Select(RegoText.FormatExpr)).Should().Be(
            "eq(__localq4__, input.a); count(__localq4__, __localq1__); plus(__localq1__, 1, __localq2__); eq(__localq0__, __localq2__); "
            + "eq(__localq5__, data.x.p); eq(__localq3__, {\"a\": [__localq5__]}); __localq0__ with input as __localq3__");
        result.RewrittenVars.Should().Contain("__localq0__", "y");
    }

    [TestMethod]
    public void QueryCompiler_RejectsInvalidWithTargets()
    {
        var error = CompileQuery("true with foo as 1").Errors.Should().ContainSingle().Subject;

        (error.Code, error.Message).Should().Be((DiagnosticCodes.TypeError, "with keyword target must reference existing input, data, or a function"));
    }

    private static IReadOnlyDictionary<string, Module> Parse(string rules) =>
        PipelineTestModules.ParseNamed(("x.rego", "package x\n\n" + rules));

    private static CompileResult StopAfter(string stage, string rules) => Pipeline.StopAfter(stage).Compile(Parse(rules));

    private static Rule Rule(CompileResult result, string name) =>
        result.Modules["x.rego"].Rules.Single(r => RegoText.Format(r.Head.Reference) == name || RegoText.Format(r.Head.Reference) == "data.x." + name);

    private static string FormatBody(Rule rule) => string.Join("; ", rule.Body.Exprs.Select(RegoText.FormatExpr));

    private static QueryCompileResult CompileQuery(string query)
    {
        var policy = Pipeline.Compile(Parse("p := 1\nf(a) := a\n"));
        policy.Errors.Should().BeEmpty();

        // There is no query parser yet; take the parsed body of a rule.
        var body = PipelineTestModules.Parse($"package q\n\nr if {{ {query} }}\n")["m0.rego"].Rules.Single().Body;
        return new QueryCompiler(policy).Compile(body);
    }
}
