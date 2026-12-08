// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.Telemetry.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Stubs generated from tests/bdd/schema/actions.catalog.yaml (regenerate after a catalog edit; replace a stub when you implement it)

namespace OpaNet.Acceptance;

using Bdd.Suite.Actions;

/// <summary>ActivitySource and Meter listeners, and an in-test OTLP collector.</summary>
public static partial class OpaNetActions
{
    /// <summary>Starts an ActivityListener and MeterListener on OpaNet's sources, or an in-test OTLP collector on 127.0.0.1:0.</summary>
    /// <remarks>
    /// <para>Action <c>telemetry.listen</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>name</c> (string, default telemetry)</item>
    /// <item><c>sources</c> (array, default ['OpaNet.Rego'])</item>
    /// <item><c>otlp</c> (string, default none)(one of none, grpc, http)</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>name</c>, <c>endpoint</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? TelemetryListen(ActionRequest request) =>
        throw new NotImplementedException("telemetry.listen: not implemented in the C# binding yet (tests/bdd/README.md)");

    /// <summary>Returns the spans and measurements a listener received so far.</summary>
    /// <remarks>
    /// <para>Action <c>telemetry.collect</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>name</c> (string, default telemetry)</item>
    /// <item><c>span</c> (string): Only spans with this name.</item>
    /// <item><c>instrument</c> (string): Only measurements of this instrument.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>spans</c>, <c>spanCount</c>, <c>measurements</c>, <c>measurementCount</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? TelemetryCollect(ActionRequest request) =>
        throw new NotImplementedException("telemetry.collect: not implemented in the C# binding yet (tests/bdd/README.md)");
}
