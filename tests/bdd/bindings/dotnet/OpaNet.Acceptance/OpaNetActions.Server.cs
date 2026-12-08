// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.Server.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Stubs generated from tests/bdd/schema/actions.catalog.yaml (regenerate after a catalog edit; replace a stub when you implement it)

namespace OpaNet.Acceptance;

using Bdd.Suite.Actions;

/// <summary>OpaNet.Server (opanet run --server). Scope-gated: D6, PG-25.</summary>
public static partial class OpaNetActions
{
    /// <summary>Starts OpaNet.Server (opanet run --server) as a process or in-process with flags and config, and waits for /health.</summary>
    /// <remarks>
    /// <para>Action <c>server.start</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>name</c> (string, default server)</item>
    /// <item><c>mode</c> (string, default process)(one of process, inProcess)</item>
    /// <item><c>args</c> (array)</item>
    /// <item><c>config</c> (object)</item>
    /// <item><c>set</c> (object): --set overrides</item>
    /// <item><c>env</c> (object)</item>
    /// <item><c>waitForHealth</c> (string, default /health)</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>baseUrl</c>, <c>diagnosticUrl</c>, <c>unixSocket</c>, <c>pid</c>, <c>logPath</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? ServerStart(ActionRequest request) =>
        throw new NotImplementedException("server.start: not implemented in the C# binding yet (tests/bdd/README.md)");

    /// <summary>Sends one request to OpaNet.Server and records status, headers, body and the negotiated protocol.</summary>
    /// <remarks>
    /// <para>Action <c>server.request</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>name</c> (string, default server)</item>
    /// <item><c>method</c> (string, default GET)</item>
    /// <item><c>path</c> (string, required)</item>
    /// <item><c>query</c> (object)</item>
    /// <item><c>headers</c> (object)</item>
    /// <item><c>body</c> (string)</item>
    /// <item><c>json</c> (any)</item>
    /// <item><c>gzip</c> (boolean, default false)</item>
    /// <item><c>listener</c> (string, default main)(one of main, diagnostic, unix)</item>
    /// <item><c>protocol</c> (string, default http1)(one of http1, h2c, h2)</item>
    /// <item><c>tls</c> (object): { clientCert, clientKey, minVersion, maxVersion, cipherSuites }</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>status</c>, <c>headers</c>, <c>body</c>, <c>json</c>, <c>protocol</c>, <c>transportError</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? ServerRequest(ActionRequest request) =>
        throw new NotImplementedException("server.request: not implemented in the C# binding yet (tests/bdd/README.md)");

    /// <summary>Sends an interrupt or kill to OpaNet.Server and waits for it to exit.</summary>
    /// <remarks>
    /// <para>Action <c>server.signal</c> (not interruptible).</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>name</c> (string, default server)</item>
    /// <item><c>signal</c> (string, default interrupt)(one of interrupt, kill)</item>
    /// <item><c>waitSec</c> (integer, default 10)</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>exited</c>, <c>exitCode</c>, <c>elapsedMs</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? ServerSignal(ActionRequest request) =>
        throw new NotImplementedException("server.signal: not implemented in the C# binding yet (tests/bdd/README.md)");

    /// <summary>Reads OpaNet.Server's log (and console decision logs) and returns the matching lines and parsed JSON events.</summary>
    /// <remarks>
    /// <para>Action <c>server.logs</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>name</c> (string, default server)</item>
    /// <item><c>contains</c> (string)</item>
    /// <item><c>type</c> (string): Event type, such as openpolicyagent.org/decision_logs.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>count</c>, <c>lines</c>, <c>events</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? ServerLogs(ActionRequest request) =>
        throw new NotImplementedException("server.logs: not implemented in the C# binding yet (tests/bdd/README.md)");
}
