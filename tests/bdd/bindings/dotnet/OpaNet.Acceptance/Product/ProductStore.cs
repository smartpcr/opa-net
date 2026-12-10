// -----------------------------------------------------------------------
// <copyright file="ProductStore.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Product;

/// <summary>
/// An <c>InMemoryStore</c> on the product side (<c>store.*</c>), driven through <c>IStore</c> and
/// <c>IStoreTransaction</c>. Values cross as JSON text and paths as JSON pointers (<c>/a/b</c>). A product
/// <c>StoreException</c> surfaces as <see cref="ProductStoreException"/>; every other exception (the write lock's
/// <see cref="TimeoutException"/>, a cancelled wait's <see cref="OperationCanceledException"/>, an ended
/// transaction's <see cref="ObjectDisposedException"/>) is the product's own framework exception.
/// </summary>
public interface IProductStore : IDisposable
{
    /// <summary><c>IStore.BeginRead</c>: a snapshot of the data committed now.</summary>
    IProductStoreTransaction BeginRead();

    /// <summary><c>InMemoryStore.BeginWrite(timeout, token)</c>: waits at most <paramref name="timeout"/> for the previous writer.</summary>
    IProductStoreTransaction BeginWrite(TimeSpan timeout, CancellationToken cancellationToken);

    /// <summary><c>InMemoryStore.BeginWriteAsync(timeout, token)</c>: waits without blocking a thread.</summary>
    Task<IProductStoreTransaction> BeginWriteAsync(TimeSpan timeout, CancellationToken cancellationToken);

    /// <summary><c>IStore.Read</c>: the value at <paramref name="path"/> as JSON, or <see langword="null"/> when undefined.</summary>
    string? Read(IProductStoreTransaction transaction, string path);

    /// <summary><c>IStore.Write</c>: sets the value at <paramref name="path"/> to the JSON document <paramref name="json"/>.</summary>
    void Write(IProductStoreTransaction transaction, string path, string json);

    /// <summary><c>IStore.Commit</c>: ends the transaction and, for a write transaction, publishes its writes.</summary>
    void Commit(IProductStoreTransaction transaction);
}

/// <summary>An <c>IStoreTransaction</c>; disposing an uncommitted write transaction aborts it.</summary>
public interface IProductStoreTransaction : IDisposable
{
    /// <summary>Gets a value indicating whether the transaction may write.</summary>
    bool IsWrite { get; }
}

/// <summary>A product <c>StoreException</c>, carried across the load-context boundary with its OPA storage code.</summary>
public sealed class ProductStoreException : Exception
{
    /// <summary>The product exception's type name, as captures report it.</summary>
    public const string ProductTypeName = "StoreException";

    /// <summary>Initializes a new instance of the <see cref="ProductStoreException"/> class.</summary>
    /// <param name="code">The OPA storage error code, such as <c>storage_not_found_error</c>.</param>
    /// <param name="message">The product's message.</param>
    /// <param name="inner">The product exception.</param>
    public ProductStoreException(string code, string message, Exception? inner = null)
        : base(message, inner)
    {
        this.Code = code;
    }

    /// <summary>Gets the OPA storage error code.</summary>
    public string Code { get; }
}
