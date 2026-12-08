// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.Fuzz.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Stubs generated from tests/bdd/schema/actions.catalog.yaml (regenerate after a catalog edit; replace a stub when you implement it)

namespace OpaNet.Acceptance;

using Bdd.Suite.Actions;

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
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? FuzzRun(ActionRequest request) =>
        throw new NotImplementedException("fuzz.run: not implemented in the C# binding yet (tests/bdd/README.md)");
}
