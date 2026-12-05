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

    // A definition that refers to itself: the inner reference is upstream's recursive(#/definitions/node) type.
    private const string RecursiveSchema = """
        {
          "type": "object",
          "properties": { "node": { "$ref": "#/definitions/node" } },
          "definitions": {
            "node": { "type": "object", "properties": { "age": { "type": "integer" }, "child": { "$ref": "#/definitions/node" } } }
          }
        }
        """;

    private const string Draft04 = "http://json-schema.org/draft-04/schema#";

    private const string Draft06 = "http://json-schema.org/draft-06/schema#";

    private const string Draft202012 = "https://json-schema.org/draft/2020-12/schema";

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
    [DataRow("""{ "allOf": [ { "$ref": "literal" } ] }""")]
    [DataRow("""{ "additionalProperties": { "$ref": "#/nope" } }""")]
    [DataRow("""{ "items": [ { "$ref": "#/nope" } ] }""")]
    [DataRow("""{ "definitions": { "a": { "not": { "$ref": "#/nope" } } } }""")]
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
    [DataRow("""{ "const": { "$ref": "literal" } }""")]
    [DataRow("""{ "enum": [ { "$ref": "literal" } ] }""")]
    [DataRow("""{ "default": { "$ref": "literal" }, "examples": [ { "$ref": "literal" } ] }""")]
    [DataRow("""{ "properties": { "a": { "const": { "$ref": "#/nope" } } } }""")]
    public void RefInsideInstanceData_IsNotAReference(string json)
    {
        var act = () => new SchemaSet().Add("schema.input", json);

        act.Should().NotThrow();
    }

    [TestMethod]
    [DataRow(Draft04, """ "minimum": 0, "exclusiveMinimum": true """, true)]
    [DataRow(Draft04, """ "exclusiveMinimum": 5 """, false)]
    [DataRow(Draft04, """ "exclusiveMinimum": true """, false)]
    [DataRow(Draft04, """ "properties": { "a": true } """, false)]
    [DataRow(Draft04, """ "multipleOf": 0 """, false)]
    [DataRow(Draft06, """ "exclusiveMinimum": 5 """, true)]
    [DataRow(Draft06, """ "minimum": 0, "exclusiveMinimum": true """, false)]
    [DataRow(Draft06, """ "properties": { "a": true } """, true)]
    [DataRow(Draft202012, """ "prefixItems": [ { "type": "string" } ] """, true)]
    [DataRow(Draft202012, """ "prefixItems": { "type": "string" } """, false)]
    public void DraftSpecificKeywords_FollowTheDeclaredDraft(string draft, string keywords, bool valid)
    {
        var act = () => new SchemaSet().Add("schema.input", $$"""{ "$schema": "{{draft}}", {{keywords}} }""");

        if (valid)
        {
            act.Should().NotThrow();
        }
        else
        {
            act.Should().Throw<SchemaException>().Which.Message.Should().StartWith("unable to compile the schema: ");
        }
    }

    [TestMethod]
    [DataRow("p if input.node.child.child.age = \"x\"\n", "match error", new[] { "left  : number", "right : string" })]
    [DataRow("p if input.node.child.child.child.child.age = \"x\"\n", "match error", new[] { "left  : number", "right : string" })]
    [DataRow("p if input.node.child = 1\n", "match error", new[] { "left  : recursive(#/definitions/node)", "right : number" })]
    [DataRow("p if input.node.child.child.nope\n", "undefined ref: input.node.child.child.nope",
        new[] { "input.node.child.child.nope", "                       ^", "                       have: \"nope\"", "                       want (one of): [\"age\" \"child\"]" })]
    public void RecursiveSchema_KeepsItsConstraintsAtEveryLevel(string rules, string message, string[] details)
    {
        var schemas = new SchemaSet();
        schemas.Add(SchemaSet.RootRef, JsonNode.Parse(RecursiveSchema)!);

        var result = Pipeline.WithSchemas(schemas).Compile(Parse(rules));

        var error = result.Errors.Should().ContainSingle().Subject;
        (error.Code, error.Location!.Row, error.Message).Should().Be((DiagnosticCodes.TypeError, 3, message));
        error.Details.Should().Equal(details);
    }

    [TestMethod]
    public void RecursiveSchema_TypesTheReferenceByName()
    {
        // Upstream overflows its stack on a root "#" cycle; here the root and a definition cycle both terminate.
        var rootCycle = SchemaSet.LoadType(JsonNode.Parse("""{ "type": "object", "properties": { "age": { "type": "integer" }, "child": { "$ref": "#" } } }"""));
        var definitionCycle = SchemaSet.LoadType(JsonNode.Parse(RecursiveSchema));

        rootCycle.ToString().Should().Be("object<age: number, child: object<age: number, child: recursive(#)>>");
        definitionCycle.ToString().Should().Be("object<node: object<age: number, child: recursive(#/definitions/node)>>");
        var rec = RegoTypes.Select(RegoTypes.Select(definitionCycle, new StringValue("node")), new StringValue("child")).Should().BeOfType<RecursiveType>().Subject;
        rec.Type.Should().BeSameAs(RegoTypes.Select(definitionCycle, new StringValue("node")));
        RegoTypes.Nil(definitionCycle).Should().BeFalse();
        RegoTypes.Compare(rec, rec.Type).Should().Be(0);
    }

    [TestMethod]
    [DataRow(""" "prefixItems": [ { "type": "string" } ], "items": false """, "array<string>")]
    [DataRow(""" "prefixItems": [ { "type": "string" } ], "items": { "type": "number" } """, "array<string>[number]")]
    [DataRow(""" "prefixItems": [ { "type": "string" } ] """, "array<string>[any]")]
    [DataRow(""" "items": { "type": "number" } """, "array[number]")]
    public void Draft202012Arrays_ReadPrefixItemsAsTheTuple(string keywords, string type)
    {
        var schema = JsonNode.Parse($$"""{ "$schema": "{{Draft202012}}", "type": "array", {{keywords}} }""");

        SchemaSet.LoadType(schema).ToString().Should().Be(type);
    }

    [TestMethod]
    public void Draft202012Tuple_TypesInputElements()
    {
        var schemas = new SchemaSet();
        schemas.Add(SchemaSet.RootRef, JsonNode.Parse($$"""{ "$schema": "{{Draft202012}}", "type": "array", "prefixItems": [ { "type": "string" } ], "items": false }""")!);
        var modules = Parse("p if input[0] = 1\n");

        var error = Pipeline.WithSchemas(schemas).Compile(modules).Errors.Should().ContainSingle().Subject;

        (error.Code, error.Location!.Row, error.Message).Should().Be((DiagnosticCodes.TypeError, 3, "match error"));
        error.Details.Should().Equal("left  : string", "right : number");
        Pipeline.Compile(modules).Errors.Should().BeEmpty("without a schema input is any");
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
