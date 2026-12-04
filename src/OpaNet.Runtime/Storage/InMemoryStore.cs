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

    /// <summary>Initializes a new instance of the <see cref="InMemoryStore"/> class.</summary>
    public InMemoryStore(RegoObject? data = null)
    {
        this.root = data ?? RegoObject.Empty;
    }

    /// <inheritdoc/>
    public IStoreTransaction BeginRead() => new Transaction(this, Volatile.Read(ref this.root), isWrite: false);

    /// <inheritdoc/>
    public IStoreTransaction BeginWrite()
    {
        this.writeLock.Wait();

        // Read the root only after acquiring the lock so this writer starts from the last commit.
        return new Transaction(this, Volatile.Read(ref this.root), isWrite: true);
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
    public void Dispose() => this.writeLock.Dispose();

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

    private Transaction Own(IStoreTransaction transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        if (transaction is not Transaction own || !ReferenceEquals(own.Store, this))
        {
            throw new ArgumentException("The transaction does not belong to this store.", nameof(transaction));
        }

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

        // Idempotent; a write transaction releases the store's write lock exactly once.
        public void End()
        {
            if (Interlocked.Exchange(ref this.ended, 1) == 0 && this.IsWrite)
            {
                this.Store.writeLock.Release();
            }
        }

        public void Dispose() => this.End();
    }
}
