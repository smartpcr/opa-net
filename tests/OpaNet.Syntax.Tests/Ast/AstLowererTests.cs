// -----------------------------------------------------------------------
// <copyright file="AstLowererTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Syntax.Tests.Ast;

using System.Text;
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

    // Expected values are `opa parse --format json --json-include locations` output of opa 1.23.0 (row:col:text).
    [TestMethod]
    [DataRow("package p.q\n", "package/path/0", "1:9:p")]
    [DataRow("package p\nimport future.keywords.not\n\np if not input.a\n", "rules/0/body/0/terms/body/0", "4:6:not input.a")]
    [DataRow("package p\nimport future.keywords.or\nimport future.keywords.not\n\np if {\n\tnot input.x or not input.y\n}\n", "rules/0/body/0/terms/lhs/0", "6:2:not input.x")]
    [DataRow("package p\nimport future.keywords.or\nimport future.keywords.not\n\np if {\n\tnot input.x or not input.y\n}\n", "rules/0/body/0/terms/lhs/0/terms/body/0", null)]
    [DataRow("package p\nimport future.keywords.or\nimport future.keywords.not\n\np if {\n\tnot input.x or not input.y\n}\n", "rules/0/body/0/terms/rhs/0/terms/body/0", "6:21:input.y")]
    [DataRow("package p\nimport future.keywords.and\n\np if {\n\tnot input.x and input.y\n}\n", "rules/0/body/0/terms/lhs/0", "5:6:input.x")]
    [DataRow("package p\n\na := 1\n\np := $\"{a}, {a}\"\n", "rules/1/head/value/value/parts/1", "5:11:, {")]
    [DataRow("package p\n\na := 1\n\nq := $`{a}\n{a}`\n", "rules/1/head/value/value/parts/1", "6:0:\n{")]
    [DataRow("package p\n\nx := ((1 + 2) * 3) - 4\n", "rules/0/head/value", "3:8:((1 + 2) * 3) - 4")]
    [DataRow("package p\n\nx := ((1 + 2) * 3) - 4\n", "rules/0/head/value/value/0", "3:20:-")]
    [DataRow("package p\n\nx := ((1 + 2) * 3) - 4\n", "rules/0/head/value/value/1/value/1", "3:8:(1 + 2)")]
    [DataRow("package p\n\np if {\n\tsome k, v in input.xs\n}\n", "rules/0/body/0/terms/symbols/0", "4:7:k, v in input.xs")]
    [DataRow("package p\n\np if {\n\tsome k, v in input.xs\n}\n", "rules/0/body/0/terms/symbols/0/value/0", "4:12:in")]
    [DataRow("package p\n\nimport data.foo.bar as baz\n", "imports/0", "3:1:import alias=3:24:baz")]
    [DataRow("package p\n\nf(_) := 1 if { false } else := 2\n", "rules/0/else/head", "3:24:else := 2")]
    [DataRow("package p\n\nf(_) := 1 if { false } else := 2\n", "rules/0/else/head/args/0", "3:3:_")]
    [DataRow("package p\n\nf(_) := 1 if { false } else := 2\n", "rules/0/else/body/0", "3:24:else := 2")]
    [DataRow("package p\n\nx := {\"é😀\": [y, z]}\n\ny := 1\n\nz := 2\n", "rules/0/head/value/value/0/1/value/1", "3:17:z")]
    public void Lower_TermLocations_MatchUpstream(string source, string path, string? expected) =>
        LocationAt(source, path).Should().Be(expected);

    [TestMethod]
    [DataRow("# METADATA\n# title: t\n")]
    [DataRow("# METADATA\n# title: [unclosed\n")]
    public void Lower_ProcessAnnotationsOff_KeepsCommentsWithoutAnnotationsOrDiagnostics(string metadata)
    {
        var source = "package p\n\n" + metadata + "allow := true\n";
        var options = new ParserOptions(RegoVersion.V1) { ProcessAnnotations = false };

        var (module, diagnostics) = AstLowerer.Lower(Parser.Instance.Parse(SourceText.From(source, "test.rego"), options));

        diagnostics.Should().BeEmpty();
        module!.Annotations.Should().BeEmpty();
        module.Rules.Single().Annotations.Should().BeEmpty();
        module.Comments.Select(c => Encoding.UTF8.GetString(c.Text.Span)).Should().Equal(metadata.TrimEnd('\n').Split('\n').Select(l => l[1..]));
    }

    // Messages and rows are those of opa 1.23.0 (gopkg.in/yaml.v3 unmarshalling into map[string]interface{}).
    [TestMethod]
    [DataRow("# METADATA\n# title: t\n# custom: 7\n", "line 2: cannot unmarshal !!int `7` into map[string]interface {}", 5)]
    [DataRow("# METADATA\n# custom: [one, two]\n", "line 1: cannot unmarshal !!seq into map[string]interface {}", 4)]
    public void Lower_NonMapCustomMetadata_IsALocatedError(string metadata, string message, int row)
    {
        var (module, diagnostics) = AstLowerer.Lower(Parse("package p\n\n" + metadata + "p := 1\n"));

        var diagnostic = diagnostics.Should().ContainSingle().Subject;
        diagnostic.Message.Should().Contain(message);
        diagnostic.Location!.Row.Should().Be(row);
        module!.Rules.Single().Annotations.Should().BeEmpty();
    }

    [TestMethod]
    public void Lower_TaggedYamlScalars_KeepTheirResolvedTypes()
    {
        const string source = "package p\n\n# METADATA\n"
            + "# custom: {x: !!str 12, y: !!int \"5\", z: !!float 3, b: !!bool \"true\", n: !!null \"\", q: \"7\", w: '8'}\n"
            + "# schemas:\n#   - input: {const: !!str 1}\np := 1\n";

        var (module, diagnostics) = AstLowerer.Lower(Parse(source));

        diagnostics.Should().BeEmpty();
        var annotation = JsonNode.Parse(AstJsonWriter.Write(module!))!["annotations"]![0]!;
        annotation["custom"]!.ToJsonString().Should().Be("{\"b\":true,\"n\":null,\"q\":\"7\",\"w\":\"8\",\"x\":\"12\",\"y\":5,\"z\":3}");
        annotation["schemas"]![0]!["definition"]!["const"]!.ToJsonString().Should().Be("\"1\"");
    }

    private static SyntaxTree Parse(string source) =>
        Parser.Instance.Parse(SourceText.From(source, "test.rego"), new ParserOptions(RegoVersion.V1));

    private static string? LocationAt(string source, string path)
    {
        var (module, diagnostics) = AstLowerer.Lower(Parse(source));
        diagnostics.Should().BeEmpty();
        JsonNode? node = JsonNode.Parse(AstJsonWriter.Write(module!, includeLocations: true));
        foreach (var step in path.Split('/'))
        {
            node = int.TryParse(step, out var i) ? node![i] : node![step];
        }

        var location = LocationString(node!["location"]);
        return node["alias_location"] is { } alias ? $"{location} alias={LocationString(alias)}" : location;
    }

    private static string? LocationString(JsonNode? location) => location is null
        ? null
        : $"{location["row"]}:{location["col"]}:{Encoding.UTF8.GetString(Convert.FromBase64String(location["text"]!.GetValue<string>()))}";
}
