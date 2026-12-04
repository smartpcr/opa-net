// -----------------------------------------------------------------------
// <copyright file="TemplateStringStageTests.cs" company="Microsoft Corp.">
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
/// Stage 3.2: <c>RewriteTemplateStrings</c> lowering to <c>internal.template_string</c>. Every expected term, body,
/// message and requirement is what OPA v1.23.0 produces after the same stage (upstream prints <c>eq</c> infix).
/// </summary>
[TestClass]
public sealed class TemplateStringStageTests
{
    private const string Stage = "RewriteTemplateStrings";

    private static CompilerPipeline Pipeline => CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0);

    [TestMethod]
    [DataRow("p := $\"hello {input.name}\"\n", "p", "internal.template_string([\"hello \", {__local0__ | eq(__local0__, input.name)}])")]
    [DataRow("p := $\"\"\n", "p", "internal.template_string([\"\"])")]
    [DataRow("q := 1\np := $\"v={q}\"\n", "p", "internal.template_string([\"v=\", {data.x.q}])")]
    [DataRow("q contains 1\np := $\"{q}\"\n", "p", "internal.template_string([{data.x.q}])")]
    [DataRow("p := $\"{z}\"\n", "p", "internal.template_string([{z}])")]
    [DataRow("p := [$\"{v}\" | some v in input.xs]\n", "p", "[internal.template_string([{__local2__}]) | eq(__local2__, input.xs[__local1__])]")]
    [DataRow("f(a) := $\"{a}{input.b}\"\n", "f", "internal.template_string([{__local0__}, {__local1__ | eq(__local1__, input.b)}])")]
    public void TemplateStrings_AreLoweredToInternalTemplateStringCalls(string rules, string rule, string value)
    {
        var result = Pipeline.StopAfter(Stage).Compile(Parse(rules));

        result.Errors.Should().BeEmpty();
        RegoText.Format(Rule(result, rule).Head.Value!.Value).Should().Be(value);
    }

    [TestMethod]
    public void BodyTemplateStrings_SeeBodyOutputsAndCaptureCallsInPartOrder()
    {
        var result = Pipeline.StopAfter(Stage).Compile(Parse("p if {\n  x := 1\n  y := $\"a{x}b{count([1])}c\"\n  y == \"\"\n}\n"));

        result.Errors.Should().BeEmpty();
        string.Join("; ", Rule(result, "p").Body.Exprs.Select(RegoText.FormatExpr)).Should().Be(
            "eq(__local0__, 1); eq(__local1__, internal.template_string([\"a\", {__local0__}, \"b\", {__local2__ | eq(__local2__, count([1]))}, \"c\"])); equal(__local1__, \"\")");
    }

    [TestMethod]
    public void MultiValueHeadKey_UsesTheBodyOutputs()
    {
        var result = Pipeline.StopAfter(Stage).Compile(Parse("p contains $\"x{y}\" if { some y in [1] }\n"));

        result.Errors.Should().BeEmpty();
        var p = Rule(result, "p");
        (RegoText.Format(p.Head.Key!.Value), string.Join("; ", p.Body.Exprs.Select(RegoText.FormatExpr)))
            .Should().Be(("internal.template_string([\"x\", {__local2__}])", "eq(__local2__, [1][__local1__])"));
    }

    [TestMethod]
    [DataRow("p := $\"{walk(input, x)}\"\n", "illegal call to relation built-in 'walk' that may cause multiple outputs")]
    [DataRow("p := $\"{x + 1}\"\n", "var x is undeclared")]
    public void InvalidInterpolations_AreRejected(string rules, string message)
    {
        var result = Pipeline.Compile(Parse(rules));

        var error = result.Errors.Should().ContainSingle().Subject;
        (error.Code, error.Location, error.Message).Should().Be((DiagnosticCodes.CompileError, (Location?)null, message));
        result.ExecutedStages[^1].Should().Be(Stage);
    }

    [TestMethod]
    public void UnsafeInterpolatedVar_IsReportedBySafety()
    {
        var error = Pipeline.Compile(Parse("p := $\"{z}\"\n")).Errors.Should().ContainSingle().Subject;

        (error.Code, error.Location!.Row, error.Message).Should().Be(("rego_unsafe_var_error", 3, "var z is unsafe"));
    }

    [TestMethod]
    public void RequiredCapabilities_IncludeTheTemplateStringBuiltinAndFeature()
    {
        var result = Pipeline.Compile(Parse("p := $\"hello {input.name}\"\n"));

        result.Errors.Should().BeEmpty();
        result.RequiredCapabilities!.Builtins.Should().Equal("eq", "internal.template_string");
        result.RequiredCapabilities.Features.Should().Equal("rego_v1", "template_strings");
    }

    [TestMethod]
    public void QueryCompiler_LowersTemplateStrings()
    {
        var policy = Pipeline.Compile(Parse("p := 1\nf(a) := a\n"));
        var body = PipelineTestModules.Parse("package q\n\nr if { x := 1; y := $\"{x}-{input.a}\" }\n")["m0.rego"].Rules.Single().Body;

        var result = new QueryCompiler(policy).Compile(body);

        result.Errors.Should().BeEmpty();
        string.Join("; ", result.Query!.Exprs.Select(RegoText.FormatExpr)).Should().Be(
            "eq(__localq0__, 1); eq(__localq4__, {__localq2__ | eq(__localq2__, input.a)}); "
            + "internal.template_string([{__localq0__}, \"-\", __localq4__], __localq3__); eq(__localq1__, __localq3__)");
    }

    private static IReadOnlyDictionary<string, Module> Parse(string rules) =>
        PipelineTestModules.ParseNamed(new ParserOptions(RegoVersion.V1), ("x.rego", "package x\n\n" + rules));

    private static Rule Rule(CompileResult result, string name) =>
        result.Modules["x.rego"].Rules.Single(r => RegoText.Format(r.Head.Reference) == name);
}
