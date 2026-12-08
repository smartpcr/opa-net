// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.Store.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Stubs generated from tests/bdd/schema/actions.catalog.yaml (regenerate after a catalog edit; replace a stub when you implement it)

namespace OpaNet.Acceptance;

using Bdd.Suite.Actions;

/// <summary>store</summary>
public static partial class OpaNetActions
{
    /// <summary>Creates a named InMemoryStore with an initial data document, for cases that drive its transactions directly.</summary>
    /// <remarks>
    /// <para>Action <c>store.create</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>name</c> (string, default store)</item>
    /// <item><c>data</c> (any, required)</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>name</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? StoreCreate(ActionRequest request) =>
        throw new NotImplementedException("store.create: not implemented in the C# binding yet (tests/bdd/README.md)");

    /// <summary>Runs one InMemoryStore operation - begin a write or read transaction, read, write, commit, abort or dispose - and records the result or the exception.</summary>
    /// <remarks>
    /// <para>Action <c>store.transact</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>store</c> (string, default store)</item>
    /// <item><c>op</c> (string, required)(one of beginRead, beginWrite, beginWriteAsync, read, write, commit, abort, dispose)</item>
    /// <item><c>transaction</c> (string, default tx)</item>
    /// <item><c>path</c> (string): A JSON pointer such as /counter.</item>
    /// <item><c>value</c> (any)</item>
    /// <item><c>timeoutMs</c> (integer)</item>
    /// <item><c>cancelAfterMs</c> (integer)</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>ok</c>, <c>value</c>, <c>started</c>, <c>error</c>, <c>elapsedMs</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? StoreTransact(ActionRequest request) =>
        throw new NotImplementedException("store.transact: not implemented in the C# binding yet (tests/bdd/README.md)");

    /// <summary>Drives concurrent readers and writers against a named InMemoryStore and records what each saw, for lock and isolation cases.</summary>
    /// <remarks>
    /// <para>Action <c>store.contend</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>store</c> (string, default store)</item>
    /// <item><c>path</c> (string, required)</item>
    /// <item><c>writers</c> (integer, default 0): Tasks that each increment the number at path.</item>
    /// <item><c>incrementsPerWriter</c> (integer, default 1)</item>
    /// <item><c>readers</c> (integer, default 0)</item>
    /// <item><c>whileHeld</c> (string): A write transaction (from store.transact) kept open while readers run and writers queue; committed after the readers finish.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>final</c>, <c>exceptions</c>, <c>readsCompleted</c>, <c>readsCompletedWhileHeld</c>, <c>writersCompleted</c>, <c>maxOpenWriters</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? StoreContend(ActionRequest request) =>
        throw new NotImplementedException("store.contend: not implemented in the C# binding yet (tests/bdd/README.md)");
}
