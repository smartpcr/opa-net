// -----------------------------------------------------------------------
// <copyright file="RegoV2SemanticsTests.cs" company="Microsoft Corp.">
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
/// Stage 3.4: the v2 <c>not</c> rewrite per module (C-6), <c>and</c>/<c>or</c> operand scoping (C-4) and explicit
/// operand bodies. Modules are parsed at the V1 baseline; <c>import rego.v2</c> raises a module to V2.
/// </summary>
[TestClass]
public sealed class RegoV2SemanticsTests
{
    private const string Deny = "deny if not count(input.user.roles) > 0\n";

    private static CompilerPipeline Pipeline => CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0);

    [TestMethod]
    public void IdenticalNegation_InAV2AndAV1Module_IsWrappedOnlyInTheV2Module()
    {
        var modules = Parse(("a.rego", "package a\nimport rego.v2\n" + Deny), ("b.rego", "package b\n" + Deny));
        modules["a.rego"].RegoVersion.Should().Be(RegoVersion.V2);
        modules["b.rego"].RegoVersion.Should().Be(RegoVersion.V1);

        var result = Pipeline.Compile(modules);

        result.Errors.Should().BeEmpty();
        var a = Body(result, "a.rego", "deny");
        var wrapper = a.Exprs.Should().ContainSingle().Subject;
        wrapper.Negated.Should().BeFalse();
        var not = wrapper.Terms.Should().BeOfType<Not>().Subject;
        not.ExplicitBody.Should().BeFalse();
        Format(a).Should().Be("not { eq(__local2__, input.user.roles); count(__local2__, __local0__); gt(__local0__, 0) }");

        var b = Body(result, "b.rego", "deny");
        b.Exprs.Should().NotContain(e => e.Terms is Not);
        Format(b).Should().Be("eq(__local3__, input.user.roles); count(__local3__, __local1__); not gt(__local1__, 0)");
    }

    [TestMethod]
    public void RewriteNegationV2_WrapsNegatedExpressions_OfAModuleWhoseVersionIsV2()
    {
        // A module lowered at V1 whose effective version is then V2 (e.g. a bundle manifest's rego_version) still
        // carries negated expressions; the stage gives it the V2 shape.
        var lowered = Parse(("m.rego", "package m\n" + Deny))["m.rego"];
        var raised = new Dictionary<string, Module>(StringComparer.Ordinal) { ["m.rego"] = WithVersion(lowered, RegoVersion.V2) };

        var stopped = Pipeline.StopAfter(StageNames.RewriteNegationV2).Compile(raised);
        stopped.Errors.Should().BeEmpty();
        var expr = Body(stopped, "m.rego", "deny").Exprs.Should().ContainSingle().Subject;
        expr.Negated.Should().BeFalse();
        expr.Location.Should().Be(lowered.Rules[0].Body.Exprs[0].Location);
        var inner = expr.Terms.Should().BeOfType<Not>().Subject.Body.Exprs.Should().ContainSingle().Subject;
        inner.Negated.Should().BeFalse();
        inner.Location.Should().Be(expr.Location);

        var full = Pipeline.Compile(raised);
        full.Errors.Should().BeEmpty();
        Format(Body(full, "m.rego", "deny")).Should().Be("not { eq(__local1__, input.user.roles); count(__local1__, __local0__); gt(__local0__, 0) }");
    }

    [TestMethod]
    public void RewriteNegationV2_LeavesV1ModulesAndNestedV1NegationsUnchanged()
    {
        var modules = Parse(("m.rego", "package m\n" + Deny + "q if { x := [y | y := input.a[_]; not y > 1]; every v in x { not v == 2 } }\n"));

        var result = Pipeline.StopAfter(StageNames.RewriteNegationV2).Compile(modules);

        result.Errors.Should().BeEmpty();
        var exprs = new List<Expr>();
        new AstVisitor(x =>
        {
            if (x is Expr e)
            {
                exprs.Add(e);
            }

            return false;
        }).Walk(result.Modules["m.rego"]);
        exprs.Should().NotContain(e => e.Terms is Not);
        exprs.Count(e => e.Negated).Should().Be(3);
        Format(Body(result, "m.rego", "deny")).Should().Be("not gt(count(input.user.roles), 0)");
    }

    [TestMethod]
    public void RewriteNegationV2_WrapsNegationsNestedInClosures_KeepingWithOnTheOuterExpression()
    {
        var lowered = Parse(("m.rego", "package m\nq if { xs := [y | y := input.a[_]; not y > 1]; every v in xs { not v == 2 } }\nr if not input.a with input as {}\n"))["m.rego"];

        var result = Pipeline.StopAfter(StageNames.RewriteNegationV2)
            .Compile(new Dictionary<string, Module>(StringComparer.Ordinal) { ["m.rego"] = WithVersion(lowered, RegoVersion.V2) });

        result.Errors.Should().BeEmpty();
        Format(Body(result, "m.rego", "q")).Should().Be("assign(xs, [y | assign(y, input.a[$0]); not gt(y, 1)]); every v in xs { not equal(v, 2) }");
        var negated = new List<Expr>();
        new AstVisitor(x =>
        {
            if (x is Expr { Negated: true } e)
            {
                negated.Add(e);
            }

            return false;
        }).Walk(result.Modules["m.rego"]);
        negated.Should().BeEmpty();

        var r = Body(result, "m.rego", "r").Exprs.Should().ContainSingle().Subject;
        r.With.Should().ContainSingle();
        r.Terms.Should().BeOfType<Not>().Subject.Body.Exprs.Should().ContainSingle().Which.With.Should().BeEmpty();
    }

    [TestMethod]
    [DataRow("p if { { x := 1 } or true; x > 0 }")]
    [DataRow("p if { x = 1 or true; x > 0 }")]
    [DataRow("p if { true and { x := 1; x > 0 }; x > 0 }")]
    [DataRow("p if { input.a or not { x := input.b; x > 1 }; x > 0 }")]
    public void VarBoundInsideAnOperand_IsUnsafeOutsideIt(string rule)
    {
        var result = Pipeline.Compile(Parse(("m.rego", "package m\nimport rego.v2\n" + rule + "\n")));

        var error = result.Errors.Should().ContainSingle().Subject;
        error.Code.Should().Be(DiagnosticCodes.UnsafeVarError);
        error.Message.Should().Be("var x is unsafe");
        error.Location!.Row.Should().Be(3);
    }

    // Upstream (compile.go rewriteDeclaredVarsInImplicitBody, errAssignInOrOperand/errAssignInAndOperand) rejects `:=`
    // directly in an implicit operand in RewriteLocalVars, before the safety check would report the outward use.
    [TestMethod]
    [DataRow("p if { x := 1 or true; x > 0 }", "cannot assign vars inside implicit or operand")]
    [DataRow("p if { x := 1 and true; x > 0 }", "cannot assign vars inside implicit and operand")]
    public void AssignmentInAnImplicitOperand_IsRejectedAsUpstreamDoes(string rule, string message)
    {
        var result = Pipeline.Compile(Parse(("m.rego", "package m\nimport rego.v2\n" + rule + "\n")));

        var error = result.Errors.Should().ContainSingle().Subject;
        error.Code.Should().Be(DiagnosticCodes.CompileError);
        error.Message.Should().Be(message);
        error.Location!.Row.Should().Be(3);
    }

    [TestMethod]
    [DataRow("p if { x := input.n; x > 1 } or input.force", "{ eq(__local0__, input.n); gt(__local0__, 1) } or input.force")]
    [DataRow("p if input.a or not { x := input.b; x > 1 }", "input.a or not { eq(__local0__, input.b); gt(__local0__, 1) }")]
    [DataRow("p if { some x in input.xs; not { y := x; y > 1 } } and input.c",     "{ eq(__local2__, input.xs[__local1__]); not { eq(__local3__, __local2__); gt(__local3__, 1) } } and input.c")]
        [DataRow("p if not (input.a.b > 1 and input.c)", "not ({ eq(__local0__, input.a.b); gt(__local0__, 1) } and input.c)")]
    [DataRow("p if count(input.xs) > 1 or input.y", "{ eq(__local1__, input.xs); count(__local1__, __local0__); gt(__local0__, 1) } or input.y")]
    public void ExplicitAndImplicitOperandBodies_AreCompiledInPlace(string rule, string body)
    {
        var result = Pipeline.Compile(Parse(("m.rego", "package m\nimport rego.v2\n" + rule + "\n")));

        result.Errors.Should().BeEmpty();
        Format(Body(result, "m.rego", "p")).Should().Be(body);
    }

    private static IReadOnlyDictionary<string, Module> Parse(params (string Name, string Source)[] sources) =>
        PipelineTestModules.ParseNamed(new ParserOptions(RegoVersion.V1), sources);

    private static Module WithVersion(Module module, RegoVersion version) => new()
    {
        Package = module.Package,
        Imports = module.Imports,
        Annotations = module.Annotations,
        Rules = module.Rules,
        Comments = module.Comments,
        RegoVersion = version,
        Location = module.Location,
    };

    private static Body Body(CompileResult result, string module, string rule) =>
        result.Modules[module].Rules.Single(r => r.Head.Name == rule).Body;

    private static string Format(Body body) => string.Join("; ", body.Exprs.Select(RegoText.FormatExpr));
}
