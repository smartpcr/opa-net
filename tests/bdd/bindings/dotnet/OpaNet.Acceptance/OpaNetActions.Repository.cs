// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.Repository.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Stubs generated from tests/bdd/schema/actions.catalog.yaml (regenerate after a catalog edit; replace a stub when you implement it)

namespace OpaNet.Acceptance;

using Bdd.Suite.Actions;

/// <summary>Static repository checks.</summary>
public static partial class OpaNetActions
{
    /// <summary>Runs a static repository check - test hygiene, parity map, API baseline, workflow guard, dependency audit - and records its findings.</summary>
    /// <remarks>
    /// <para>Action <c>repo.check</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>check</c> (string, required)(one of testHygiene, parityMap, apiBaseline, workflowGuard, vulnerabilities, catalogSync, exclusions, packages)</item>
    /// <item><c>args</c> (object)</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>ok</c>, <c>findings</c>, <c>findingCount</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? RepositoryCheck(ActionRequest request) =>
        throw new NotImplementedException("repo.check: not implemented in the C# binding yet (tests/bdd/README.md)");
}
