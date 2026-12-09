// -----------------------------------------------------------------------
// <copyright file="EngineEntry.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using Bdd.Suite.Model;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;

/// <summary>
/// A named engine of a case (architecture 2.6), kept in <see cref="Hosting.AcceptanceCase.Items"/> under
/// <see cref="KeyOf"/> and pushed on the case's resource stack as <c>engine &lt;name&gt;</c>. A rebuild under the same
/// name disposes the previous entry and the new one gets the next <see cref="Version"/>.
/// </summary>
public sealed class EngineEntry : IAsyncDisposable
{
    /// <summary>Initializes a new instance of the <see cref="EngineEntry"/> class.</summary>
    /// <param name="name">The engine name.</param>
    /// <param name="version">1 for the first build under <paramref name="name"/>.</param>
    /// <param name="engine">The engine, or <see langword="null"/> when the build failed.</param>
    /// <param name="buildErrors">Why the build failed.</param>
    /// <param name="seams">The services the engine's builtins run against.</param>
    /// <param name="options">The honoured options, as <c>engine.inspect what: options</c> echoes them.</param>
    /// <param name="leftBehind">The activity mark and thread baseline taken before the build.</param>
    /// <param name="probe">Records the entries into the engine's test builtins; <see langword="null"/> when it has none.</param>
    public EngineEntry(string name, int version, IProductEngine? engine, IReadOnlyList<ProductError> buildErrors, ServiceSeams seams, OrderedMap options, LeftBehindProbe leftBehind, TestBuiltinProbe? probe = null)
    {
        this.Name = name;
        this.Version = version;
        this.Engine = engine;
        this.BuildErrors = buildErrors;
        this.Seams = seams;
        this.Options = options;
        this.LeftBehind = leftBehind;
        this.Probe = probe;
    }

    /// <summary>Gets the engine name.</summary>
    public string Name { get; }

    /// <summary>Gets the build number under <see cref="Name"/>.</summary>
    public int Version { get; }

    /// <summary>Gets the engine, or <see langword="null"/> when the build failed.</summary>
    public IProductEngine? Engine { get; }

    /// <summary>Gets why the build failed.</summary>
    public IReadOnlyList<ProductError> BuildErrors { get; }

    /// <summary>Gets the services, including the print sink <c>engine.eval</c> reads <c>printOutput</c> from.</summary>
    public ServiceSeams Seams { get; }

    /// <summary>Gets the honoured options.</summary>
    public OrderedMap Options { get; }

    /// <summary>Gets what <c>engine.dispose</c> measures the activities and threads left behind against.</summary>
    public LeftBehindProbe LeftBehind { get; }

    /// <summary>Gets the entries into the engine's test builtins (D-17 (b)), or <see langword="null"/> when it has none.</summary>
    public TestBuiltinProbe? Probe { get; }

    /// <summary>Gets a value indicating whether an evaluation is still running.</summary>
    public bool StillRunning => this.Engine?.RunningEvaluations > 0;

    /// <summary>Returns the <see cref="Hosting.AcceptanceCase.Items"/> key of an engine.</summary>
    public static string KeyOf(string name) => "engine:" + name;

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        this.Probe?.Dispose();
        this.Engine?.Dispose();
        return ValueTask.CompletedTask;
    }
}
