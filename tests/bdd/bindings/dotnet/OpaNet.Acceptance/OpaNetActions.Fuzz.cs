// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.Fuzz.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance;

using Bdd.Suite.Actions;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Support;

/// <summary>Seeded fuzz targets and their regression inputs (PG-35).</summary>
public static partial class OpaNetActions
{
    /// <summary>Runs a seeded fuzz target for a fixed budget, or replays its saved inputs, and records crashes and findings.</summary>
    /// <remarks>
    /// <para>Action <c>fuzz.run</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>target</c> (string, required)(one of parser, compiler, evaluator, json, yaml, bundle, regex, jwt, crypto, jsonPatch, schema, dataPath, capabilities, designerOptions, hostApi, differential)</item>
    /// <item><c>seed</c> (integer, default 42)</item>
    /// <item><c>budget</c> (integer): Iterations; the gate budget by default.</item>
    /// <item><c>replay</c> (boolean, default false): Replay the committed crash and regression inputs only.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>iterations</c>, <c>crashes</c>, <c>timeouts</c>, <c>findings</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    public static object? FuzzRun(ActionRequest request) => Invoke(request, () =>
    {
        var step = StepReader.For(request);
        var run = AcceptanceRun.Of(request);
        return new FuzzDriver(run.For(request), ServiceSeams.Default(), run.RepoRoot).Run(step);
    });
}
