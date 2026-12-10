// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.Telemetry.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance;

using Bdd.Suite.Actions;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Support;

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
    public static object? TelemetryListen(ActionRequest request) =>
        Invoke(request, () => TelemetryDriver.For(request).Start(StepReader.For(request)));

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
    public static object? TelemetryCollect(ActionRequest request) =>
        Invoke(request, () => TelemetryDriver.For(request).Collect(StepReader.For(request)));
}
