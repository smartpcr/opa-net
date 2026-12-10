// -----------------------------------------------------------------------
// <copyright file="BridgeStore.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.ProductBridge;

using System.Text;
using System.Text.Json;
using OpaNet.Acceptance.Product;
using OpaNet.Rego.Runtime;

/// <summary>
/// <see cref="IProductStore"/> over an <see cref="InMemoryStore"/>, called through <see cref="IStore"/> and the store's
/// own timed <c>BeginWrite</c> overloads. Only <see cref="StoreException"/> is translated (to
/// <see cref="ProductStoreException"/>, keeping its code); the product's framework exceptions pass through unchanged.
/// </summary>
internal sealed class BridgeStore : IProductStore
{
    private readonly InMemoryStore store;

    public BridgeStore(string dataJson)
    {
        ArgumentNullException.ThrowIfNull(dataJson);
        using var document = JsonDocument.Parse(dataJson);
        var data = RegoValue.FromJson(document.RootElement) as RegoObject
            ?? throw new ArgumentException("store data must be a JSON object", nameof(dataJson));
        this.store = new InMemoryStore(data);
    }

    public IProductStoreTransaction BeginRead() => new Transaction(Translate(() => ((IStore)this.store).BeginRead()));

    public IProductStoreTransaction BeginWrite(TimeSpan timeout, CancellationToken cancellationToken) =>
        new Transaction(Translate(() => this.store.BeginWrite(timeout, cancellationToken)));

    public async Task<IProductStoreTransaction> BeginWriteAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        try
        {
            return new Transaction(await this.store.BeginWriteAsync(timeout, cancellationToken).ConfigureAwait(false));
        }
        catch (StoreException e)
        {
            throw new ProductStoreException(e.Code, e.Message, e);
        }
    }

    public string? Read(IProductStoreTransaction transaction, string path) => Translate(() =>
    {
        var value = ((IStore)this.store).Read(Own(transaction), StorePath.Parse(path));
        return value is null ? null : Json(value);
    });

    public void Write(IProductStoreTransaction transaction, string path, string json) => Translate(() =>
    {
        using var document = JsonDocument.Parse(json);
        ((IStore)this.store).Write(Own(transaction), StorePath.Parse(path), RegoValue.FromJson(document.RootElement));
        return true;
    });

    public void Commit(IProductStoreTransaction transaction) => Translate(() =>
    {
        ((IStore)this.store).Commit(Own(transaction));
        return true;
    });

    public void Dispose() => this.store.Dispose();

    private static IStoreTransaction Own(IProductStoreTransaction transaction) =>
        transaction is Transaction own ? own.Inner : throw new ArgumentException("not a transaction of this bridge", nameof(transaction));

    private static T Translate<T>(Func<T> operation)
    {
        try
        {
            return operation();
        }
        catch (StoreException e)
        {
            throw new ProductStoreException(e.Code, e.Message, e);
        }
    }

    private static string Json(RegoValue value)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            value.WriteJson(writer);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private sealed class Transaction(IStoreTransaction inner) : IProductStoreTransaction
    {
        public IStoreTransaction Inner { get; } = inner;

        public bool IsWrite => this.Inner.IsWrite;

        public void Dispose() => this.Inner.Dispose();
    }
}
