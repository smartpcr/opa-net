// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.Bench.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Stubs generated from tests/bdd/schema/actions.catalog.yaml (regenerate after a catalog edit; replace a stub when you implement it)

namespace OpaNet.Acceptance;

using Bdd.Suite.Actions;

/// <summary>BenchmarkDotNet runs (informational, NG-8).</summary>
public static partial class OpaNetActions
{
    /// <summary>Runs BenchmarkDotNet benchmarks from tests/OpaNet.Benchmarks and records the report (informational, NG-8).</summary>
    /// <remarks>
    /// <para>Action <c>bench.run</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>filter</c> (string, required)</item>
    /// <item><c>job</c> (string, default short)(one of dry, short, default)</item>
    /// <item><c>args</c> (array)</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>reportPath</c>, <c>benchmarks</c>, <c>decisionsCorrect</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? BenchRun(ActionRequest request) =>
        throw new NotImplementedException("bench.run: not implemented in the C# binding yet (tests/bdd/README.md)");
}
