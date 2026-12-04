// -----------------------------------------------------------------------
// <copyright file="InMemoryStore.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime;

using System.Globalization;

/// <summary>
/// In-memory <see cref="IStore"/> over an immutable <see cref="RegoValue"/> tree. A transaction captures the root
/// reference when it begins, so readers are snapshot-isolated without locks; one writer at a time builds a new
/// root and <see cref="Commit"/> publishes it atomically. A single transaction is not thread-safe.
/// </summary>
public sealed class InMemoryStore : IStore, IDisposable
{
    private readonly SemaphoreSlim writeLock = new(1, 1);
    private RegoObject root;
    private int disposed;

    /// <summary>Initializes a new instance of the <see cref="InMemoryStore"/> class.</summary>
    public InMemoryStore(RegoObject? data = null)
    {
        this.root = data ?? RegoObject.Empty;
    }

    /// <inheritdoc/>
    /// <exception cref="ObjectDisposedException">The store has been disposed.</exception>
    public IStoreTransaction BeginRead()
    {
        this.ThrowIfDisposed();
        return new Transaction(this, Volatile.Read(ref this.root), isWrite: false);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Waits without a bound. The write lock is not re-entrant: a write transaction that is never committed or
    /// disposed, or a nested <c>BeginWrite</c> on the same logical flow, blocks every later writer. Hosts (CLI,
    /// server) should prefer <see cref="BeginWrite(TimeSpan, CancellationToken)"/> or
    /// <see cref="BeginWriteAsync(CancellationToken)"/> so a stuck writer surfaces as an exception.
    /// </remarks>
    public IStoreTransaction BeginWrite() => this.BeginWrite(Timeout.InfiniteTimeSpan, CancellationToken.None);

    /// <summary>Begins a write transaction, waiting for the previous writer until <paramref name="cancellationToken"/> is canceled.</summary>
    /// <exception cref="OperationCanceledException">The wait was canceled; no transaction was started.</exception>
    public IStoreTransaction BeginWrite(CancellationToken cancellationToken) =>
        this.BeginWrite(Timeout.InfiniteTimeSpan, cancellationToken);

    /// <summary>Begins a write transaction, waiting at most <paramref name="timeout"/> for the previous writer to end.</summary>
    /// <param name="timeout">The maximum wait, or <see cref="Timeout.InfiniteTimeSpan"/> to wait without a bound.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <exception cref="TimeoutException">Another write transaction is still open after <paramref name="timeout"/>.</exception>
    /// <exception cref="OperationCanceledException">The wait was canceled; no transaction was started.</exception>
    public IStoreTransaction BeginWrite(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        this.ThrowIfDisposed();
        if (!this.writeLock.Wait(timeout, cancellationToken))
        {
            throw WriteTimeout(timeout);
        }

        return this.StartWrite();
    }

    /// <summary>Asynchronously begins a write transaction without blocking a thread while the previous writer is open.</summary>
    /// <exception cref="OperationCanceledException">The wait was canceled; no transaction was started.</exception>
    public Task<IStoreTransaction> BeginWriteAsync(CancellationToken cancellationToken = default) =>
        this.BeginWriteAsync(Timeout.InfiniteTimeSpan, cancellationToken);

    /// <summary>Asynchronously begins a write transaction, waiting at most <paramref name="timeout"/> for the previous writer.</summary>
    /// <exception cref="TimeoutException">Another write transaction is still open after <paramref name="timeout"/>.</exception>
    /// <exception cref="OperationCanceledException">The wait was canceled; no transaction was started.</exception>
    public async Task<IStoreTransaction> BeginWriteAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        this.ThrowIfDisposed();
        if (!await this.writeLock.WaitAsync(timeout, cancellationToken).ConfigureAwait(false))
        {
            throw WriteTimeout(timeout);
        }

        return this.StartWrite();
    }

    /// <inheritdoc/>
    public RegoValue? Read(IStoreTransaction transaction, IReadOnlyList<string> path)
    {
        ArgumentNullException.ThrowIfNull(path);
        RegoValue? node = this.Own(transaction).Root;
        foreach (var segment in path)
        {
            node = node switch
            {
                RegoObject obj => obj.Get(segment),
                RegoArray array => TryParseIndex(segment, out var index) && index < array.Count ? array[index] : null,
                _ => null,
            };

            if (node is null)
            {
                return null;
            }
        }

        return node;
    }

    /// <inheritdoc/>
    public void Write(IStoreTransaction transaction, IReadOnlyList<string> path, RegoValue value)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(value);
        var own = this.Own(transaction);
        if (!own.IsWrite)
        {
            throw new InvalidOperationException("Cannot write in a read transaction.");
        }

        own.Root = SetAt(own.Root, path, 0, value) as RegoObject
            ?? throw new StoreException(StoreException.InvalidPatchCode, "The store root must be an object.");
    }

    /// <inheritdoc/>
    public void Commit(IStoreTransaction transaction)
    {
        var own = this.Own(transaction);
        if (own.IsWrite)
        {
            Volatile.Write(ref this.root, own.Root);
        }

        own.End();
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Open transactions are not committed. Disposing them afterwards is a no-op that does not throw; any other use
    /// of them, or of the store, throws <see cref="ObjectDisposedException"/>.
    /// </remarks>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this.disposed, 1) == 0)
        {
            this.writeLock.Dispose();
        }
    }

    private static TimeoutException WriteTimeout(TimeSpan timeout) =>
        new($"Timed out after {timeout} waiting for the store write lock; another write transaction was not committed or disposed.");

    private static RegoValue SetAt(RegoValue node, IReadOnlyList<string> path, int depth, RegoValue value)
    {
        if (depth == path.Count)
        {
            return value;
        }

        var segment = path[depth];
        switch (node)
        {
            case RegoObject obj:
                var key = new RegoString(segment);
                return obj.SetItem(key, SetAt(obj.Get(key) ?? RegoObject.Empty, path, depth + 1, value));
            case RegoArray array when segment == "-" || (TryParseIndex(segment, out var index) && index <= array.Count):
                // "-" (JSON Patch) or the length appends; an existing index replaces.
                var position = segment == "-" ? array.Count : int.Parse(segment, CultureInfo.InvariantCulture);
                var child = position < array.Count ? array[position] : RegoObject.Empty;
                var updated = SetAt(child, path, depth + 1, value);
                return new RegoArray(position < array.Count ? array.Items.SetItem(position, updated) : array.Items.Add(updated));
            default:
                throw new StoreException(
                    StoreException.NotFoundCode,
                    $"Cannot write '/{string.Join('/', path)}': segment '{segment}' is not addressable in a {node.Kind}.");
        }
    }

    // Array indexes are canonical non-negative decimal integers ("0", "12"; not "01", "+1", "-1").
    private static bool TryParseIndex(string segment, out int index)
    {
        index = -1;
        return segment.Length > 0
            && (segment.Length == 1 || segment[0] != '0')
            && !segment.AsSpan().ContainsAnyExceptInRange('0', '9')
            && int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out index);
    }

    // Caller holds the write lock. Read the root only now so this writer starts from the last commit.
    private Transaction StartWrite()
    {
        var transaction = new Transaction(this, Volatile.Read(ref this.root), isWrite: true);
        if (this.IsDisposed)
        {
            // Disposed while this caller waited for the lock; give it back (if it still exists) and refuse.
            transaction.End();
            this.ThrowIfDisposed();
        }

        return transaction;
    }

    private bool IsDisposed => Volatile.Read(ref this.disposed) != 0;

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(this.IsDisposed, this);

    private Transaction Own(IStoreTransaction transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        if (transaction is not Transaction own || !ReferenceEquals(own.Store, this))
        {
            throw new ArgumentException("The transaction does not belong to this store.", nameof(transaction));
        }

        this.ThrowIfDisposed();
        ObjectDisposedException.ThrowIf(own.Ended, own);
        return own;
    }

    private sealed class Transaction(InMemoryStore store, RegoObject root, bool isWrite) : IStoreTransaction
    {
        private int ended;

        public InMemoryStore Store { get; } = store;

        public RegoObject Root { get; set; } = root;

        public bool IsWrite { get; } = isWrite;

        public bool Ended => Volatile.Read(ref this.ended) != 0;

        // Idempotent and never throws; a write transaction releases the store's write lock exactly once, unless the
        // store (and so the lock) is already disposed, keeping using-blocks over transactions safe after disposal.
        public void End()
        {
            if (Interlocked.Exchange(ref this.ended, 1) != 0 || !this.IsWrite || this.Store.IsDisposed)
            {
                return;
            }

            try
            {
                this.Store.writeLock.Release();
            }
            catch (ObjectDisposedException)
            {
                // The store was disposed between the check above and Release.
            }
        }

        public void Dispose() => this.End();
    }
}
