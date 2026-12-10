// -----------------------------------------------------------------------
// <copyright file="StoreDriver.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Diagnostics;
using System.Globalization;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;

/// <summary>
/// The driver behind <c>store.create</c>, <c>store.transact</c> and <c>store.contend</c>: an <c>InMemoryStore</c>
/// driven through <c>IStore</c> (<c>BeginRead</c>, <c>BeginWrite</c>, <c>Read</c>, <c>Write</c>, <c>Commit</c>) and
/// <c>IStoreTransaction</c> on the product side (<see cref="IProductStore"/>). A store lives in the case's
/// <see cref="AcceptanceCase.Items"/> under its name and on its <see cref="ResourceStack"/>, so <c>case.end</c> aborts
/// its open transactions and disposes it. Every exception the product throws, a <c>StoreException</c> with its code
/// included, is a result (<c>error: { type, message, code }</c>), never a failed step; only a step the harness cannot
/// run as written fails.
/// </summary>
public sealed class StoreDriver : AcceptanceDriver
{
    /// <summary>How long <c>store.contend</c> keeps <c>whileHeld</c> open for readers that have not finished.</summary>
    public static readonly TimeSpan DefaultHoldBound = TimeSpan.FromSeconds(5);

    private readonly IProductHost product;
    private readonly TimeSpan holdBound;

    /// <summary>Initializes a new instance of the <see cref="StoreDriver"/> class.</summary>
    /// <param name="context">The case whose stores the driver uses.</param>
    /// <param name="seams">The deterministic services.</param>
    /// <param name="product">The product; <see cref="ProductLoadContext.Host"/> when <see langword="null"/>.</param>
    /// <param name="holdBound">The <c>whileHeld</c> bound; <see cref="DefaultHoldBound"/> when <see langword="null"/>.</param>
    public StoreDriver(AcceptanceCase context, ServiceSeams seams, IProductHost? product = null, TimeSpan? holdBound = null)
        : base(context, seams)
    {
        this.product = product ?? ProductLoadContext.Host;
        this.holdBound = holdBound ?? DefaultHoldBound;
    }

    /// <summary>Returns the driver for the case <paramref name="request"/>'s step belongs to.</summary>
    /// <exception cref="ActionException">The case has not begun.</exception>
    public static StoreDriver For(ActionRequest request)
    {
        var run = AcceptanceRun.Of(request);
        return new StoreDriver(run.For(request), ServiceSeams.Default());
    }

    /// <summary><c>store.create</c>: creates the store and captures <c>{ name }</c>.</summary>
    public OrderedMap Create(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var name = step.Text("name")!;
        if (step.Request.Step!.Value("data") is not OrderedMap data)
        {
            throw step.Fail("parameter 'data' must be an object: the store's root document");
        }

        var key = StoreEntry.KeyOf(name);
        if (this.Case.Items.ContainsKey(key))
        {
            throw step.Fail($"a store named '{name}' already exists in this case");
        }

        var entry = new StoreEntry(name, this.product.CreateStore(JsonText.Write(data, $"{step.Action}.data")));
        if (!this.Case.Items.TryAdd(key, entry))
        {
            entry.DisposeAsync().AsTask().GetAwaiter().GetResult();
            throw step.Fail($"a store named '{name}' already exists in this case");
        }

        try
        {
            this.Case.Resources.Push($"store {name}", entry, () => entry.StillRunning);
        }
        catch
        {
            // Cleanup has begun: the stack refused the store, so this step still owns it (only this registration).
            this.Case.Items.TryRemove(new KeyValuePair<string, object>(key, entry));
            entry.DisposeAsync().AsTask().GetAwaiter().GetResult();
            throw;
        }

        return CaptureBuilder.For(step.Spec).Set("name", name).Build();
    }

    /// <summary><c>store.transact</c>: runs one operation and captures <c>{ ok, value, started, error, elapsedMs }</c>.</summary>
    public OrderedMap Transact(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var entry = this.EntryOf(step);
        var op = step.RequiredText("op");
        var name = step.Text("transaction")!;
        var begins = op.StartsWith("begin", StringComparison.Ordinal);
        if (begins && entry.IsOpen(name))
        {
            throw step.Fail($"transaction '{name}' is still open; commit, abort or dispose it before beginning another under that name");
        }

        var transaction = begins ? null : entry.Find(name)
            ?? throw step.Fail($"no transaction named '{name}' on store '{entry.Name}'; begin it with store.transact first");
        var path = op is "read" or "write" ? Pointer(step) : null;
        var json = op == "write"
            ? JsonText.Write(step.Has("value") ? step.Request.Step!.Value("value") : throw step.Fail("op 'write' needs parameter 'value'"), $"{step.Action}.value")
            : null;

        var store = entry.Store;
        object? value = null;
        var started = false;
        OrderedMap? error = null;
        var clock = Stopwatch.StartNew();
        try
        {
            switch (op)
            {
                case "beginRead":
                    started = Bind(step, entry, name, store.BeginRead());
                    break;
                case "beginWrite":
                    started = Bind(step, entry, name, store.BeginWrite(Timeout(step), step.Request.Cancellation));
                    break;
                case "beginWriteAsync":
                    using (var cancel = CancelAfter(step))
                    {
                        started = Bind(step, entry, name, store.BeginWriteAsync(Timeout(step), cancel.Token).GetAwaiter().GetResult());
                    }

                    break;
                case "read":
                    value = store.Read(transaction!, path!) is { } read ? JsonText.Read(read) : null;
                    break;
                case "write":
                    store.Write(transaction!, path!, json!);
                    break;
                case "commit":
                    store.Commit(transaction!);
                    entry.MarkEnded(name);
                    break;
                case "abort" or "dispose":
                    transaction!.Dispose();
                    entry.MarkEnded(name);
                    break;
                default:
                    throw step.Fail($"parameter 'op' is '{op}', which store.transact does not run");
            }
        }
        catch (Exception e) when (e is not ActionException && !step.Request.Cancellation.IsCancellationRequested)
        {
            error = ErrorOf(e);
        }

        return CaptureBuilder.For(step.Spec)
            .Set("ok", error is null)
            .Set("value", value)
            .Set("started", started)
            .Set("error", error)
            .Set("elapsedMs", clock.Elapsed.TotalMilliseconds)
            .Build();
    }

    /// <summary>
    /// <c>store.contend</c>: runs <c>writers</c> tasks that each increment the number at <c>path</c>
    /// <c>incrementsPerWriter</c> times (<c>BeginWriteAsync</c>, <c>Read</c>, <c>Write</c>, <c>Commit</c>) and
    /// <c>readers</c> tasks that each read it once, and captures <c>{ final, exceptions, readsCompleted,
    /// readsCompletedWhileHeld, writersCompleted, maxOpenWriters, writersQueuedAtRelease }</c>. The readers start only
    /// once every writer has called <c>BeginWriteAsync</c>; with <c>whileHeld</c>, a writer whose call returned an
    /// unfinished task is queued on the write lock, and the driver commits the held transaction once every reader has
    /// finished or the hold bound (<see cref="DefaultHoldBound"/>) has passed, whichever is first. A reader counts in
    /// <c>readsCompletedWhileHeld</c> only when its <c>BeginRead</c> and <c>Read</c> returned before the release began,
    /// so a reader that waits on the held write lock finishes after the release and is left out of it instead of timing
    /// the step out. The workers belong to the store's entry: a step that times out leaves them to <c>case.end</c>,
    /// which cancels and drains them before it disposes the store.
    /// </summary>
    public OrderedMap Contend(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var entry = this.EntryOf(step);
        var path = Pointer(step);
        var writers = NonNegative(step, "writers");
        var increments = NonNegative(step, "incrementsPerWriter");
        var readers = NonNegative(step, "readers");
        var heldName = step.Text("whileHeld");
        IProductStoreTransaction? held = null;
        if (heldName is not null)
        {
            held = entry.IsOpen(heldName) ? entry.Find(heldName) : null;
            if (held is not { IsWrite: true })
            {
                throw step.Fail($"parameter 'whileHeld': '{heldName}' is not an open write transaction on store '{entry.Name}'");
            }
        }

        var store = entry.Store;
        var workers = CancellationTokenSource.CreateLinkedTokenSource(step.Request.Cancellation, entry.Stopping);
        var token = workers.Token;
        var stats = new ContendStats { Open = held is null ? 0 : 1, MaxOpen = held is null ? 0 : 1, Held = held is null ? 0 : 1, Unqueued = writers };
        if (writers == 0)
        {
            stats.AllQueued.TrySetResult();
        }

        var writing = Enumerable.Range(0, writers).Select(_ => entry.Track(Task.Run(() => Write(store, path, increments, stats, token)))).ToArray();
        var all = Task.WhenAll(writing);
        _ = all.ContinueWith(_ => workers.Dispose(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        Wait(step, stats.AllQueued.Task);
        var reading = Enumerable.Range(0, readers).Select(_ => entry.Track(Task.Run(() => Read(store, path, stats)))).ToArray();
        var readersDone = Task.WhenAll(reading);
        Wait(step, held is null ? readersDone : Task.WhenAny(readersDone, Task.Delay(this.holdBound, CancellationToken.None)));
        var queuedAtRelease = Volatile.Read(ref stats.Queued);
        if (held is not null)
        {
            Interlocked.Exchange(ref stats.Held, 0);
            Interlocked.Decrement(ref stats.Open);
            try
            {
                store.Commit(held);
            }
            catch (Exception) when (!token.IsCancellationRequested)
            {
                Interlocked.Increment(ref stats.Exceptions);
            }
            finally
            {
                entry.MarkEnded(heldName!);
            }
        }

        Wait(step, readersDone);
        Wait(step, all);
        object? final;
        using (var snapshot = store.BeginRead())
        {
            final = store.Read(snapshot, path) is { } json ? JsonText.Read(json) : null;
        }

        var capture = CaptureBuilder.For(step.Spec)
            .Set("final", final)
            .Set("exceptions", (long)stats.Exceptions)
            .Set("readsCompleted", (long)stats.Reads)
            .Set("readsCompletedWhileHeld", (long)stats.ReadsWhileHeld)
            .Set("writersCompleted", (long)stats.Writers)
            .Set("maxOpenWriters", (long)stats.MaxOpen);
        return (held is null ? capture : capture.Set("writersQueuedAtRelease", (long)queuedAtRelease)).Build();
    }

    private static async Task Write(IProductStore store, string path, int increments, ContendStats stats, CancellationToken token)
    {
        var signalled = false;
        try
        {
            for (var i = 0; i < increments; i++)
            {
                var pending = store.BeginWriteAsync(System.Threading.Timeout.InfiniteTimeSpan, token);
                if (!signalled)
                {
                    // The product's BeginWriteAsync joins the write lock's queue before it returns an unfinished task.
                    signalled = true;
                    if (!pending.IsCompleted)
                    {
                        Interlocked.Increment(ref stats.Queued);
                    }

                    stats.Entered();
                }

                using var transaction = await pending.ConfigureAwait(false);
                var open = Interlocked.Increment(ref stats.Open);
                InterlockedMax(ref stats.MaxOpen, open);
                try
                {
                    var current = store.Read(transaction, path) is { } json ? JsonText.Read(json) : null;
                    var next = current switch
                    {
                        null => 1L,
                        long n => n + 1,
                        _ => throw new InvalidOperationException($"the value at {path} is {Show(current)}, not an integer"),
                    };
                    store.Write(transaction, path, next.ToString(CultureInfo.InvariantCulture));
                }
                finally
                {
                    // Before Commit: Commit releases the write lock, and the next writer may count itself open before
                    // this one would, which would report two open writers that never overlapped.
                    Interlocked.Decrement(ref stats.Open);
                }

                store.Commit(transaction);
            }

            Interlocked.Increment(ref stats.Writers);
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            Interlocked.Increment(ref stats.Exceptions);
        }
        finally
        {
            if (!signalled)
            {
                stats.Entered();
            }
        }

        static string Show(object? value) => JsonText.Write(value, "store.contend");
    }

    private static void Read(IProductStore store, string path, ContendStats stats)
    {
        try
        {
            using (var transaction = store.BeginRead())
            {
                store.Read(transaction, path);
            }

            // Held is cleared before the held transaction commits, so a read that waited on its write lock sees 0.
            Interlocked.Increment(ref stats.Reads);
            if (Volatile.Read(ref stats.Held) != 0)
            {
                Interlocked.Increment(ref stats.ReadsWhileHeld);
            }
        }
        catch (Exception)
        {
            Interlocked.Increment(ref stats.Exceptions);
        }
    }

    private static void InterlockedMax(ref int target, int value)
    {
        var current = Volatile.Read(ref target);
        while (value > current)
        {
            var seen = Interlocked.CompareExchange(ref target, value, current);
            if (seen == current)
            {
                return;
            }

            current = seen;
        }
    }

    // A wait the step's token ends (timeoutSec): the readers or writers blocked, which is the failure under test.
    private static void Wait(StepReader step, Task all)
    {
        try
        {
            all.WaitAsync(step.Request.Cancellation).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) when (step.Request.Cancellation.IsCancellationRequested)
        {
            throw HandlerErrors.TimedOut(step.Request, $"{step.Action}: the readers or writers did not finish");
        }
    }

    private static OrderedMap ErrorOf(Exception exception)
    {
        if (exception is AggregateException { InnerExceptions: [var inner] })
        {
            exception = inner;
        }

        var error = new OrderedMap();
        error.Set("type", exception is ProductStoreException ? ProductStoreException.ProductTypeName : exception.GetType().Name);
        error.Set("message", exception.Message);
        error.Set("code", (exception as ProductStoreException)?.Code);
        return error;
    }

    private static string Pointer(StepReader step)
    {
        var path = step.RequiredText("path");
        return path.StartsWith('/') ? path : throw step.Fail($"parameter 'path' is '{path}'; a store path is a JSON pointer such as /counter");
    }

    private static int NonNegative(StepReader step, string name) => step.Int32(name) switch
    {
        null => 0,
        < 0 and var negative => throw step.Fail($"parameter '{name}' is {negative}; it cannot be negative"),
        var count => count.Value,
    };

    // No timeoutMs waits without a bound (until the step's timeoutSec); 0 does not wait.
    private static TimeSpan Timeout(StepReader step) => step.Int32("timeoutMs") switch
    {
        null => System.Threading.Timeout.InfiniteTimeSpan,
        < 0 and var negative => throw step.Fail($"parameter 'timeoutMs' is {negative}; it cannot be negative"),
        var ms => TimeSpan.FromMilliseconds(ms.Value),
    };

    // cancelAfterMs: 0 is an already-cancelled token; the step's own token cancels the wait too.
    private static CancellationTokenSource CancelAfter(StepReader step)
    {
        var cancel = CancellationTokenSource.CreateLinkedTokenSource(step.Request.Cancellation);
        switch (step.Int32("cancelAfterMs"))
        {
            case null:
                break;
            case 0:
                cancel.Cancel();
                break;
            case < 0 and var negative:
                cancel.Dispose();
                throw step.Fail($"parameter 'cancelAfterMs' is {negative}; it cannot be negative");
            case var ms:
                cancel.CancelAfter(ms.Value);
                break;
        }

        return cancel;
    }

    private static bool Bind(StepReader step, StoreEntry entry, string name, IProductStoreTransaction transaction)
    {
        if (!entry.TryBind(name, transaction))
        {
            transaction.Dispose();
            throw step.Fail($"transaction '{name}' is still open; commit, abort or dispose it before beginning another under that name");
        }

        return true;
    }

    private StoreEntry EntryOf(StepReader step)
    {
        var name = step.Text("store")!;
        return this.Case.Items.TryGetValue(StoreEntry.KeyOf(name), out var item) && item is StoreEntry entry
            ? entry
            : throw step.Fail($"no store named '{name}' in this case; create it with store.create first");
    }

    private sealed class ContendStats
    {
#pragma warning disable SA1401 // Fields are updated with Interlocked.
        public int Open;
        public int MaxOpen;
        public int Held;
        public int Exceptions;
        public int Reads;
        public int ReadsWhileHeld;
        public int Writers;
        public int Queued;
        public int Unqueued;
#pragma warning restore SA1401

        // Completes once every writer has called BeginWriteAsync (or ended without calling it).
        public TaskCompletionSource AllQueued { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Entered()
        {
            if (Interlocked.Decrement(ref this.Unqueued) == 0)
            {
                this.AllQueued.TrySetResult();
            }
        }
    }
}
