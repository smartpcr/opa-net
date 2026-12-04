// -----------------------------------------------------------------------
// <copyright file="AstLowererTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Syntax.Tests.Ast;

using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Syntax;

[TestClass]
public sealed class AstLowererTests
{
    [TestMethod]
    public void Lower_RuleWithSyntaxError_IsDroppedAndItsSiblingsLower()
    {
        const string source = "package p\n\nr1 := 1\n\nr2 if { x := }\n\nr3 := 3\n";
        var tree = Parse(source);

        var (module, diagnostics) = AstLowerer.Lower(tree);

        module.Should().NotBeNull();
        module!.Rules.Select(r => r.Head.Name).Should().Equal("r1", "r3");
        var rule2 = tree.Root.ChildNodes().Single(n => n.Kind == SyntaxKind.Rule && n.ToString().StartsWith("r2", StringComparison.Ordinal));
        diagnostics.Should().ContainSingle(d => d.Severity == DiagnosticSeverity.Error)
            .Which.Span!.Value.Start.Should().BeInRange(rule2.Span.Start, rule2.Span.End);
    }

    [TestMethod]
    public void Lower_MetadataSchemas_BindInputToSchemaRef()
    {
        const string source = "package p\n\n# METADATA\n# schemas:\n#   - input: schema.user\nallow if input.admin\n";

        var (module, diagnostics) = AstLowerer.Lower(Parse(source));

        diagnostics.Should().BeEmpty();
        var annotation = module!.Rules.Single().Annotations.Should().ContainSingle().Subject;
        annotation.Scope.Should().Be("rule");
        var schema = annotation.Schemas.Should().ContainSingle().Subject;
        schema.Path.Terms.Select(t => t.Value).Should().BeEquivalentTo(new AstValue[] { new Var("input") }, o => o.RespectingRuntimeTypes());
        schema.Schema!.Terms.Select(t => t.Value).Should().BeEquivalentTo(
            new AstValue[] { new Var("schema"), new StringValue("user") }, o => o.RespectingRuntimeTypes());
        module.Annotations.Should().ContainSingle().Which.Should().BeSameAs(annotation);
    }

    [TestMethod]
    [DataRow("# METADATA\n# title: [unclosed\n", "yaml: line")]
    [DataRow("# METADATA\n#\n", "expected METADATA block, found whitespace")]
    [DataRow("# METADATA\n# schemas:\n#   - input: user\n", "invalid schema reference")]
    [DataRow("# METADATA\n# scope: package\n", "annotation scope 'package' must be applied to package (have rule)")]
    public void Lower_MalformedMetadata_ReportsADiagnosticAndKeepsTheRule(string metadata, string message)
    {
        var (module, diagnostics) = AstLowerer.Lower(Parse("package p\n\n" + metadata + "allow := true\n"));

        diagnostics.Should().ContainSingle().Which.Message.Should().Contain(message);
        diagnostics[0].Location!.Row.Should().BeGreaterThanOrEqualTo(3);
        module!.Rules.Should().ContainSingle().Which.Annotations.Should().BeEmpty();
    }

    [TestMethod]
    public void Lower_Wildcards_AreNumberedInUpstreamOrder()
    {
        const string source = "package p\n\nf(_, _) := true\n\ng(_) := 1 if { _ = 1 } else := 2\n";

        var (module, diagnostics) = AstLowerer.Lower(Parse(source));

        diagnostics.Should().BeEmpty();
        var json = JsonNode.Parse(AstJsonWriter.Write(module!))!;
        json["rules"]![0]!["head"]!["name"]!.GetValue<string>().Should().Be("f");
        json["rules"]![0]!["head"]!["args"]!.AsArray().Select(a => a!["value"]!.GetValue<string>()).Should().Equal("$0", "$1");
        json["rules"]![1]!["head"]!["args"]![0]!["value"]!.GetValue<string>().Should().Be("$2");
        json["rules"]![1]!["body"]![0]!["terms"]![1]!["value"]!.GetValue<string>().Should().Be("$3");
        json["rules"]![1]!["else"]!["head"]!["args"]![0]!["value"]!.GetValue<string>().Should().Be("$4");
    }

    [TestMethod]
    public void Lower_MissingPackage_ReturnsNoModule()
    {
        var (module, diagnostics) = AstLowerer.Lower(Parse("allow := true\n"));

        module.Should().BeNull();
        diagnostics.Should().Contain(d => d.Severity == DiagnosticSeverity.Error);
    }

    private static SyntaxTree Parse(string source) =>
        Parser.Instance.Parse(SourceText.From(source, "test.rego"), new ParserOptions(RegoVersion.V1));
}
