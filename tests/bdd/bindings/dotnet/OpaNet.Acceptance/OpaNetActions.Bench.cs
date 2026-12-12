// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.Bench.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance;

using Bdd.Suite.Actions;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Support;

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
    public static object? BenchRun(ActionRequest request) => Invoke(request, () =>
    {
        var step = StepReader.For(request);
        var run = AcceptanceRun.Of(request);
        var context = run.For(request);
        var folder = context.Workspace ?? run.CreateWorkspace(context).Path;
        return new BenchDriver(context, ServiceSeams.Default(), folder).Run(step);
    });
}
