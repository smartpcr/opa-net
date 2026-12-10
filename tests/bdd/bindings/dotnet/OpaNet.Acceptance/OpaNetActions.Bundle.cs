// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.Bundle.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Stubs generated from tests/bdd/schema/actions.catalog.yaml (regenerate after a catalog edit; replace a stub when you implement it)

namespace OpaNet.Acceptance;

using Bdd.Suite.Actions;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Support;

/// <summary>Bundle reading, writing, signing and delta bundles (OpaNet.Bundles).</summary>
public static partial class OpaNetActions
{
    /// <summary>Writes a bundle folder or .tar.gz with OpaNet.Bundles' writer from files and a manifest.</summary>
    /// <remarks>
    /// <para>Action <c>bundle.write</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>output</c> (string, required)</item>
    /// <item><c>format</c> (string, default targz)(one of directory, targz)</item>
    /// <item><c>source</c> (string): A workspace folder to bundle.</item>
    /// <item><c>files</c> (object): Map of bundle path to content.</item>
    /// <item><c>manifest</c> (object): { revision, roots, rego_version, file_rego_versions, metadata }</item>
    /// <item><c>rawEntries</c> (array): Archive entries written as given, for malformed-archive cases: { name, content, type }.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>path</c>, <c>entries</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    public static object? BundleWrite(ActionRequest request) => Invoke(request, () =>
    {
        var step = StepReader.For(request);
        return new BundleDriver(AcceptanceRun.Of(request).For(request), ServiceSeams.Default()).Write(step);
    });

    /// <summary>Reads a bundle with OpaNet.Bundles, optionally verifying its signature, and records the result or the error.</summary>
    /// <remarks>
    /// <para>Action <c>bundle.read</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>path</c> (string, required)</item>
    /// <item><c>verificationKey</c> (string)</item>
    /// <item><c>keyId</c> (string)</item>
    /// <item><c>scope</c> (string)</item>
    /// <item><c>skipVerify</c> (boolean, default false)</item>
    /// <item><c>excludeFiles</c> (array)</item>
    /// <item><c>regoVersion</c> (integer)(one of 1, 2)</item>
    /// <item><c>sizeLimitBytes</c> (integer)</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>ok</c>, <c>error</c>, <c>manifest</c>, <c>data</c>, <c>modules</c>, <c>warnings</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="ActionException">A verifying read (<c>verificationKey</c> without <c>skipVerify: true</c>): not supported by OpaNet yet (PG-21).</exception>
    public static object? BundleRead(ActionRequest request) => Invoke(request, () =>
    {
        var step = StepReader.For(request);
        return new BundleDriver(AcceptanceRun.Of(request).For(request), ServiceSeams.Default()).Read(step);
    });

    /// <summary>Signs a bundle, writing .signatures.json as opa sign does.</summary>
    /// <remarks>
    /// <para>Action <c>bundle.sign</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>path</c> (string, required)</item>
    /// <item><c>signingKey</c> (string, required)</item>
    /// <item><c>alg</c> (string, default RS256)</item>
    /// <item><c>keyId</c> (string)</item>
    /// <item><c>claims</c> (object)</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>signaturesPath</c>, <c>files</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>Never.</returns>
    /// <exception cref="ActionException">Always: not supported by OpaNet yet (PG-21); never a fabricated result (R-12).</exception>
    public static object? BundleSign(ActionRequest request) => Invoke(request, () =>
    {
        var step = StepReader.For(request);
        throw BundleDriver.NotSupported(step.Action);
    });

    /// <summary>Applies a delta bundle's patch.json to a base bundle's data and records the result or the error.</summary>
    /// <remarks>
    /// <para>Action <c>bundle.applyDelta</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>base</c> (string, required)</item>
    /// <item><c>delta</c> (string, required)</item>
    /// <item><c>verification</c> (object): { keyId, publicKey, allowUnsignedDelta }</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>ok</c>, <c>error</c>, <c>data</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>Never.</returns>
    /// <exception cref="ActionException">Always: not supported by OpaNet yet (PG-21); never a fabricated result (R-12).</exception>
    public static object? BundleApplyDelta(ActionRequest request) => Invoke(request, () =>
    {
        var step = StepReader.For(request);
        throw BundleDriver.NotSupported(step.Action);
    });
}
