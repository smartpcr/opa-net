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
    /// <returns>The capture: <c>ok, errors, errorCount, requiredBuiltins, stages, report</c>.</returns>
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
            .Set("report", Report(outcome.Errors, spec.Modules))
            .Build();
    }

    /// <summary>
    /// Returns <paramref name="errors"/> as <c>opa check --format json</c> writes its report (D-29 (c)):
    /// <c>{ "errors": [{ message, code, location: { file, row, col }, details: { line, idx } }] }</c>. <c>location</c>
    /// is written only when the error has one; <c>details</c> only for a located <c>rego_parse_error</c> whose module is
    /// in <paramref name="modules"/>, with that module's source line at <c>row</c> (no line terminator) and
    /// <c>idx = col - 1</c>, as opa's <c>ParserErrorDetail</c>. No errors give <c>{ "errors": [] }</c>.
    /// </summary>
    /// <param name="errors">The diagnostics, as <c>errors</c> records them.</param>
    /// <param name="modules">The compiled modules, by the file name diagnostics report.</param>
    /// <returns>The report.</returns>
    public static OrderedMap Report(IReadOnlyList<ProductError> errors, IReadOnlyList<ModuleSource> modules)
    {
        ArgumentNullException.ThrowIfNull(errors);
        ArgumentNullException.ThrowIfNull(modules);
        var list = new List<object?>(errors.Count);
        foreach (var error in errors)
        {
            var entry = new OrderedMap();
            entry.Set("message", error.Message);
            entry.Set("code", error.Code);
            if (error.File is not null || error.Row is not null || error.Col is not null)
            {
                var location = new OrderedMap();
                location.Set("file", error.File);
                location.Set("row", (long?)error.Row);
                location.Set("col", (long?)error.Col);
                entry.Set("location", location);
            }

            if (error.Code == "rego_parse_error" && error.Row is { } row && error.Col is { } col &&
                modules.FirstOrDefault(m => m.Path == error.File) is { } module &&
                SourceLine(module.Text, row) is { } line)
            {
                var details = new OrderedMap();
                details.Set("line", line);
                details.Set("idx", (long)(col - 1));
                entry.Set("details", details);
            }

            list.Add(entry);
        }

        var report = new OrderedMap();
        report.Set("errors", list);
        return report;
    }

    // The 1-based line of text without its terminator (\n or \r\n), or null past the end.
    private static string? SourceLine(string text, int row)
    {
        var lines = text.Split('\n');
        return row >= 1 && row <= lines.Length ? lines[row - 1].TrimEnd('\r') : null;
    }
}
