// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.Cli.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Stubs generated from tests/bdd/schema/actions.catalog.yaml (regenerate after a catalog edit; replace a stub when you implement it)

namespace OpaNet.Acceptance;

using Bdd.Suite.Actions;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Support;

/// <summary>The opanet command line, run in-process through CliApp.</summary>
public static partial class OpaNetActions
{
    /// <summary>Runs an opanet command in-process through CliApp and records exit code, stdout and stderr.</summary>
    /// <remarks>
    /// <para>Action <c>cli.run</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>args</c> (array, required)</item>
    /// <item><c>stdin</c> (string)</item>
    /// <item><c>env</c> (object)</item>
    /// <item><c>cwd</c> (string)</item>
    /// <item><c>services</c> (object): Injected seams for CliApp, as engine.build services, plus { timeProvider: fake, advanceTimeMs }.</item>
    /// <item><c>customBuiltins</c> (array): Test builtins registered for this run, as engine.build customBuiltins.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>exitCode</c>, <c>stdout</c>, <c>stderr</c>, <c>json</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    public static object? CliRun(ActionRequest request) => Invoke(request, () =>
    {
        var step = StepReader.For(request);
        return new CliDriver(AcceptanceRun.Of(request).For(request), ServiceSeams.Default()).Run(step);
    });

    /// <summary>Starts an opanet command in-process in the background, for commands that keep running such as test --watch.</summary>
    /// <remarks>
    /// <para>Action <c>cli.start</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>name</c> (string, default cli)</item>
    /// <item><c>args</c> (array, required)</item>
    /// <item><c>env</c> (object)</item>
    /// <item><c>cwd</c> (string)</item>
    /// <item><c>services</c> (object): Injected seams for CliApp, as engine.build services, plus { timeProvider: fake }.</item>
    /// <item><c>customBuiltins</c> (array)</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>name</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? CliStart(ActionRequest request) =>
        throw new NotImplementedException("cli.start: not implemented in the C# binding yet (tests/bdd/README.md)");

    /// <summary>Waits until a background opanet command's output matches, then returns its output so far.</summary>
    /// <remarks>
    /// <para>Action <c>cli.output</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>name</c> (string, default cli)</item>
    /// <item><c>waitFor</c> (string): Regular expression to wait for in stdout or stderr.</item>
    /// <item><c>occurrences</c> (integer, default 1): Wait until waitFor matched this many times in total.</item>
    /// <item><c>advanceTimeMs</c> (integer): Advance the injected fake time by this much before waiting.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>stdout</c>, <c>stderr</c>, <c>matches</c>, <c>runs</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? CliOutput(ActionRequest request) =>
        throw new NotImplementedException("cli.output: not implemented in the C# binding yet (tests/bdd/README.md)");

    /// <summary>Cancels a background opanet command and records how long it took to stop and its exit code.</summary>
    /// <remarks>
    /// <para>Action <c>cli.stop</c> (not interruptible).</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>name</c> (string, default cli)</item>
    /// <item><c>waitSec</c> (integer, default 5)</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>stopped</c>, <c>exitCode</c>, <c>elapsedMs</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? CliStop(ActionRequest request) =>
        throw new NotImplementedException("cli.stop: not implemented in the C# binding yet (tests/bdd/README.md)");
}
