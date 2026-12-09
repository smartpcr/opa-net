// -----------------------------------------------------------------------
// <copyright file="CompileDriver.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using Bdd.Suite.Model;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;

/// <summary>
/// <c>compile.check</c> over <c>CompilerPipeline</c>, without building an engine (architecture 2.6). Parse, schema and
/// compile errors are capture data. <c>strict</c> and <c>unsafeBuiltins</c> fail the step: the pipeline has no strict
/// mode and <c>CheckUnsafeBuiltins</c> is still a placeholder stage (F-13, PG-18).
/// </summary>
public sealed class CompileDriver : AcceptanceDriver
{
    /// <summary>The product stage that will honour <c>strict</c> and <c>unsafeBuiltins</c>.</summary>
    public const string UnsupportedOwner = "PG-18";

    private readonly IProductHost product;

    /// <summary>Initializes a new instance of the <see cref="CompileDriver"/> class.</summary>
    /// <param name="context">The case.</param>
    /// <param name="seams">The deterministic services.</param>
    /// <param name="product">The product; <see cref="ProductLoadContext.Host"/> when <see langword="null"/>.</param>
    public CompileDriver(AcceptanceCase context, ServiceSeams seams, IProductHost? product = null)
        : base(context, seams)
    {
        this.product = product ?? ProductLoadContext.Host;
    }

    /// <summary>Runs <c>compile.check</c>.</summary>
    /// <param name="step">The step.</param>
    /// <returns>The capture: <c>ok, errors, errorCount, requiredBuiltins, stages</c>.</returns>
    public OrderedMap Check(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        step.Unsupported("strict", UnsupportedOwner).Unsupported("unsafeBuiltins", UnsupportedOwner);
        var spec = new CompileSpec(
            this.ReadModules(step),
            RegoVersion(step),
            this.ReadCapabilities(step),
            this.ReadSchemas(step),
            step.Bool("printStatements") ?? false,
            step.Text("stopAfter"),
            step.Text("query"));

        var outcome = this.product.Compile(spec);
        return CaptureBuilder.For(step.Action)
            .Set("ok", outcome.Errors.Count == 0)
            .Errors(outcome.Errors)
            .Set("errorCount", (long)outcome.Errors.Count)
            .Set("requiredBuiltins", outcome.RequiredBuiltins.Cast<object?>().ToList())
            .Set("stages", outcome.Stages.Cast<object?>().ToList())
            .Build();
    }

    private List<ModuleSource> ReadModules(StepReader step)
    {
        var modules = new List<ModuleSource>();
        if (step.Map("modules") is { } map)
        {
            foreach (var name in map.Keys)
            {
                modules.Add(new ModuleSource(name, map.Value(name) as string
                    ?? throw step.Fail($"parameter 'modules.{name}' must be the module's Rego source")));
            }
        }

        foreach (var path in step.TextList("modulePaths") ?? [])
        {
            var full = this.ResolvePath(step, "modulePaths", path);
            if (!File.Exists(full))
            {
                throw step.Fail($"parameter 'modulePaths': {full} does not exist");
            }

            modules.Add(new ModuleSource(path, File.ReadAllText(full)));
        }

        return modules;
    }

    // supported and v1.23.0 name the built-in profiles; anything else is a capabilities file.
    private string? ReadCapabilities(StepReader step)
    {
        var capabilities = step.Text("capabilities");
        if (capabilities is null or "supported" or "v1.23.0" or "1.23.0")
        {
            return capabilities;
        }

        var full = this.ResolvePath(step, "capabilities", capabilities);
        return File.Exists(full) ? File.ReadAllText(full) : throw step.Fail($"parameter 'capabilities': {full} does not exist");
    }

    // A map of reference to schema (an inline object, or the path of a schema file), or the path of a schema file
    // (the input schema) or a directory of them (schema.<relative path>), as opa's --schema reads it.
    private List<KeyValuePair<string, string>> ReadSchemas(StepReader step)
    {
        if (!step.Has("schemas"))
        {
            return [];
        }

        var raw = step.Request.Step!.Value("schemas");
        switch (raw)
        {
            case OrderedMap map:
                return [.. map.Keys.Select(reference => KeyValuePair.Create(reference, map.Value(reference) switch
                {
                    string path => this.ReadFile(step, $"schemas.{reference}", path),
                    var schema => JsonText.Write(schema, $"{step.Action}.schemas.{reference}"),
                }))];
            case string path:
                var full = this.ResolvePath(step, "schemas", path);
                if (Directory.Exists(full))
                {
                    return [.. Directory.EnumerateFiles(full, "*.json", SearchOption.AllDirectories)
                        .Order(StringComparer.Ordinal)
                        .Select(file => KeyValuePair.Create(
                            Path.ChangeExtension(Path.GetRelativePath(full, file), null)!.Replace('\\', '.').Replace('/', '.'),
                            File.ReadAllText(file)))];
                }

                return [KeyValuePair.Create("input", this.ReadFile(step, "schemas", path))];
            default:
                throw step.Fail("parameter 'schemas' must be a map of reference to schema, or a schema file or directory path");
        }
    }

    private string ReadFile(StepReader step, string name, string path)
    {
        var full = this.ResolvePath(step, name, path);
        return File.Exists(full) ? File.ReadAllText(full) : throw step.Fail($"parameter '{name}': {full} does not exist");
    }
}
