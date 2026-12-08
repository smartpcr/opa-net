// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.Conformance.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Stubs generated from tests/bdd/schema/actions.catalog.yaml (regenerate after a catalog edit; replace a stub when you implement it)

namespace OpaNet.Acceptance;

using Bdd.Suite.Actions;

/// <summary>The vendored OPA 1.23.0 conformance corpus.</summary>
public static partial class OpaNetActions
{
    /// <summary>Runs vendored corpus cases through the facade and records the counts the conformance gate reports.</summary>
    /// <remarks>
    /// <para>Action <c>conformance.run</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>categories</c> (array): Corpus directory names, such as jwtdecodeverify.</item>
    /// <item><c>cases</c> (array): Case ids, file#note.</item>
    /// <item><c>all</c> (boolean, default false)</item>
    /// <item><c>builtinPackages</c> (array)</item>
    /// <item><c>ignoreExclusions</c> (boolean, default false)</item>
    /// <item><c>now</c> (string): Clock for cases that depend on time.</item>
    /// <item><c>source</c> (string, default corpus)(one of corpus, compilecases, scheduler, authz, integration)</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>fileCount</c>, <c>caseCount</c>, <c>pass</c>, <c>fail</c>, <c>excluded</c>, <c>unsupported</c>, <c>errorTextCases</c>, <c>errorTextPass</c>, <c>failures</c>, <c>missingBuiltins</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? ConformanceRun(ActionRequest request) =>
        throw new NotImplementedException("conformance.run: not implemented in the C# binding yet (tests/bdd/README.md)");
}
