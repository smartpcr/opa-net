// -----------------------------------------------------------------------
// <copyright file="StoreEntry.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Collections.Concurrent;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Product;

/// <summary>
/// A store a case created with <c>store.create</c> and the transactions its <c>store.transact</c> steps named. A name
/// stays bound to its transaction after commit, abort or dispose, so a later step on it reaches the product's own
/// ended-transaction behaviour; <c>case.end</c> disposes every transaction (aborting any still open) and then the store.
/// </summary>
public sealed class StoreEntry : IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, Named> transactions = new(StringComparer.Ordinal);
    private int disposed;

    /// <summary>Initializes a new instance of the <see cref="StoreEntry"/> class.</summary>
    /// <param name="name">The store's name in the case.</param>
    /// <param name="store">The product store; the entry owns it.</param>
    public StoreEntry(string name, IProductStore store)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(store);
        this.Name = name;
        this.Store = store;
    }

    /// <summary>Gets the store's name.</summary>
    public string Name { get; }

    /// <summary>Gets the product store.</summary>
    public IProductStore Store { get; }

    /// <summary>Returns the <see cref="AcceptanceCase.Items"/> key of the store <paramref name="name"/>.</summary>
    public static string KeyOf(string name) => "store:" + name;

    /// <summary>Gets whether <paramref name="name"/> is bound to a transaction no step has ended yet.</summary>
    public bool IsOpen(string name) => this.transactions.TryGetValue(name, out var named) && !named.Ended;

    /// <summary>Binds <paramref name="name"/> to <paramref name="transaction"/>, replacing an ended transaction of that name.</summary>
    /// <returns><see langword="false"/> when the name is bound to a transaction still open; the caller keeps ownership.</returns>
    public bool TryBind(string name, IProductStoreTransaction transaction)
    {
        var added = new Named(transaction);
        while (true)
        {
            if (this.transactions.TryAdd(name, added))
            {
                return true;
            }

            if (this.transactions.TryGetValue(name, out var current))
            {
                if (!current.Ended)
                {
                    return false;
                }

                if (this.transactions.TryUpdate(name, added, current))
                {
                    return true;
                }
            }
        }
    }

    /// <summary>Returns the transaction bound to <paramref name="name"/>, ended or not, or <see langword="null"/>.</summary>
    public IProductStoreTransaction? Find(string name) =>
        this.transactions.TryGetValue(name, out var named) ? named.Transaction : null;

    /// <summary>Records that a step committed, aborted or disposed the transaction bound to <paramref name="name"/>.</summary>
    public void MarkEnded(string name)
    {
        if (this.transactions.TryGetValue(name, out var named))
        {
            named.Ended = true;
        }
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this.disposed, 1) == 0)
        {
            foreach (var named in this.transactions.Values)
            {
                // Idempotent in the product: an ended transaction ignores it, an open write transaction aborts.
                named.Transaction.Dispose();
            }

            this.Store.Dispose();
        }

        return ValueTask.CompletedTask;
    }

    private sealed class Named(IProductStoreTransaction transaction)
    {
        private volatile bool ended;

        public IProductStoreTransaction Transaction { get; } = transaction;

        public bool Ended
        {
            get => this.ended;
            set => this.ended = value;
        }
    }
}
