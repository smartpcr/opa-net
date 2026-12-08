// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.Load.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Stubs generated from tests/bdd/schema/actions.catalog.yaml (regenerate after a catalog edit; replace a stub when you implement it)

namespace OpaNet.Acceptance;

using Bdd.Suite.Actions;

/// <summary>Sustained load drivers (latency is information only, NG-8).</summary>
public static partial class OpaNetActions
{
    /// <summary>Drives sustained load at the engine, the designer host or OpaNet.Server and records counts and latency percentiles.</summary>
    /// <remarks>
    /// <para>Action <c>load.run</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>target</c> (string, required)(one of engine, host, server)</item>
    /// <item><c>engine</c> (string)</item>
    /// <item><c>query</c> (string)</item>
    /// <item><c>request</c> (object): For host or server: { method, path, json }.</item>
    /// <item><c>inputs</c> (array)</item>
    /// <item><c>expect</c> (any)</item>
    /// <item><c>parallelism</c> (integer, default 8)</item>
    /// <item><c>requests</c> (integer)</item>
    /// <item><c>durationSec</c> (integer)</item>
    /// <item><c>ratePerSec</c> (number)</item>
    /// <item><c>report</c> (string): CSV path to write per-interval figures to.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>total</c>, <c>ok</c>, <c>errors</c>, <c>mismatches</c>, <c>p50Ms</c>, <c>p99Ms</c>, <c>throughput</c>, <c>heapGrowthBytes</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? LoadRun(ActionRequest request) =>
        throw new NotImplementedException("load.run: not implemented in the C# binding yet (tests/bdd/README.md)");
}
