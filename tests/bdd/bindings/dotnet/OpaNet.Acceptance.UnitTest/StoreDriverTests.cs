// -----------------------------------------------------------------------
// <copyright file="StoreDriverTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;

/// <summary>
/// Stage 5.5: <c>store.create</c>, <c>store.transact</c> and <c>store.contend</c> through their handlers, against
/// <c>InMemoryStore</c> in the product load context: product exceptions (a <c>StoreException</c> code included) as
/// data, write-lock serialization under contention, and cleanup at <c>case.end</c>.
/// </summary>
[TestClass]
public sealed class StoreDriverTests
{
    [TestMethod]
    public void Transact_WriteReadCommit_PublishesTheWriteWithExactlyTheCatalogKeys()
    {
        var (run, _) = Begin();
        Step(run, "store.create", "data: { counter: 0 }").Value("name").Should().Be("store");

        var begun = Step(run, "store.transact", "op: beginWrite\ntransaction: W");
        Step(run, "store.transact", "op: write\ntransaction: W\npath: /counter\nvalue: 5").Value("ok").Should().Be(true);
        Step(run, "store.transact", "op: read\ntransaction: W\npath: /counter").Value("value").Should().Be(5L);
        Step(run, "store.transact", "op: commit\ntransaction: W").Value("ok").Should().Be(true);
        Step(run, "store.transact", "op: beginRead\ntransaction: R").Value("started").Should().Be(true);
        var read = Step(run, "store.transact", "op: read\ntransaction: R\npath: /counter");

        begun.Keys.Should().Equal(CaptureBuilder.For("store.transact").Keys);
        begun.Value("started").Should().Be(true);
        begun.Value("error").Should().BeNull();
        read.Value("value").Should().Be(5L);
        Step(run, "store.transact", "op: read\ntransaction: R\npath: /missing").Value("value").Should().BeNull();
    }

    // STO-011 and CON-012: the bounded and cancellable waits on a held write lock are results, not failed steps.
    [TestMethod]
    public void Transact_HeldWriteLock_TimeoutAndCancellationAreCapturedAsData()
    {
        var (run, _) = Begin();
        Step(run, "store.create", "data: { x: 1 }");
        Step(run, "store.transact", "op: beginWrite\ntransaction: W").Value("started").Should().Be(true);

        var zero = Step(run, "store.transact", "op: beginWrite\ntransaction: zero\ntimeoutMs: 0");
        var cancelled = Step(run, "store.transact", "op: beginWriteAsync\ntransaction: cancelled\ncancelAfterMs: 0");
        var committed = Step(run, "store.transact", "op: commit\ntransaction: W");
        var next = Step(run, "store.transact", "op: beginWrite\ntransaction: next\ntimeoutMs: 0");
        var blocked = Step(run, "store.transact", "op: beginWrite\ntransaction: blocked\ntimeoutMs: 0");

        zero.Value("ok").Should().Be(false);
        zero.Value("started").Should().Be(false);
        Error(zero).Value("type").Should().Be("TimeoutException");
        ((string)Error(zero).Value("message")!).Should().Contain("write lock");
        cancelled.Value("started").Should().Be(false);
        Error(cancelled).Value("type").Should().BeOneOf("OperationCanceledException", "TaskCanceledException");
        committed.Value("ok").Should().Be(true);
        next.Value("started").Should().Be(true);
        Error(blocked).Value("type").Should().Be("TimeoutException");
    }

    [TestMethod]
    public void Transact_StoreException_IsCapturedAsDataWithItsCode()
    {
        var (run, _) = Begin();
        Step(run, "store.create", "data: { a: 1 }");
        Step(run, "store.transact", "op: beginWrite\ntransaction: W");

        var write = Step(run, "store.transact", "op: write\ntransaction: W\npath: /a/b\nvalue: 2");

        write.Value("ok").Should().Be(false);
        Error(write).Value("type").Should().Be("StoreException");
        Error(write).Value("code").Should().Be("storage_not_found_error");
        ((string)Error(write).Value("message")!).Should().NotBeEmpty();
    }

    [TestMethod]
    public void Transact_WriteInAReadTransactionAndUseAfterCommit_AreTheProductsExceptions()
    {
        var (run, _) = Begin();
        Step(run, "store.create", "data: {}");
        Step(run, "store.transact", "op: beginRead\ntransaction: R");
        Step(run, "store.transact", "op: beginWrite\ntransaction: W");
        Step(run, "store.transact", "op: commit\ntransaction: W");

        var readOnly = Step(run, "store.transact", "op: write\ntransaction: R\npath: /x\nvalue: 1");
        var again = Step(run, "store.transact", "op: commit\ntransaction: W");

        Error(readOnly).Value("type").Should().Be("InvalidOperationException");
        Error(readOnly).Value("code").Should().BeNull();
        Error(again).Value("type").Should().Be("ObjectDisposedException");
        Step(run, "store.transact", "op: beginWrite\ntransaction: W\ntimeoutMs: 0").Value("started").Should().Be(true, "an ended name can be begun again");
    }

    // The plan's "write conflict" scenario: InMemoryStore serializes writers on one lock, so two writers on the same
    // path never conflict; both commit, in turn, and no increment is lost (ES-5.12: a fabricated conflict is rejected).
    [TestMethod]
    public void Contend_TwoWritersOnTheSamePath_SerializeAndBothCommit()
    {
        var (run, _) = Begin();
        Step(run, "store.create", "data: { counter: 0 }");

        var contend = Step(run, "store.contend", "path: /counter\nwriters: 2\nincrementsPerWriter: 50");

        contend.Keys.Should().Equal(CaptureBuilder.For("store.contend").Keys);
        contend.Value("final").Should().Be(100L);
        contend.Value("exceptions").Should().Be(0L);
        contend.Value("writersCompleted").Should().Be(2L);
        contend.Value("maxOpenWriters").Should().Be(1L);
    }

    // CON-011: readers never wait on the write lock, and the queued writers run once W commits.
    [TestMethod]
    public void Contend_WhileHeld_ReadersFinishBeforeTheHeldWriterCommitsAndWritersQueue()
    {
        var (run, _) = Begin();
        Step(run, "store.create", "data: { counter: 0 }");
        Step(run, "store.transact", "op: beginWrite\ntransaction: W");

        var contend = Step(run, "store.contend", "path: /counter\nreaders: 32\nwriters: 16\nincrementsPerWriter: 1\nwhileHeld: W");

        contend.Value("readsCompleted").Should().Be(32L);
        contend.Value("readsCompletedWhileHeld").Should().Be(32L);
        contend.Value("writersCompleted").Should().Be(16L);
        contend.Value("maxOpenWriters").Should().Be(1L);
        contend.Value("exceptions").Should().Be(0L);
        contend.Value("final").Should().Be(16L);
        contend.Value("writersQueuedAtRelease").Should().Be(16L, "every writer was queued on W's write lock before W committed");
        Error(Step(run, "store.transact", "op: commit\ntransaction: W")).Value("type").Should().Be("ObjectDisposedException", "store.contend committed W");
    }

    // readsCompletedWhileHeld is measured, not implied: a reader the held write lock blocks finishes only after the
    // bounded hold releases W, so it counts in readsCompleted but not in readsCompletedWhileHeld.
    [TestMethod]
    public void Contend_WhileHeld_ReadersBlockedByTheHeldWriter_AreNotCountedWhileHeld()
    {
        var (run, context) = Begin();
        using var released = new ManualResetEventSlim();
        var held = new Mock<IProductStoreTransaction>();
        held.SetupGet(t => t.IsWrite).Returns(true);
        var store = new Mock<IProductStore>();
        store.Setup(s => s.BeginWrite(It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>())).Returns(held.Object);
        store.Setup(s => s.BeginRead()).Returns(() =>
        {
            released.Wait(TimeSpan.FromSeconds(30));
            return new Mock<IProductStoreTransaction>().Object;
        });
        store.Setup(s => s.Commit(held.Object)).Callback(released.Set);
        var product = new Mock<IProductHost>();
        product.Setup(p => p.CreateStore(It.IsAny<string>())).Returns(store.Object);
        OrderedMap Drive(string action, string yaml)
        {
            var driver = new StoreDriver(context, ServiceSeams.Default(), product.Object, TimeSpan.FromMilliseconds(100));
            var step = StepReader.For(FakeActionRequest.For(action, yaml, run));
            return action switch
            {
                "store.create" => driver.Create(step),
                "store.transact" => driver.Transact(step),
                _ => driver.Contend(step),
            };
        }

        Drive("store.create", "data: { counter: 0 }");
        Drive("store.transact", "op: beginWrite\ntransaction: W").Value("started").Should().Be(true);

        var contend = Drive("store.contend", "path: /counter\nreaders: 4\nwhileHeld: W");

        contend.Value("readsCompleted").Should().Be(4L);
        contend.Value("readsCompletedWhileHeld").Should().Be(0L);
        contend.Value("exceptions").Should().Be(0L);
        store.Verify(s => s.Commit(held.Object), Times.Once());
    }
    [TestMethod]
    public void Create_RefusedBecauseCleanupBegan_DisposesTheStoreAndForgetsIt()
    {
        var (run, context) = Begin();
        context.Resources.DisposeAllAsync().GetAwaiter().GetResult();
        var store = new Mock<IProductStore>();
        var product = new Mock<IProductHost>();
        product.Setup(p => p.CreateStore(It.IsAny<string>())).Returns(store.Object);
        var request = FakeActionRequest.For("store.create", "data: { x: 1 }", run);

        var act = () => new StoreDriver(context, ServiceSeams.Default(), product.Object).Create(StepReader.For(request));

        act.Should().Throw<InvalidOperationException>().WithMessage("*cleanup began*");
        store.Verify(s => s.Dispose(), Times.Once());
        context.Items.Should().NotContainKey(StoreEntry.KeyOf("store"));
    }

    [TestMethod]
    public void Contend_StepCancelledWhileWritersWait_CaseEndDrainsTheWorkersBeforeDisposingTheStore()
    {
        var (run, context) = Begin();
        Step(run, "store.create", "data: { counter: 0 }");
        Step(run, "store.transact", "op: beginWrite\ntransaction: W");
        var entry = (StoreEntry)context.Items[StoreEntry.KeyOf("store")];
        using var cancel = new CancellationTokenSource();
        cancel.CancelAfter(TimeSpan.FromMilliseconds(200));

        // W is held but not named in whileHeld, so the writers wait on the write lock until the step is cancelled.
        var act = () => OpaNetActions.StoreContend(FakeActionRequest.For("store.contend", "path: /counter\nwriters: 4", run, cancellation: cancel.Token));

        act.Should().Throw<ActionException>().WithMessage("*did not finish*");
        var end = Step(run, "case.end", string.Empty);
        ((System.Collections.IList)end.Value("leaks")!).Count.Should().Be(0);
        entry.StillRunning.Should().BeFalse("case.end waited for every contend worker before it disposed the store");
    }

    [TestMethod]
    public void CaseEnd_AbortsTheOpenTransactionAndDisposesTheStore()
    {
        var (run, context) = Begin();
        Step(run, "store.create", "name: s\ndata: { x: 1 }");
        Step(run, "store.transact", "store: s\nop: beginWrite\ntransaction: W");
        var store = ((StoreEntry)context.Items[StoreEntry.KeyOf("s")]).Store;

        var end = Step(run, "case.end", string.Empty);

        end.Value("disposed").Should().Be(1L);
        ((List<object?>)end.Value("leaks")!).Should().BeEmpty();
        var act = () => store.BeginRead();
        act.Should().Throw<ObjectDisposedException>();
    }

    [TestMethod]
    [DataRow("store.transact", "op: beginRead\nstore: nope", "no store named 'nope'")]
    [DataRow("store.transact", "op: read\ntransaction: T\npath: /x", "no transaction named 'T'")]
    [DataRow("store.transact", "op: beginWrite\ntransaction: W", "'W' is still open")]
    [DataRow("store.transact", "op: read\ntransaction: W\npath: x", "JSON pointer")]
    [DataRow("store.transact", "op: write\ntransaction: W\npath: /x", "needs parameter 'value'")]
    [DataRow("store.contend", "path: /x\nwhileHeld: none", "not an open write transaction")]
    [DataRow("store.contend", "path: /x\nwriters: -1", "cannot be negative")]
    [DataRow("store.create", "data: { y: 1 }", "already exists")]
    [DataRow("store.create", "name: list\ndata: [1]", "must be an object")]
    public void HarnessErrors_FailTheStep(string action, string yaml, string message)
    {
        var (run, _) = Begin();
        Step(run, "store.create", "data: { x: 1 }");
        Step(run, "store.transact", "op: beginWrite\ntransaction: W");

        var act = () => Step(run, action, yaml);

        act.Should().Throw<ActionException>().Which.Message.Should().Contain(message);
    }

    private static OrderedMap Error(OrderedMap capture) => (OrderedMap)capture.Value("error")!;

    private static (AcceptanceRun Run, AcceptanceCase Case) Begin()
    {
        var run = FakeActionRequest.NewRun();
        return (run, run.Begin(CaseKey.From(FakeActionRequest.For("case.begin", string.Empty, run))));
    }

    private static OrderedMap Step(AcceptanceRun run, string action, string yaml)
    {
        var request = FakeActionRequest.For(action, yaml, run);
        return (OrderedMap)(action switch
        {
            "store.create" => OpaNetActions.StoreCreate(request),
            "store.transact" => OpaNetActions.StoreTransact(request),
            "store.contend" => OpaNetActions.StoreContend(request),
            "case.end" => OpaNetActions.CaseEnd(request),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
        })!;
    }
}
