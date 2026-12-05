// -----------------------------------------------------------------------
// <copyright file="TypeCheckerTests.cs" company="Microsoft Corp.">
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
using OpaNet.Rego.Compiler.Types;

/// <summary>
/// Stage 3.3: the <c>CheckTypes</c> stage (port of <c>v1/ast/check.go</c>). Every expected message and detail line is
/// what OPA v1.23.0 reports for the same module.
/// </summary>
[TestClass]
public sealed class TypeCheckerTests
{
    private static CompilerPipeline Pipeline => CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0);

    [TestMethod]
    [DataRow("all[0] := [2]\nlevel := 1\np := y if y := all[level - 1][_]\n")]
    [DataRow("p contains y if {\n\tx = 1\n\tdata.x.q[x] = y\n}\nq[k] := v if {\n\tx = {1: 3, 2: 1}\n\tx[k] = v\n}\n")]
    [DataRow("p if input.a == 1\n")]
    [DataRow("f(x) := x + 1\np := f(1)\n")]
    [DataRow("p := [x | some x in [1, 2]]\nq := count(p)\n")]
    public void WellTypedModules_Compile(string rules)
    {
        var result = Compile(rules);

        result.Errors.Should().BeEmpty(string.Join("\n", result.Errors));
        result.ExecutedStages.Should().Contain("CheckTypes");
    }

    [TestMethod]
    [DataRow("p if {\n\tx := 1\n\tx = \"a\"\n}\n", 5, "match error", new[] { "left  : number", "right : string" })]
    [DataRow(
        "p if {\n\tx := {\"a\": 1}\n\tx = {\"a\": \"b\"}\n}\n",
        5,
        "match error",
        new[]
        {
            "left  : object<a: number>",
            "right : object<a: string>",
            "hint  : both sides are objects but their types differ, so they can never be equal (see https://www.openpolicyagent.org/docs/errors/rego-type-error/match-error)",
        })]
    [DataRow("p := count(1)\n", 3, "count: invalid argument(s)", new[] { "have: (number, ???)", "want: (collection: any<...>, n: number)" })]
    [DataRow(
        "f(x) := concat(\",\", x)\np := f(1)\n",
        4,
        "data.x.f: invalid argument(s)",
        new[] { "have: (number, ???)", "want: (any<array[string], set[string]>, string)" })]
    [DataRow("p := [x | some x in [1, 2]; x = \"a\"]\n", 3, "match error", new[] { "left  : number", "right : string" })]
    [DataRow(
        "q := {\"a\": 1}\np := q.b\n",
        4,
        "undefined ref: data.x.q.b",
        new[] { "data.x.q.b", "         ^", "         have: \"b\"", "         want (one of): [\"a\"]" })]
    [DataRow(
        "q := {}\np := q.a\n",
        4,
        "undefined ref: data.x.q.a",
        new[] { "data.x.q.a", "         ^", "         have: \"a\"", "         want (one of): []" })]
    [DataRow("q := 1\np := q.b\n", 4, "undefined ref: data.x.q.b", new[] { "data.x.q.b", "^^^^^^^^", "have: number" })]
    [DataRow(
        "q := [1, 2]\np := q[5]\n",
        4,
        "undefined ref: data.x.q[5]",
        new[] { "data.x.q[5]", "         ^", "         index 5 out of bounds for array of length 2" })]
    [DataRow("f(x) := x\np := f\n", 4, "function data.x.f used as reference, not called", new[] { "data.x.f", "^^^^^^^^", "have: (any) => any" })]
    public void IllTypedModules_RaiseUpstreamTypeErrors(string rules, int row, string message, string[] details)
    {
        var result = Compile(rules);

        var error = result.Errors.Should().ContainSingle().Subject;
        (error.Code, error.Location!.Row, error.Message).Should().Be((DiagnosticCodes.TypeError, row, message));
        error.Details.Should().Equal(details);
        result.ExecutedStages.Should().Contain("CheckTypes");
    }

    [TestMethod]
    public void TypeErrorText_AppendsDetailLines_AsUpstreamErrorDoes()
    {
        var error = Compile("p if {\n\tx := 1\n\tx = \"a\"\n}\n").Errors.Single();

        error.ToString().Should().EndWith("rego_type_error: match error\n\tleft  : number\n\tright : string");
    }

    [TestMethod]
    public void BuiltinOutsideCapabilities_IsAnUndefinedFunction()
    {
        // C-12: a builtin the active capabilities leave out is undefined, exactly as `opa check --capabilities` says.
        var capabilities = Capabilities.CreateSupported(Capabilities.Opa_1_23_0.Catalog.Names.Where(n => n != "crypto.sha256"));
        var modules = PipelineTestModules.Parse("package x\n\np := crypto.sha256(\"a\")\n");

        var result = CompilerPipeline.CreateDefault(capabilities).Compile(modules);

        var error = result.Errors.Should().ContainSingle().Subject;
        (error.Code, error.Location!.Row, error.Message).Should().Be((DiagnosticCodes.TypeError, 3, "undefined function crypto.sha256"));
        CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0).Compile(modules).Errors.Should().BeEmpty();
    }

    [TestMethod]
    public void TypeEnv_TypesRulesAndBuiltins()
    {
        var env = Compile("p := {\"a\": [1]}\nq contains \"s\"\n").Context.TypeEnv!;

        Type("data.x.p").Should().Be("object<a: array<number>>");
        Type("data.x.q").Should().Be("set[string]");
        Type("count").Should().Be("(any<string, array[any], object[any: any], set[any]>) => number");
        Type("input.anything").Should().Be("any");

        string Type(string path)
        {
            var parts = path.Split('.');
            List<Term> terms = [new Term(new Var(parts[0])), .. parts.Skip(1).Select(p => new Term(new StringValue(p)))];
            return env.GetByRef(new Ref(terms))!.ToString();
        }
    }

    [TestMethod]
    [DataRow("p if {\n\tnot count(1) > 0\n}\n", 4, "count: invalid argument(s)", new[] { "have: (number, ???)", "want: (collection: any<...>, n: number)" })]
    [DataRow("p if {\n\tx := 1\n\tnot x = \"a\"\n}\n", 5, "match error", new[] { "left  : number", "right : string" })]
    [DataRow(
        "f(x) := x + 1\ng(x) := concat(\"\", x)\np if {\n\tf([\"a\"]) with f as g\n}\n",
        6,
        "data.x.f: arity mismatch",
        new[] { "have: (any<array[string], set[string]>)", "want: (number)" })]
    [DataRow("f(x) := x\nh(x, y) := x\np if {\n\tf(1) with f as h\n}\n", 6, "data.x.f: arity mismatch", new[] { "have: (any, any)", "want: (any)" })]
    [DataRow(
        "p if {\n\tcount([1]) with count as concat\n}\n",
        4,
        "count: arity mismatch",
        new[] { "have: (string, any<array[string], set[string]>)", "want: (collection: any<string, array[any], object[any: any], set[any]>)" })]
    [DataRow("q := 1\np if {\n\tx := q with data.x.q as \"a\"\n\tx = true\n}\n", 6, "match error", new[] { "left  : any<number, string>", "right : boolean" })]
    [DataRow("p if {\n\tcount(1) with input as {}\n}\n", 4, "count: invalid argument(s)", new[] { "have: (number)", "want: (collection: any<...>, n: number)" })]
    public void NestedBodiesAndWithModifiers_RaiseUpstreamTypeErrors(string rules, int row, string message, string[] details) =>
        this.IllTypedModules_RaiseUpstreamTypeErrors(rules, row, message, details);

    [TestMethod]
    [DataRow("p if {\n\tevery x in [1] {\n\t\tcount(1) > 0\n\t}\n}\n")]
    [DataRow("q := 1\nr := q + 1\np if {\n\tx := r with data.x.q as \"a\"\n\tx = \"z\"\n}\n")]
    [DataRow("q := 1\np if {\n\tx := q with data.x.q as \"a\"\n\tx = \"a\"\n}\n")]
    [DataRow("f(x) := x\np if {\n\tf(1) with f as 7\n}\n")]
    public void UpstreamAcceptedBodies_Compile(string rules)
    {
        // As `opa check`: every bodies are not type-checked, and with relaxes replaced documents and their dependents.
        Compile(rules).Errors.Should().BeEmpty();
    }

    [TestMethod]
    public void Query_IsTypeCheckedAgainstTheCompiledPolicy()
    {
        var policy = Compile("q := 1\n");
        var body = PipelineTestModules.Parse("package q\n\nr if { x := data.x.q; x = \"a\" }\n")["m0.rego"].Rules.Single().Body;

        var result = new QueryCompiler(policy).Compile(body);

        var error = result.Errors.Should().ContainSingle().Subject;
        (error.Code, error.Message).Should().Be((DiagnosticCodes.TypeError, "match error"));
        error.Details.Should().Equal("left  : number", "right : string");
        new QueryCompiler(policy).Compile(PipelineTestModules.Parse("package q\n\nr if count(1)\n")["m0.rego"].Rules.Single().Body)
            .Errors.Select(e => e.Message).Should().Equal("count: invalid argument(s)");
    }

    private static CompileResult Compile(string rules) => Pipeline.Compile(PipelineTestModules.Parse("package x\n\n" + rules));
}
