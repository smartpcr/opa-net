// -----------------------------------------------------------------------
// <copyright file="InMemoryStoreTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Runtime.Tests;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.Runtime;

/// <summary>Snapshot-isolated store (E2E-P1-14).</summary>
[TestClass]
public sealed class InMemoryStoreTests
{
    private static readonly IReadOnlyList<string> A = StorePath.Parse("/a");

    [TestMethod]
    public void OpenReader_KeepsSnapshot_AfterCommittedWrite()
    {
        using var store = new InMemoryStore((RegoObject)RegoJson.Parse("{\"a\": 1}"));
        using var before = store.BeginRead();
        store.Read(before, A).Should().Be(RegoNumber.FromInt64(1));

        using (var write = store.BeginWrite())
        {
            store.Write(write, A, RegoNumber.FromInt64(2));
            store.Commit(write);
        }

        store.Read(before, A).Should().Be(RegoNumber.FromInt64(1));
        using var after = store.BeginRead();
        store.Read(after, A).Should().Be(RegoNumber.FromInt64(2));
    }

    [TestMethod]
    public void DisposedWrite_WithoutCommit_IsAborted_AndReleasesWriter()
    {
        using var store = new InMemoryStore();
        using (var write = store.BeginWrite())
        {
            store.Write(write, A, RegoNumber.FromInt64(1));
            store.Read(write, A).Should().Be(RegoNumber.FromInt64(1), "a writer sees its own writes");
        }

        using var read = store.BeginRead();
        store.Read(read, A).Should().BeNull();
        using var next = store.BeginWrite();
        next.IsWrite.Should().BeTrue();
    }

    [TestMethod]
    public void Writers_AreSerialized_AndSecondWriterStartsFromFirstCommit()
    {
        using var store = new InMemoryStore();
        var first = store.BeginWrite();
        store.Write(first, A, RegoNumber.FromInt64(1));

        var second = Task.Run(() =>
        {
            using var txn = store.BeginWrite();
            var seen = store.Read(txn, A);
            store.Write(txn, StorePath.Parse("/b"), RegoNumber.FromInt64(2));
            store.Commit(txn);
            return seen;
        });

        second.Wait(TimeSpan.FromMilliseconds(200)).Should().BeFalse("the second writer waits for the first");
        store.Commit(first);
        second.Wait(TimeSpan.FromSeconds(10)).Should().BeTrue();
        second.Result.Should().Be(RegoNumber.FromInt64(1));

        using var read = store.BeginRead();
        store.Read(read, StorePath.Parse("/")).Should().Be(RegoJson.Parse("{\"a\":1,\"b\":2}"));
    }

    [TestMethod]
    public void PathWrites_CreateObjects_AndAddressArrays()
    {
        using var store = new InMemoryStore();
        using var write = store.BeginWrite();
        store.Write(write, StorePath.Parse("/x/y/z"), RegoNumber.FromInt64(1));
        store.Write(write, StorePath.Parse("/list"), RegoJson.Parse("[10, 20]"));
        store.Write(write, StorePath.Parse("/list/1"), RegoNumber.FromInt64(21));
        store.Write(write, StorePath.Parse("/list/-"), RegoNumber.FromInt64(30));
        store.Commit(write);

        using var read = store.BeginRead();
        store.Read(read, StorePath.Parse("/x/y/z")).Should().Be(RegoNumber.FromInt64(1));
        store.Read(read, StorePath.Parse("/list")).Should().Be(RegoJson.Parse("[10, 21, 30]"));
        store.Read(read, StorePath.Parse("/list/2")).Should().Be(RegoNumber.FromInt64(30));
        store.Read(read, StorePath.Parse("/list/01")).Should().BeNull();
        store.Read(read, StorePath.Parse("/list/9")).Should().BeNull();
        store.Read(read, StorePath.Parse("/x/y/z/deeper")).Should().BeNull();
    }

    [TestMethod]
    public void InvalidWrites_Throw_AndLeaveTransactionUsable()
    {
        using var store = new InMemoryStore((RegoObject)RegoJson.Parse("{\"n\": 1, \"l\": []}"));
        using var write = store.BeginWrite();

        var intoScalar = () => store.Write(write, StorePath.Parse("/n/x"), RegoNull.Instance);
        var pastArrayEnd = () => store.Write(write, StorePath.Parse("/l/5"), RegoNull.Instance);
        var nonObjectRoot = () => store.Write(write, StorePath.Parse("/"), RegoNull.Instance);

        intoScalar.Should().Throw<StoreException>().Which.Code.Should().Be(StoreException.NotFoundCode);
        pastArrayEnd.Should().Throw<StoreException>().Which.Code.Should().Be(StoreException.NotFoundCode);
        nonObjectRoot.Should().Throw<StoreException>().Which.Code.Should().Be(StoreException.InvalidPatchCode);
        store.Read(write, StorePath.Parse("/n")).Should().Be(RegoNumber.FromInt64(1));
    }

    [TestMethod]
    public void TransactionMisuse_IsRejected()
    {
        using var store = new InMemoryStore();
        using var other = new InMemoryStore();
        var read = store.BeginRead();

        var writeInRead = () => store.Write(read, A, RegoNull.Instance);
        var foreign = () => other.Read(read, A);
        writeInRead.Should().Throw<InvalidOperationException>();
        foreign.Should().Throw<ArgumentException>();

        store.Commit(read);
        var afterEnd = () => store.Read(read, A);
        afterEnd.Should().Throw<ObjectDisposedException>();
        var badPath = () => StorePath.Parse("a");
        badPath.Should().Throw<FormatException>();
    }
}
