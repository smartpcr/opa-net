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
}
