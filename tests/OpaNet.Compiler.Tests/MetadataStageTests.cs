// -----------------------------------------------------------------------
// <copyright file="MetadataStageTests.cs" company="Microsoft Corp.">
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
/// Stage 3.2: <c>ParseMetadataBlocks</c> and <c>SetAnnotationSet</c>. Expected errors come from OPA v1.23.0
/// (<c>ast.Compiler</c> over modules parsed with <c>ProcessAnnotation</c>).
/// </summary>
[TestClass]
public sealed class MetadataStageTests
{
    private const string Annotated =
        "# METADATA\n# title: pkg\n# scope: subpackages\npackage x\n\n" +
        "# METADATA\n# title: doc\n# scope: document\np := 1\n\n" +
        "# METADATA\n# title: r1\n\n# METADATA\n# title: r2\np := 2\n";

    private static readonly ParserOptions V1 = new(RegoVersion.V1);

    private static CompilerPipeline Pipeline => CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0);

    [TestMethod]
    [DataRow("title: one", "title: two", "package annotation redeclared: m1.rego:1")]
    [DataRow("scope: subpackages\n# title: a", "scope: subpackages\n# title: b", "subpackages annotation redeclared: m1.rego:1")]
    public void SetAnnotationSet_PackageAnnotationTwice_ReportsRedeclared(string first, string second, string message)
    {
        var result = Pipeline.Compile(PipelineTestModules.ParseNamed(
            V1,
            ("m1.rego", $"# METADATA\n# {first}\npackage x\n"),
            ("m2.rego", $"# METADATA\n# {second}\npackage x\n")));

        result.Errors.Select(e => (e.Code, e.Location!.File, e.Location.Row, e.Message))
            .Should().Equal((DiagnosticCodes.TypeError, "m2.rego", 1, message));
        result.AnnotationSet.Should().BeNull();
        result.ExecutedStages[^1].Should().Be(StageNames.SetAnnotationSet);
    }

    [TestMethod]
    public void SetAnnotationSet_DocumentAnnotationTwice_ReportsRedeclared()
    {
        var result = Pipeline.Compile(PipelineTestModules.ParseNamed(
            V1,
            ("x.rego", "package x\n\n# METADATA\n# scope: document\n# title: a\np := 1 if input.a\n\n# METADATA\n# scope: document\n# title: b\np := 2 if input.b\n")));

        result.Errors.Select(e => (e.Code, e.Location!.Row, e.Message))
            .Should().Equal((DiagnosticCodes.TypeError, 8, "document annotation redeclared: x.rego:3"));
    }

    [TestMethod]
    public void SetAnnotationSet_ValidModule_ChainsRuleDocumentAndSubpackagesAnnotations()
    {
        var result = Pipeline.Compile(PipelineTestModules.ParseNamed(V1, ("x.rego", Annotated)));

        result.Errors.Should().BeEmpty();
        var module = result.Modules["x.rego"];
        var set = result.AnnotationSet!;
        Titles(set.Chain(module.Rules[1], module.Package)).Should().Equal("r2", "r1", "doc", "pkg");
        set.Chain(module.Rules[1], module.Package).Select(r => RegoText.Format(r.Path)).Should().Equal("p", "p", "p", "data.x");

        // The first rule has no rule-scoped block: its chain leads with a bare entry for the rule.
        var chain = set.Chain(module.Rules[0], module.Package);
        chain[0].Should().Be(new AnnotationsRef(chain[0].Path, null, module.Rules[0].Location));
        Titles(chain.Skip(1)).Should().Equal("doc", "pkg");
        set.GetPackageScope(module.Package).Should().BeNull();
    }

    [TestMethod]
    public void ParseMetadataBlocks_RegoMetadataCalled_ParsesUnprocessedComments()
    {
        var modules = PipelineTestModules.ParseNamed(
            V1 with { ProcessAnnotations = false },
            ("x.rego", "package x\n\n# METADATA\n# title: hello\np := rego.metadata.rule()\n"));
        modules["x.rego"].Annotations.Should().BeEmpty();

        var result = Pipeline.StopAfter(StageNames.SetAnnotationSet).Compile(modules);

        result.Errors.Should().BeEmpty();
        var module = result.Modules["x.rego"];
        module.Annotations.Select(a => (a.Scope, a.Title)).Should().Equal(("rule", "hello"));
        module.Rules[0].Annotations.Select(a => a.Title).Should().Equal("hello");
        result.AnnotationSet!.GetRuleScope(module.Rules[0]).Select(a => a.Title).Should().Equal("hello");
    }

    [TestMethod]
    public void ParseMetadataBlocks_NoRegoMetadataCall_LeavesCommentsUnparsed()
    {
        var modules = PipelineTestModules.ParseNamed(
            V1 with { ProcessAnnotations = false },
            ("x.rego", "package x\n\n# METADATA\n# scope: package\np := 1\n"));

        var result = Pipeline.StopAfter(StageNames.SetAnnotationSet).Compile(modules);

        result.Errors.Should().BeEmpty();
        result.Modules["x.rego"].Annotations.Should().BeEmpty();
    }

    [TestMethod]
    public void ParseMetadataBlocks_ScopeNotFittingNode_ReportsParseError()
    {
        // Upstream reports this at parse time when annotations are processed; the compiler stage reports the same.
        var modules = PipelineTestModules.ParseNamed(
            V1 with { ProcessAnnotations = false },
            ("x.rego", "package x\n\n# METADATA\n# scope: package\np := rego.metadata.rule()\n"));

        var result = Pipeline.Compile(modules);

        result.Errors.Select(e => (e.Code, e.Location!.Row, e.Message)).Should().Equal(
            (DiagnosticCodes.ParseError, 3, "annotation scope 'package' must be applied to package (have rule)"));
        result.ExecutedStages[^1].Should().Be(StageNames.ParseMetadataBlocks);
    }

    private static IEnumerable<string?> Titles(IEnumerable<AnnotationsRef> chain) => chain.Select(r => r.Annotations?.Title);
}
