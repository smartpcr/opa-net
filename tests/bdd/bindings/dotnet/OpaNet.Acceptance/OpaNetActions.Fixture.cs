// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.Fixture.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Stubs generated from tests/bdd/schema/actions.catalog.yaml (regenerate after a catalog edit; replace a stub when you implement it)

namespace OpaNet.Acceptance;

using Bdd.Suite.Actions;

/// <summary>Test fixtures: workspaces, files, keys, certificates and generated data.</summary>
public static partial class OpaNetActions
{
    /// <summary>Creates an empty temporary directory for this case, deleted when the case ends.</summary>
    /// <remarks>
    /// <para>Action <c>fixture.workspace</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>name</c> (string): Optional sub-folder name, for cases that need two workspaces.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>path</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? FixtureWorkspace(ActionRequest request) =>
        throw new NotImplementedException("fixture.workspace: not implemented in the C# binding yet (tests/bdd/README.md)");

    /// <summary>Writes text files into the workspace, creating folders as needed.</summary>
    /// <remarks>
    /// <para>Action <c>fixture.writeFiles</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>files</c> (object, required): Map of relative path to file content. A value that is an object or array is written as JSON.</item>
    /// <item><c>dir</c> (string): Folder under the workspace to write into; the workspace root by default.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>paths</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? FixtureWriteFiles(ActionRequest request) =>
        throw new NotImplementedException("fixture.writeFiles: not implemented in the C# binding yet (tests/bdd/README.md)");

    /// <summary>Copies a committed test fixture (corpus directory, golden, integration fixture) into the workspace.</summary>
    /// <remarks>
    /// <para>Action <c>fixture.copy</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>from</c> (string, required): Repository-relative path, such as testdata/integration/k8s or a corpus directory name prefixed corpus:, such as corpus:jwtdecodeverify.</item>
    /// <item><c>to</c> (string): Relative destination in the workspace; the source name by default.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>path</c>, <c>files</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? FixtureCopy(ActionRequest request) =>
        throw new NotImplementedException("fixture.copy: not implemented in the C# binding yet (tests/bdd/README.md)");

    /// <summary>Generates a key pair or secret at test time and writes it to the workspace as PEM (never committed).</summary>
    /// <remarks>
    /// <para>Action <c>fixture.keys</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>kind</c> (string, required)(one of rsa, ecdsa-p256, ecdsa-p384, ecdsa-p521, ed25519, hmac)</item>
    /// <item><c>keyId</c> (string, default default)</item>
    /// <item><c>bits</c> (integer): RSA key size; 2048 by default.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>keyId</c>, <c>privateKeyPath</c>, <c>publicKeyPath</c>, <c>secret</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? FixtureKeys(ActionRequest request) =>
        throw new NotImplementedException("fixture.keys: not implemented in the C# binding yet (tests/bdd/README.md)");

    /// <summary>Generates a test CA and certificates signed by it, written to the workspace as PEM.</summary>
    /// <remarks>
    /// <para>Action <c>fixture.certificates</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>certificates</c> (array, required): One entry per certificate: { name, subject, sans, usage (server|client), notBefore, notAfter, selfSigned }.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>caPath</c>, <c>certs</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? FixtureCertificates(ActionRequest request) =>
        throw new NotImplementedException("fixture.certificates: not implemented in the C# binding yet (tests/bdd/README.md)");

    /// <summary>Generates seeded test data - a JSON document, Rego modules, a bundle or a policy set - of a given size.</summary>
    /// <remarks>
    /// <para>Action <c>fixture.generate</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>kind</c> (string, required)(one of json, module, modules, bundle, policySet, input)</item>
    /// <item><c>seed</c> (integer, default 42)</item>
    /// <item><c>size</c> (string): Target size such as 10MiB, 1000 rules or 10000 keys.</item>
    /// <item><c>depth</c> (integer): Nesting depth for JSON or rule chains.</item>
    /// <item><c>count</c> (integer)</item>
    /// <item><c>shape</c> (object): Kind-specific options, such as { arrays: true } or { package: x }.</item>
    /// <item><c>path</c> (string): Relative path to write to; nothing is written when absent.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>path</c>, <c>bytes</c>, <c>value</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? FixtureGenerate(ActionRequest request) =>
        throw new NotImplementedException("fixture.generate: not implemented in the C# binding yet (tests/bdd/README.md)");

    /// <summary>Builds a signed JWT at test time from a header, claims and a key from fixture.keys.</summary>
    /// <remarks>
    /// <para>Action <c>fixture.jwt</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>alg</c> (string, required)(one of HS256, HS384, HS512, RS256, RS384, RS512, PS256, PS384, PS512, ES256, ES384, ES512, EdDSA, none)</item>
    /// <item><c>claims</c> (object, required)</item>
    /// <item><c>header</c> (object)</item>
    /// <item><c>key</c> (string): Private key path or HMAC secret.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>token</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? FixtureJwt(ActionRequest request) =>
        throw new NotImplementedException("fixture.jwt: not implemented in the C# binding yet (tests/bdd/README.md)");

    /// <summary>Applies RFC 6902 JSON Patch operations to a JSON value or file, to derive a variant input from a base fixture.</summary>
    /// <remarks>
    /// <para>Action <c>fixture.patchJson</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>value</c> (any): The base value; or give path.</item>
    /// <item><c>path</c> (string): A workspace JSON file.</item>
    /// <item><c>patch</c> (array, required)</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>value</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? FixturePatchJson(ActionRequest request) =>
        throw new NotImplementedException("fixture.patchJson: not implemented in the C# binding yet (tests/bdd/README.md)");
}
