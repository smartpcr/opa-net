// -----------------------------------------------------------------------
// <copyright file="type-checker-and-schemasSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.compiler;

using System.Text.Json.Nodes;
using FluentAssertions;
using OpaNet.Rego;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Pipeline;
using OpaNet.Rego.Compiler.Types;
using OpaNet.Rego.Syntax;
using Reqnroll;

/// <summary>
/// Step definitions for <c>type-checker-and-schemas.feature</c> (Stage 3.3). Modules are compiled through
/// <see cref="CompilerPipeline.CreateDefault"/>; schemas are the JSON fixtures embedded as <c>schemas/&lt;file&gt;</c>.
/// Expected messages are what OPA v1.23.0 reports for <c>opa check</c> on the same module.
/// </summary>
[Binding]
public sealed class TypeCheckerAndSchemasSteps
{
    private readonly IReqnrollOutputHelper output;

    private Capabilities? capabilities;
    private SchemaSet? schemas;
    private JsonNode? schema;
    private IReadOnlyDictionary<string, Module>? modules;
    private CompileResult? result;

    public TypeCheckerAndSchemasSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    private IReadOnlyDictionary<string, Module> Modules => this.modules ?? throw new InvalidOperationException("No module was given.");

    private CompileResult Result => this.result ?? throw new InvalidOperationException("The module was not compiled.");

    private SchemaSet Schemas => this.schemas ?? throw new InvalidOperationException("No schema set was built.");

    private Diagnostic Error => this.Result.Errors.Should().ContainSingle().Subject;

    // ---------------- givens ----------------
    [Given(@"^a capabilities profile that excludes ""([^""]+)""$")]
    public void GivenProfileExcluding(string name)
    {
        Capabilities.Opa_1_23_0.ContainsBuiltin(name).Should().BeTrue($"'{name}' must be in the pinned profile for its exclusion to mean anything");
        this.capabilities = Capabilities.CreateSupported(Capabilities.Opa_1_23_0.Catalog.Names.Where(n => n != name));
        this.capabilities.ContainsBuiltin(name).Should().BeFalse();
    }

    [Given(@"^a module ""([^""]+)"" with the rule ""(.+)""$")]
    public void GivenModule(string name, string rule)
    {
        this.modules = Parse(name, rule);
    }

    [Given(@"^the embedded schema ""([^""]+)"" as the input schema$")]
    public void GivenInputSchema(string file)
    {
        this.schemas = new SchemaSet();
        this.schemas.Add(SchemaSet.RootRef, LoadFixture(file));
    }

    [Given(@"^the embedded schema ""([^""]+)"" whose ""([^""]+)"" property is a \$ref to ""([^""]+)""$")]
    public void GivenRefSchema(string file, string property, string reference)
    {
        this.schema = LoadFixture(file);
        this.schema["properties"]![property]!["$ref"]!.GetValue<string>().Should().Be(reference, "the fixture must exercise a local $ref");
        this.schema["properties"]![property]!.AsObject().Should().ContainSingle("the $ref must be the property's only keyword");
        this.schema["definitions"]![reference.Split('/')[^1]].Should().NotBeNull("the $ref target must exist in the fixture");
    }

    // ---------------- whens ----------------
    [When(@"^the module is compiled with that profile$")]
    public void WhenCompiledWithProfile()
    {
        var profile = this.capabilities ?? throw new InvalidOperationException("No capabilities profile was given.");
        this.result = CompilerPipeline.CreateDefault(profile).Compile(this.Modules);
        this.Log(this.Result);
    }

    [When(@"^the module is compiled with that schema$")]
    public void WhenCompiledWithSchema()
    {
        this.result = Pipeline.WithSchemas(this.Schemas).Compile(this.Modules);
        this.Log(this.Result);
    }

    [When(@"^it is added to a SchemaSet as the input schema$")]
    public void WhenAddedToSchemaSet()
    {
        var node = this.schema ?? throw new InvalidOperationException("No schema was given.");
        this.schemas = new SchemaSet();
        this.schemas.Add(SchemaSet.RootRef, node);
        this.schemas.Get(SchemaSet.RootRef).Should().BeSameAs(node);
    }

    // ---------------- thens ----------------
    [Then(@"^exactly one ""([^""]+)"" is raised at row (\d+)$")]
    public void ThenOneErrorAtRow(string code, int row)
    {
        this.Result.Success.Should().BeFalse();
        (this.Error.Code, this.Error.Location!.Row).Should().Be((code, row));
        DiagnosticCodes.TypeError.Should().Be(code);
    }

    [Then(@"^its message is ""([^""]+)""$")]
    public void ThenMessageIs(string message)
    {
        this.Error.Message.Should().Be(message);
    }

    [Then(@"^its details are$")]
    public void ThenDetailsAre(DataTable table)
    {
        this.Error.Details.Should().Equal(table.Rows.Select(r => r["detail"]));
    }

    [Then(@"^the same module compiles without error under the pinned OPA 1\.23\.0 profile$")]
    public void ThenCompilesUnderPinned()
    {
        var clean = Pipeline.Compile(this.Modules);
        this.Log(clean);
        clean.Errors.Should().BeEmpty("the builtin is in the pinned profile");
    }

    [Then(@"^the same module compiles without error when no schema is supplied$")]
    public void ThenCompilesWithoutSchema()
    {
        var clean = Pipeline.Compile(this.Modules);
        this.Log(clean);
        clean.Errors.Should().BeEmpty("without a schema input is any");
    }

    [Then(@"^the input schema type is ""([^""]+)""$")]
    public void ThenInputSchemaType(string type)
    {
        SchemaSet.LoadType(this.Schemas.Get(SchemaSet.RootRef)).ToString().Should().Be(type);
    }

    [Then(@"^a module ""([^""]+)"" with the rule ""(.+)"" compiled with that schema types ""([^""]+)"" as string$")]
    public void ThenRefTypesAsString(string name, string rule, string path)
    {
        var compiled = Pipeline.WithSchemas(this.Schemas).Compile(Parse(name, rule));
        this.Log(compiled);
        compiled.Errors.Should().BeEmpty();

        var parts = path.Split('.');
        var reference = new Ref([new Term(new Var(parts[0])), .. parts.Skip(1).Select(p => new Term(new StringValue(p)))]);
        var type = compiled.Context.TypeEnv!.GetByRef(reference);
        this.output.WriteLine($"type({path})={type}");
        type.Should().BeOfType<StringType>();
    }

    // OPA 1.23.0 oracle for "p if input.user.name == 1" against user-ref.schema.json: exactly one rego_type_error
    // at row 3 (Parse puts the rule there) with details "left  : string" / "right : number". The string left
    // operand proves the $ref resolved "name" to string.
    [Then(@"^a module ""([^""]+)"" with the rule ""(.+)"" compiled with that schema raises a ""([^""]+)""$")]
    public void ThenRefRaises(string name, string rule, string message)
    {
        var compiled = Pipeline.WithSchemas(this.Schemas).Compile(Parse(name, rule));
        this.Log(compiled);
        compiled.Success.Should().BeFalse();

        var error = compiled.Errors.Should().ContainSingle($"module {name} compiled with the input schema must raise exactly one error").Subject;
        (error.Code, error.Location!.Row).Should().Be((DiagnosticCodes.TypeError, 3));
        error.Message.Should().Be(message);
        error.Details.Should().Equal("left  : string", "right : number");
    }

    // ---------------- helpers ----------------
    private static CompilerPipeline Pipeline => CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0);

    // The rule is the third line: "package authz", a blank line, then the rule.
    private static IReadOnlyDictionary<string, Module> Parse(string name, string rule)
    {
        var source = $"package authz\n\n{rule.Replace("\\\"", "\"", StringComparison.Ordinal)}\n";
        var (module, diagnostics) = AstLowerer.Lower(Parser.Instance.Parse(SourceText.From(source, name), new ParserOptions(RegoVersion.V1)));
        diagnostics.Should().BeEmpty($"module {name} must parse cleanly");
        return new Dictionary<string, Module>(StringComparer.Ordinal) { [name] = module! };
    }

    private static JsonNode LoadFixture(string file)
    {
        using var stream = typeof(TypeCheckerAndSchemasSteps).Assembly.GetManifestResourceStream($"schemas/{file}")
            ?? throw new InvalidOperationException($"Embedded schema fixture 'schemas/{file}' was not found.");
        return JsonNode.Parse(stream) ?? throw new InvalidOperationException($"Schema fixture '{file}' is null.");
    }

    private void Log(CompileResult compiled)
    {
        foreach (var e in compiled.Errors)
        {
            this.output.WriteLine($"{e.Code} {e.Location?.Row}: {e.Message} [{string.Join(" | ", e.Details)}]");
        }
    }
}
