// -----------------------------------------------------------------------
// <copyright file="IStore.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime;

/// <summary>A store transaction; disposing an uncommitted write transaction aborts it.</summary>
public interface IStoreTransaction : IDisposable
{
    /// <summary>Gets a value indicating whether the transaction may write.</summary>
    bool IsWrite { get; }
}

/// <summary>Base-document store (architecture.md 3.3): path-based reads and writes under snapshot-isolated transactions.</summary>
public interface IStore
{
    /// <summary>Begins a read transaction that sees the data committed at this moment, unaffected by later commits.</summary>
    IStoreTransaction BeginRead();

    /// <summary>Begins a write transaction; write transactions are serialized (this call waits for the previous one to end).</summary>
    IStoreTransaction BeginWrite();

    /// <summary>Reads the value at <paramref name="path"/>, or <see langword="null"/> when it is undefined.</summary>
    RegoValue? Read(IStoreTransaction transaction, IReadOnlyList<string> path);

    /// <summary>Sets the value at <paramref name="path"/>, creating missing intermediate objects.</summary>
    void Write(IStoreTransaction transaction, IReadOnlyList<string> path, RegoValue value);

    /// <summary>Ends the transaction; for a write transaction, atomically publishes its writes.</summary>
    void Commit(IStoreTransaction transaction);
}

/// <summary>Store errors, with OPA storage error codes.</summary>
public sealed class StoreException : Exception
{
    /// <summary>OPA code for a path that cannot be resolved.</summary>
    public const string NotFoundCode = "storage_not_found_error";

    /// <summary>OPA code for a write the target cannot accept.</summary>
    public const string InvalidPatchCode = "storage_invalid_patch_error";

    /// <summary>Initializes a new instance of the <see cref="StoreException"/> class.</summary>
    public StoreException(string code, string message)
        : base(message)
    {
        this.Code = code;
    }

    /// <summary>Gets the OPA storage error code.</summary>
    public string Code { get; }
}

/// <summary>Store path helpers.</summary>
public static class StorePath
{
    /// <summary>Parses <c>/a/b/0</c> into segments; <c>/</c> is the root (no segments).</summary>
    /// <exception cref="FormatException">The path does not start with <c>/</c>.</exception>
    public static IReadOnlyList<string> Parse(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!path.StartsWith('/'))
        {
            throw new FormatException($"Store path '{path}' must start with '/'.");
        }

        return path.Length == 1 ? [] : path[1..].Split('/');
    }
}
