// -----------------------------------------------------------------------
// <copyright file="FakeActionRequest.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using Bdd.Suite.Tracing;
using OpaNet.Acceptance.Hosting;

/// <summary>
/// Builds the <see cref="ActionRequest"/> a handler or driver receives (AD-13) from a step written as YAML, so a unit
/// test exercises the same value types the suite loader produces (<c>long</c>, <c>double</c>, <see cref="OrderedMap"/>,
/// <c>List&lt;object&gt;</c>).
/// </summary>
public static class FakeActionRequest
{
    /// <summary>The suite name of every fake request.</summary>
    public const string Suite = "fake";

    /// <summary>Returns a request for <paramref name="action"/> whose step holds the parameters in <paramref name="yaml"/>.</summary>
    /// <param name="action">The action name.</param>
    /// <param name="yaml">The step's parameters as a YAML mapping; empty for none.</param>
    /// <param name="run">The run handed back as <see cref="ActionRequest.State"/>; a fresh one when omitted.</param>
    /// <param name="caseName">The case the step belongs to.</param>
    /// <param name="cancellation">The step's cancellation token.</param>
    public static ActionRequest For(string action, string yaml = "", AcceptanceRun? run = null, string caseName = "case", CancellationToken cancellation = default) => new()
    {
        Step = Step(action, yaml),
        Action = action,
        Ref = new StepRef { Id = "steps/0", Phase = "steps", Suite = Suite, Case = caseName, ExamplesRow = CaseKey.NoExamplesRow },
        State = run ?? NewRun(),
        Cancellation = cancellation,
    };

    /// <summary>Returns a run rooted at the test output folder.</summary>
    /// <param name="fsRoot">The file-system sandbox root, or <see langword="null"/>.</param>
    public static AcceptanceRun NewRun(string? fsRoot = null) =>
        new(AppContext.BaseDirectory, Path.Combine(AppContext.BaseDirectory, "packages"), fsRoot);

    private static OrderedMap Step(string action, string yaml)
    {
        var step = string.IsNullOrWhiteSpace(yaml) ? new OrderedMap() : (OrderedMap)SuiteDocument.Load(yaml).Value!;
        var result = new OrderedMap();
        result.Set("action", action);
        foreach (var key in step.Keys)
        {
            result.Set(key, step.Value(key));
        }

        return result;
    }
}
