// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.Golden.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance;

using Bdd.Suite.Actions;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Support;

/// <summary>Comparison with committed opa 1.23.0 goldens.</summary>
public static partial class OpaNetActions
{
    /// <summary>Compares a captured output with the committed golden that real opa 1.23.0 produced for the same input.</summary>
    /// <remarks>
    /// <para>Action <c>golden.compare</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>kind</c> (string, required)(one of parse, fmt, eval, cli, check, build, inspect, deps, capabilities, trace, test, coverage, plan, partial, lsp, bundle, differential, error)</item>
    /// <item><c>name</c> (string, required): The golden's name within its kind.</item>
    /// <item><c>actual</c> (any, required): Usually ${capture.&lt;step&gt;.stdout} or a captured value.</item>
    /// <item><c>normalize</c> (array)</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>match</c>, <c>diff</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    public static object? GoldenCompare(ActionRequest request) => Invoke(request, () =>
    {
        var step = StepReader.For(request);
        return new GoldenDriver(AcceptanceRun.Of(request).For(request), ServiceSeams.Default()).Compare(step);
    });
}
