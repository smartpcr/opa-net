// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.Host.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance;

using Bdd.Suite.Actions;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Support;

/// <summary>The designer host: HTTP API and the /lsp WebSocket.</summary>
public static partial class OpaNetActions
{
    /// <summary>Starts the designer host, on TestServer (no socket) or as a published process on 127.0.0.1:0.</summary>
    /// <remarks>
    /// <para>Action <c>host.start</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>mode</c> (string, default testServer)(one of testServer, process)</item>
    /// <item><c>options</c> (object): Designer:* and Workspace:* settings, such as { "Designer:AllowNetworkBuiltins": true }.</item>
    /// <item><c>workspaceRoot</c> (string)</item>
    /// <item><c>env</c> (object)</item>
    /// <item><c>services</c> (object): Injected clock, http stub, telemetry listener (testServer only).</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>baseUrl</c>, <c>pid</c>, <c>workspaceRoot</c>, <c>started</c>, <c>error</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    public static object? HostStart(ActionRequest request) =>
        Invoke(request, () => HostDriver.For(request).Start(StepReader.For(request)));

    /// <summary>Sends one HTTP request to the designer host and records status, headers and body.</summary>
    /// <remarks>
    /// <para>Action <c>host.request</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>method</c> (string, default GET)</item>
    /// <item><c>path</c> (string, required)</item>
    /// <item><c>headers</c> (object)</item>
    /// <item><c>body</c> (string)</item>
    /// <item><c>json</c> (any)</item>
    /// <item><c>cancelAfterMs</c> (integer): Abort the client side after this delay.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>status</c>, <c>headers</c>, <c>body</c>, <c>json</c>, <c>durationMs</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    public static object? HostRequest(ActionRequest request) =>
        Invoke(request, () => HostDriver.For(request).Request(StepReader.For(request)));

    /// <summary>Sends a JSON-RPC request or notification over the host's /lsp WebSocket and records the reply and notifications.</summary>
    /// <remarks>
    /// <para>Action <c>host.lsp</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>session</c> (string, default s1)</item>
    /// <item><c>method</c> (string, required)</item>
    /// <item><c>params</c> (any)</item>
    /// <item><c>notification</c> (boolean, default false)</item>
    /// <item><c>waitForNotification</c> (string): Wait until a notification of this method arrives, such as textDocument/publishDiagnostics.</item>
    /// <item><c>waitForNotificationCount</c> (integer, default 1): How many waitForNotification notifications, sent after this message, to wait for; the language server publishes syntax diagnostics at once and compile diagnostics in a second publish.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>result</c>, <c>error</c>, <c>notifications</c>, <c>waited</c>, <c>closeCode</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    public static object? HostLsp(ActionRequest request) =>
        Invoke(request, () => HostDriver.For(request).Lsp(StepReader.For(request)));

    /// <summary>Stops the designer host gracefully or kills it, and records how it exited.</summary>
    /// <remarks>
    /// <para>Action <c>host.stop</c> (not interruptible).</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>mode</c> (string, default graceful)(one of graceful, kill)</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>exitCode</c>, <c>durationMs</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    public static object? HostStop(ActionRequest request) =>
        Invoke(request, () => HostDriver.For(request).Stop(StepReader.For(request)));
}
