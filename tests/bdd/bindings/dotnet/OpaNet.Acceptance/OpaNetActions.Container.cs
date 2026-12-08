// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.Container.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Stubs generated from tests/bdd/schema/actions.catalog.yaml (regenerate after a catalog edit; replace a stub when you implement it)

namespace OpaNet.Acceptance;

using Bdd.Suite.Actions;

/// <summary>Third-party containers for the parity-containers CI job.</summary>
public static partial class OpaNetActions
{
    /// <summary>Starts a third-party container (registry, collector, database, Solr, kind) with Testcontainers; CI job parity-containers only.</summary>
    /// <remarks>
    /// <para>Action <c>container.start</c> (not interruptible).</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>name</c> (string, required)</item>
    /// <item><c>image</c> (string, required): Pinned by digest.</item>
    /// <item><c>ports</c> (array)</item>
    /// <item><c>env</c> (object)</item>
    /// <item><c>waitFor</c> (string): A log line or http path that means ready.</item>
    /// <item><c>seed</c> (string): A fixture to load after start, such as a SQL script.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>name</c>, <c>endpoints</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? ContainerStart(ActionRequest request) =>
        throw new NotImplementedException("container.start: not implemented in the C# binding yet (tests/bdd/README.md)");

    /// <summary>Runs a command inside a started container and records its output.</summary>
    /// <remarks>
    /// <para>Action <c>container.exec</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>name</c> (string, required)</item>
    /// <item><c>command</c> (array, required)</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>exitCode</c>, <c>stdout</c>, <c>json</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? ContainerExec(ActionRequest request) =>
        throw new NotImplementedException("container.exec: not implemented in the C# binding yet (tests/bdd/README.md)");
}
