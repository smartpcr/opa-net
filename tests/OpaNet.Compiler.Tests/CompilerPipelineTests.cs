// -----------------------------------------------------------------------
// <copyright file="CompilerPipelineTests.cs" company="Microsoft Corp.">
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

/// <summary>Parses test modules into the name-keyed map the pipeline compiles.</summary>
internal static class PipelineTestModules
{
    public static IReadOnlyDictionary<string, Module> Parse(params string[] sources)
    {
        var modules = new Dictionary<string, Module>(StringComparer.Ordinal);
        for (var i = 0; i < sources.Length; i++)
        {
            var (module, diagnostics) = AstLowerer.Lower(Parser.ParseText(sources[i]));
            diagnostics.Should().BeEmpty();
            modules[$"m{i}.rego"] = module!;
        }

        return modules;
    }

    /// <summary>Parses modules whose locations carry the module name as file, as upstream prints it in messages.</summary>
    public static IReadOnlyDictionary<string, Module> ParseNamed(params (string Name, string Source)[] sources) =>
        ParseNamed(ParserOptions.Default, sources);

    /// <summary>Parses named modules with <paramref name="options"/>.</summary>
    public static IReadOnlyDictionary<string, Module> ParseNamed(ParserOptions options, params (string Name, string Source)[] sources)
    {
        var modules = new Dictionary<string, Module>(StringComparer.Ordinal);
        foreach (var (name, source) in sources)
        {
            var (module, diagnostics) = AstLowerer.Lower(Parser.Instance.Parse(SourceText.From(source, name), options));
            diagnostics.Should().BeEmpty();
            modules[name] = module!;
        }

        return modules;
    }
}

/// <summary>Stage 3.2: the module-tree stages, recursion check, error handling and <c>StopAfter</c>.</summary>
[TestClass]
public sealed class CompilerPipelineTests
{
    private static CompilerPipeline Pipeline => CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0);

    [TestMethod]
    public void StopAfterCheckTypes_ValidModule_DoesNotBuildRuleIndices()
    {
        var result = Pipeline.StopAfter("CheckTypes").Compile(PipelineTestModules.Parse("package x\n\np if input.a == 1\n"));

        result.Errors.Should().BeEmpty();
        result.ExecutedStages[^1].Should().Be("CheckTypes");
        result.ExecutedStages.Should().NotContain("BuildRuleIndices");
        result.HasRuleIndices.Should().BeFalse();
    }

    [TestMethod]
    public void StopAfter_UnknownStage_Throws()
    {
        var act = () => Pipeline.StopAfter("NoSuchStage");

        act.Should().Throw<ArgumentException>().WithMessage("*NoSuchStage*");
    }

    [TestMethod]
    public void MutuallyRecursiveRules_RaiseRecursionErrorsNamingBothRules()
    {
        var result = Pipeline.Compile(PipelineTestModules.Parse("package x\n\np if q\n\nq if p\n"));

        result.Errors.Should().HaveCount(2);
        result.Errors.Should().OnlyContain(e => e.Code == DiagnosticCodes.RecursionError);
        result.Errors.Select(e => e.Message).Should().Equal(
            "rule data.x.p is recursive: data.x.p -> data.x.q -> data.x.p",
            "rule data.x.q is recursive: data.x.q -> data.x.p -> data.x.q");
        result.Errors.Select(e => e.Location!.Row).Should().Equal(3, 5);
        result.ExecutedStages[^1].Should().Be("CheckRecursion");
    }

    [TestMethod]
    public void SelfRecursiveRule_ThroughFullRef_IsReported()
    {
        var result = Pipeline.Compile(PipelineTestModules.Parse("package x\n\np if data.x.p\n"));

        result.Errors.Select(e => e.Message).Should().Equal("rule data.x.p is recursive: data.x.p -> data.x.p");
    }

    [TestMethod]
    public void ResolveRefs_QualifiesImportsAndPackageRules()
    {
        var result = Pipeline.Compile(PipelineTestModules.Parse(
            "package x\n\nimport data.foo.bar\n\nq := 1\n\np if { bar[_] == q }\n"));

        result.Errors.Should().BeEmpty();
        var module = result.Modules["m0.rego"];
        module.Imports.Should().BeEmpty();
        var p = module.Rules.Single(r => r.Head.Name == "p");
        var refs = new List<string>();
        Walk(p.Body, refs);
        refs.Should().Contain(["data.foo.bar[$0]", "data.x.q"]);
        result.Graph!.Dependencies(p).Should().ContainSingle().Which.Head.Name.Should().Be("q");
    }

    [TestMethod]
    public void ResolveRefs_LocalAssignmentShadowsPackageRule()
    {
        var result = Pipeline.Compile(PipelineTestModules.Parse("package x\n\nq := 1\n\np if { q := 2; q == 2 }\n"));

        result.Errors.Should().BeEmpty();
        var p = result.Modules["m0.rego"].Rules.Single(r => r.Head.Name == "p");
        result.Graph!.Dependencies(p).Should().BeEmpty();
    }

    [TestMethod]
    public void DuplicateImport_IsReportedWithTheFirstImport()
    {
        var result = Pipeline.Compile(PipelineTestModules.Parse(
            "package x\n\nimport data.a.foo\nimport data.b.foo\n\np := 1\n"));

        result.Errors.Should().ContainSingle();
        result.Errors[0].Code.Should().Be(DiagnosticCodes.CompileError);
        result.Errors[0].Message.Should().Be("import must not shadow import data.a.foo");
        result.Errors[0].Location!.Row.Should().Be(4);
    }

    [TestMethod]
    public void KeywordOverrides_RuleAndAssignmentShadowingRootDocuments_AreReported()
    {
        var result = Pipeline.Compile(PipelineTestModules.Parse("package x\n\np if { input := 1; input == 1 }\n"));

        result.Errors.Select(e => e.Message).Should().Contain("variables must not shadow input (use a different variable name)");
    }

    [TestMethod]
    public void ErrorLimit_StopsAtTenAndAppendsMarkerLast()
    {
        var source = "package x\n\nimport data.a.foo\n" + string.Concat(Enumerable.Range(0, 12).Select(i => $"import data.b{i}.foo\n")) + "\np := 1\n";

        var result = Pipeline.Compile(PipelineTestModules.Parse(source));

        result.Errors.Should().HaveCount(11);
        result.Errors[^1].Message.Should().Be("error limit reached");
        result.Errors[^1].Location.Should().BeNull();
        result.ExecutedStages[^1].Should().Be("CheckDuplicateImports");
    }

    private static void Walk(object node, List<string> refs) =>
        Walk(node, refs, 0);

    private static void Walk(object node, List<string> refs, int depth)
    {
        switch (node)
        {
            case Body b:
                foreach (var e in b.Exprs)
                {
                    Walk(e, refs, depth);
                }

                break;
            case Expr { Terms: CallTerms c }:
                foreach (var t in c.Terms)
                {
                    Walk(t, refs, depth);
                }

                break;
            case Expr { Terms: Term t }:
                Walk(t, refs, depth);
                break;
            case Term { Value: Ref r }:
                refs.Add(string.Join(string.Empty, r.Terms.Select((t, i) => i == 0 ? t.Value.ToString()
                    : t.Value is StringValue s ? "." + s.Value : "[" + t.Value + "]")));
                break;
        }
    }
}
