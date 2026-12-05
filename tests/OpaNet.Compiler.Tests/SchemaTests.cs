// -----------------------------------------------------------------------
// <copyright file="SchemaTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Compiler.Tests;

using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Pipeline;
using OpaNet.Rego.Compiler.Types;

/// <summary>
/// Stage 3.3: <see cref="SchemaSet"/> and schema-typed <c>input</c>/<c>data</c>. Expected diagnostics are what OPA
/// v1.23.0 reports for <c>opa check -s &lt;schema&gt;</c> on the same module.
/// </summary>
[TestClass]
public sealed class SchemaTests
{
    // The input schema: a user object behind a local $ref.
    private const string InputSchema = """
        {
          "type": "object",
          "properties": { "user": { "$ref": "#/definitions/user" } },
          "definitions": {
            "user": { "type": "object", "properties": { "age": { "type": "integer" }, "name": { "type": "string" } } }
          }
        }
        """;

    private const string PodSchema = """{ "type": "object", "properties": { "kind": { "type": "string" } } }""";

    [TestMethod]
    [DataRow("p if input.user.age = \"x\"\n", "left  : number", "right : string")]
    [DataRow("p if input.user.name = 1\n", "left  : string", "right : number")]
    [DataRow("p if input.user.age == \"x\"\n", "left  : number", "right : string")]
    public void InputSchema_TypesInputThroughLocalRefs(string rules, string left, string right)
    {
        var modules = Parse(rules);

        var result = Pipeline.WithSchemas(InputSchemas()).Compile(modules);

        var error = result.Errors.Should().ContainSingle().Subject;
        (error.Code, error.Location!.Row, error.Message).Should().Be((DiagnosticCodes.TypeError, 3, "match error"));
        error.Details.Should().Equal(left, right);
        Pipeline.Compile(modules).Errors.Should().BeEmpty("without a schema input is any");
    }

    [TestMethod]
    public void InputSchema_IsInTheTypeEnvironment()
    {
        var env = Pipeline.WithSchemas(InputSchemas()).Compile(Parse("p := 1\n")).Context.TypeEnv!;

        env.GetByRef(new Ref([new Term(new Var("input")), new Term(new StringValue("user"))]))!.ToString()
            .Should().Be("object<age: number, name: string>");
    }


    [TestMethod]
    [DataRow("# METADATA\n# schemas:\n#   - input.spec: schema.pod\np if input.spec.kind = 1\n", "match error", new[] { "left  : string", "right : number" })]
    [DataRow("# METADATA\n# schemas:\n#   - input.x: {\"type\": \"string\"}\np if input.x = 1\n", "match error", new[] { "left  : string", "right : number" })]
    [DataRow("# METADATA\n# schemas:\n#   - input: schema.nope\np if input.a\n", "undefined schema: schema.nope", new string[0])]
    public void SchemaAnnotations_TypeTheAnnotatedPaths(string rules, string message, string[] details)
    {
        var schemas = new SchemaSet();
        schemas.Add("schema.pod", PodSchema);
        var modules = Parse(rules);

        var result = Pipeline.WithSchemas(schemas).WithTypeCheckAnnotations(true).Compile(modules);

        var error = result.Errors.Should().ContainSingle().Subject;
        (error.Code, error.Location!.Row, error.Message).Should().Be((DiagnosticCodes.TypeError, 6, message));
        error.Details.Should().Equal(details);
        Pipeline.WithSchemas(schemas).Compile(modules).Errors.Should().BeEmpty("annotations are off by default, as in NewCompiler");
    }

    [TestMethod]
    [DataRow("""{ "type": 5 }""")]
    [DataRow("""{ "type": "strin" }""")]
    [DataRow("""{ "$schema": "http://example.com/unknown", "type": "string" }""")]
    [DataRow("""{ "type": "object", "properties": { "u": { "$ref": "#/definitions/missing" } } }""")]
    [DataRow("""{ "type": "object", "properties": { "u": { "$ref": "https://example.com/remote.json" } } }""")]
    public void InvalidSchemas_AreRejected(string json)
    {
        var act = () => new SchemaSet().Add("schema.input", json);

        act.Should().Throw<SchemaException>().Which.Message.Should().StartWith("unable to compile the schema: ");
    }

    [TestMethod]
    [DataRow("http://json-schema.org/draft-04/schema#")]
    [DataRow("http://json-schema.org/draft-06/schema#")]
    [DataRow("http://json-schema.org/draft-07/schema#")]
    [DataRow("https://json-schema.org/draft/2019-09/schema")]
    [DataRow("https://json-schema.org/draft/2020-12/schema")]
    public void DeclaredDrafts_AreValidated(string draft)
    {
        var set = new SchemaSet();
        set.Add("schema.input", $$"""{ "$schema": "{{draft}}", "type": "object", "properties": { "a": { "type": "string" } } }""");

        SchemaSet.LoadType(set.Get(SchemaSet.RootRef.Extend("input"))).ToString().Should().Be("object<a: string>");
        var invalid = () => new SchemaSet().Add("schema.input", $$"""{ "$schema": "{{draft}}", "minLength": -1 }""");
        invalid.Should().Throw<SchemaException>();
    }

    [TestMethod]
    public void Load_MapsSchemaPathsLikeTheSchemaFlag()
    {
        var dir = Directory.CreateTempSubdirectory("opanet-schemas").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "kube"));
            File.WriteAllText(Path.Combine(dir, "input.json"), InputSchema);
            File.WriteAllText(Path.Combine(dir, "kube", "pod.json"), PodSchema);

            var fromDir = SchemaSet.Load(dir);
            var fromFile = SchemaSet.Load(Path.Combine(dir, "input.json"));

            fromDir.Get(SchemaSet.RootRef.Extend("input")).Should().NotBeNull();
            fromDir.Get(SchemaSet.RootRef.Extend("kube", "pod")).Should().NotBeNull();
            fromDir.Get(SchemaSet.RootRef).Should().BeNull("a directory does not type input globally");
            fromFile.Get(SchemaSet.RootRef).Should().NotBeNull();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static CompilerPipeline Pipeline => CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0);

    private static SchemaSet InputSchemas()
    {
        var set = new SchemaSet();
        set.Add(SchemaSet.RootRef, JsonNode.Parse(InputSchema)!);
        return set;
    }

    private static IReadOnlyDictionary<string, Module> Parse(string rules) => PipelineTestModules.Parse("package x\n\n" + rules);
}

internal static class SchemaRefExtensions
{
    public static Ref Extend(this Ref root, params string[] parts) =>
        new([.. root.Terms, .. parts.Select(p => new Term(new StringValue(p)))]);
}
