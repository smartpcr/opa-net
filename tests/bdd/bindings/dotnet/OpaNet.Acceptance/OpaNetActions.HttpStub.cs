// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.HttpStub.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance;

using Bdd.Suite.Actions;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Support;

/// <summary>Loopback HTTP stubs on 127.0.0.1:0 (LoopbackHttpFixture).</summary>
public static partial class OpaNetActions
{
    /// <summary>Starts a loopback HTTP(S) server on 127.0.0.1:0 that answers scripted routes and records every request.</summary>
    /// <remarks>
    /// <para>Action <c>httpstub.start</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>name</c> (string, default stub)</item>
    /// <item><c>routes</c> (array, required)</item>
    /// <item><c>tls</c> (object): { cert, key } from fixture.certificates.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>name</c>, <c>url</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    public static object? HttpStubStart(ActionRequest request) =>
        Invoke(request, () => HttpStubDriver.For(request).Start(StepReader.For(request)));

    /// <summary>Returns the requests a loopback stub received.</summary>
    /// <remarks>
    /// <para>Action <c>httpstub.requests</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>name</c> (string, default stub)</item>
    /// <item><c>path</c> (string): Only requests to this path.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>count</c>, <c>requests</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    public static object? HttpStubRequests(ActionRequest request) =>
        Invoke(request, () => HttpStubDriver.For(request).Requests(StepReader.For(request)));

    /// <summary>Replaces the routes of a running stub, such as publishing a new bundle revision.</summary>
    /// <remarks>
    /// <para>Action <c>httpstub.update</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>name</c> (string, default stub)</item>
    /// <item><c>routes</c> (array, required)</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>ok</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    public static object? HttpStubUpdate(ActionRequest request) =>
        Invoke(request, () => HttpStubDriver.For(request).Update(StepReader.For(request)));
}
