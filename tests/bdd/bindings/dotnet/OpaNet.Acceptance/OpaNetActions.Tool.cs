// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.Tool.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Stubs generated from tests/bdd/schema/actions.catalog.yaml (regenerate after a catalog edit; replace a stub when you implement it)

namespace OpaNet.Acceptance;

using Bdd.Suite.Actions;

/// <summary>The packed opanet .NET tool, installed offline and run as a process.</summary>
public static partial class OpaNetActions
{
    /// <summary>Installs the opanet tool from ./packages with the offline NuGet config (no other source is consulted).</summary>
    /// <remarks>
    /// <para>Action <c>tool.install</c> (not interruptible).</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>packagesDir</c> (string, default ./packages)</item>
    /// <item><c>version</c> (string): A specific version; the newest in the folder by default.</item>
    /// <item><c>toolPath</c> (string): Install folder; a workspace folder by default.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>toolPath</c>, <c>version</c>, <c>exitCode</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? ToolInstall(ActionRequest request) =>
        throw new NotImplementedException("tool.install: not implemented in the C# binding yet (tests/bdd/README.md)");

    /// <summary>Runs the installed opanet tool as its own process and records exit code, stdout and stderr.</summary>
    /// <remarks>
    /// <para>Action <c>tool.run</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>args</c> (array, required)</item>
    /// <item><c>stdin</c> (string)</item>
    /// <item><c>env</c> (object)</item>
    /// <item><c>cwd</c> (string)</item>
    /// <item><c>toolPath</c> (string)</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>exitCode</c>, <c>stdout</c>, <c>stderr</c>, <c>json</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? ToolRun(ActionRequest request) =>
        throw new NotImplementedException("tool.run: not implemented in the C# binding yet (tests/bdd/README.md)");

    /// <summary>Uninstalls the opanet tool from a tool path.</summary>
    /// <remarks>
    /// <para>Action <c>tool.uninstall</c> (not interruptible).</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>toolPath</c> (string, required)</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>removed</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? ToolUninstall(ActionRequest request) =>
        throw new NotImplementedException("tool.uninstall: not implemented in the C# binding yet (tests/bdd/README.md)");
}
