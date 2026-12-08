// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.Golden.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Stubs generated from tests/bdd/schema/actions.catalog.yaml (regenerate after a catalog edit; replace a stub when you implement it)

namespace OpaNet.Acceptance;

using Bdd.Suite.Actions;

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
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? GoldenCompare(ActionRequest request) =>
        throw new NotImplementedException("golden.compare: not implemented in the C# binding yet (tests/bdd/README.md)");
}
