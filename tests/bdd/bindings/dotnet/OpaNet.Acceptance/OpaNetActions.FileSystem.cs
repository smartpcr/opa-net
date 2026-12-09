// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.FileSystem.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Stubs generated from tests/bdd/schema/actions.catalog.yaml (regenerate after a catalog edit; replace a stub when you implement it)

namespace OpaNet.Acceptance;

using Bdd.Suite.Actions;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Support;

/// <summary>Reading and changing files to set up and observe faults.</summary>
public static partial class OpaNetActions
{
    /// <summary>Reads a file or reports that it is absent.</summary>
    /// <remarks>
    /// <para>Action <c>fs.read</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>path</c> (string, required)</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>exists</c>, <c>content</c>, <c>json</c>, <c>bytes</c>, <c>lines</c>, <c>mode</c>, <c>sha256</c>, <c>lastWriteTime</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    public static object? FileSystemRead(ActionRequest request) =>
        Invoke(request, () => FileSystemDriver.For(request).Read(StepReader.For(request)));

    /// <summary>Lists the files under a folder or inside a .tar.gz archive.</summary>
    /// <remarks>
    /// <para>Action <c>fs.list</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>path</c> (string, required)</item>
    /// <item><c>recursive</c> (boolean, default true)</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>entries</c>, <c>count</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    public static object? FileSystemList(ActionRequest request) =>
        Invoke(request, () => FileSystemDriver.For(request).List(StepReader.For(request)));

    /// <summary>Changes a file on disk - write, append, replace, delete, rename, corrupt, truncate, chmod, replace with a symlink or lock - to set up a fault.</summary>
    /// <remarks>
    /// <para>Action <c>fs.mutate</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>path</c> (string, required)</item>
    /// <item><c>op</c> (string, required)(one of write, append, replace, delete, rename, corrupt, truncate, chmod, symlink, lock)</item>
    /// <item><c>content</c> (string)</item>
    /// <item><c>find</c> (string): For replace: the text to replace with content.</item>
    /// <item><c>target</c> (string): For symlink: the path the link points to. For rename: the new path, which must not exist.</item>
    /// <item><c>mode</c> (string): For chmod, such as 000 or 444.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>ok</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    public static object? FileSystemMutate(ActionRequest request) =>
        Invoke(request, () => FileSystemDriver.For(request).Mutate(StepReader.For(request)));
}
