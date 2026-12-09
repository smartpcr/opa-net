// -----------------------------------------------------------------------
// <copyright file="ProductBridgeHost.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.ProductBridge;

using System.Text.Json.Nodes;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;
using OpaNet.Rego;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Pipeline;
using OpaNet.Rego.Compiler.Types;
using OpaNet.Rego.Syntax;

/// <summary>
/// <see cref="IProductHost"/> over the product APIs, created by <c>ProductLoadContext</c> (architecture 2.6, lines
/// 459-461): <c>syntax.parse</c> over <see cref="Parser"/> and <see cref="AstLowerer"/>, <c>syntax.format</c> over
/// <see cref="Formatter"/>, <c>compile.check</c> over <see cref="CompilerPipeline"/>, and <c>engine.*</c> over
/// <see cref="RegoEngineBuilder"/> with the case's services adapted by <see cref="SeamsAdapter"/>.
/// </summary>
public sealed partial class ProductBridgeHost : IProductHost
{
    // compile.check's query is parsed as the body of a rule, as RegoEngine.Prepare does, so it gets the module grammar.
    private const string QueryFile = "query";
    private const string QueryRule = "__r";
    private const string QueryPrefix = "package __q\n" + QueryRule + " if {\n";
    private const int QueryPrefixRows = 2;

    /// <inheritdoc/>
    public ParseOutcome Parse(ParseSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var tree = ParseTree(spec.Source, spec.RegoVersion);
        var (module, diagnostics) = AstLowerer.Lower(tree);
        var errors = ErrorsOf(diagnostics);
        string? ast = null;
        if (errors.Count == 0 && module is not null)
        {
            var node = JsonNode.Parse(AstJsonWriter.Write(module, spec.IncludeLocations))!;
            if (!spec.IncludeComments && node is JsonObject root)
            {
                root.Remove("comments");
            }

            ast = node.ToJsonString();
        }

        var errorNodes = tree.Root.DescendantNodesAndSelf().Count(n => n.Kind == SyntaxKind.ErrorNode);
        return new ParseOutcome(errors, ast, tree.ToFullString() == spec.Source.Text, errorNodes);
    }

    /// <inheritdoc/>
    public FormatOutcome Format(FormatSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var tree = ParseTree(spec.Source, spec.RegoVersion);
        var errors = ErrorsOf(tree.Diagnostics);
        var formatted = FormatOnce(tree, spec.StartLine, spec.EndLine);

        // Idempotence of the same operation: a range format is checked by formatting the same range again.
        var again = FormatOnce(ParseTree(spec.Source with { Text = formatted }, spec.RegoVersion), spec.StartLine, spec.EndLine);
        return new FormatOutcome(formatted, again == formatted, errors);
    }

    /// <inheritdoc/>
    public CompileOutcome Compile(CompileSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var modules = new Dictionary<string, Module>(StringComparer.Ordinal);
        var errors = new List<Diagnostic>();
        foreach (var source in spec.Modules)
        {
            var (module, diagnostics) = AstLowerer.Lower(ParseTree(source, spec.RegoVersion));
            var moduleErrors = diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
            errors.AddRange(moduleErrors);
            if (moduleErrors.Count == 0 && module is not null)
            {
                modules[source.Path] = module;
            }
        }

        var schemas = BuildSchemas(spec.Schemas, errors);
        if (errors.Count > 0)
        {
            return new CompileOutcome(ToProductErrors(errors), [], []);
        }

        var pipeline = CompilerPipeline.CreateDefault(ResolveCapabilities(spec.Capabilities))
            .WithPrintStatements(spec.PrintStatements)
            .WithSchemas(schemas)
            .WithTypeCheckAnnotations(true);
        if (spec.StopAfter is { } stopAfter)
        {
            pipeline = pipeline.StopAfter(stopAfter);
        }

        var compiled = pipeline.Compile(modules);
        errors.AddRange(compiled.Errors);
        if (spec.Query is { } query && compiled.Success)
        {
            errors.AddRange(CompileQuery(compiled, query, spec.RegoVersion));
        }

        return new CompileOutcome(
            ToProductErrors(errors),
            compiled.RequiredCapabilities?.Builtins ?? [],
            compiled.ExecutedStages);
    }

    private static SyntaxTree ParseTree(ModuleSource source, int regoVersion) =>
        Parser.Instance.Parse(SourceText.From(source.Text, source.Path), new ParserOptions(ToRegoVersion(regoVersion)));

    private static string FormatOnce(SyntaxTree tree, int? startLine, int? endLine)
    {
        if (startLine is not { } start)
        {
            return Formatter.Format(tree);
        }

        var source = tree.Source;
        var first = Math.Clamp(start - 1, 0, source.LineCount - 1);
        var last = Math.Clamp((endLine ?? start) - 1, first, source.LineCount - 1);
        var span = TextSpan.FromBounds(source.GetLineSpan(first).Start, source.GetLineSpan(last).End);
        return source.WithChanges(Formatter.FormatRange(tree, span)).Text;
    }

    private static RegoVersion ToRegoVersion(int version) => version switch
    {
        1 => RegoVersion.V1,
        2 => RegoVersion.V2,
        _ => throw new ArgumentOutOfRangeException(nameof(version), version, "OpaNet parses Rego v1 and v2 only"),
    };

    private static Capabilities ResolveCapabilities(string? capabilities)
    {
        switch (capabilities)
        {
            case null or "supported":
                // A sentinel the engine resolves to the builtins its registry implements (C-12); do the same.
                return RegoEngineBuilder.SupportedCapabilities();
            case "v1.23.0" or "1.23.0":
                return Capabilities.Opa_1_23_0;
            default:
                using (var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(capabilities)))
                {
                    return Capabilities.Load(stream);
                }
        }
    }

    // As RegoEngineBuilder.AddSchema: a reference names schema.<reference>, and the input schema also types input.
    private static SchemaSet? BuildSchemas(IReadOnlyList<KeyValuePair<string, string>> schemas, List<Diagnostic> errors)
    {
        if (schemas.Count == 0)
        {
            return null;
        }

        var set = new SchemaSet();
        foreach (var (reference, json) in schemas)
        {
            var path = reference == "schema" || reference.StartsWith("schema.", StringComparison.Ordinal) ? reference : "schema." + reference;
            try
            {
                set.Add(path, json);
                if (path == "schema.input")
                {
                    set.Add("schema", json);
                }
            }
            catch (SchemaException e)
            {
                errors.Add(Diagnostic.Error(DiagnosticCodes.TypeError, e.Message));
            }
        }

        return set;
    }

    private static IEnumerable<Diagnostic> CompileQuery(CompileResult compiled, string query, int regoVersion)
    {
        var tree = ParseTree(new ModuleSource(QueryFile, QueryPrefix + query + "\n}\n"), regoVersion);
        var (wrapper, diagnostics) = AstLowerer.Lower(tree);
        var errors = diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(RebaseQuery).ToList();
        if (errors.Count > 0)
        {
            return errors;
        }

        if (wrapper is not { Rules: [{ Else: null, Head.Name: QueryRule } rule] })
        {
            return [Diagnostic.Error(DiagnosticCodes.ParseError, "query must be a rule body")];
        }

        return new QueryCompiler(compiled).Compile(rule.Body).Errors.Select(RebaseQuery);
    }

    private static Diagnostic RebaseQuery(Diagnostic diagnostic) =>
        diagnostic.Location is { } location
            ? diagnostic with { Location = location with { Row = Math.Max(1, location.Row - QueryPrefixRows) } }
            : diagnostic;

    private static List<ProductError> ErrorsOf(IEnumerable<Diagnostic> diagnostics) =>
        ToProductErrors(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

    private static List<ProductError> ToProductErrors(IEnumerable<Diagnostic> diagnostics) =>
        [.. diagnostics.Select(d => new ProductError(d.Code, d.Message, d.Location?.File, d.Location?.Row, d.Location?.Col, d.Details))];
}
