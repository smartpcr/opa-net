// -----------------------------------------------------------------------
// <copyright file="BuiltinDescriptor.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Compiler;

using OpaNet.Rego.Compiler.Types;

/// <summary>
/// One builtin declaration (architecture.md 3.4): the shared entry used by the type checker, the runtime registry
/// (by <see cref="Name"/>) and LSP completion, hover and signature help.
/// </summary>
/// <param name="Name">Builtin name, e.g. <c>count</c> or <c>crypto.sha256</c>.</param>
/// <param name="Decl">Argument and result types from <c>capabilities.json</c>.</param>
/// <param name="Nondeterministic">Whether results may differ between calls with the same arguments (e.g. <c>http.send</c>).</param>
/// <param name="Categories">Documentation categories from <c>builtin_metadata.json</c>, sorted; empty when uncategorized.</param>
/// <param name="Description">Documentation text from <c>builtin_metadata.json</c>, when present.</param>
/// <param name="Infix">The infix operator, e.g. <c>+</c> for <c>plus</c>; <see langword="null"/> for call-only builtins.</param>
public sealed record BuiltinDescriptor(string Name, FunctionType Decl, bool Nondeterministic,
                                       IReadOnlyList<string> Categories, string? Description, string? Infix)
{
    /// <summary>Gets the documentation categories (an immutable snapshot).</summary>
    public IReadOnlyList<string> Categories { get; init => field = Snapshot.Of(value); } = Snapshot.Of(Categories, nameof(Categories));

    /// <summary>Gets a value indicating whether upstream marks the builtin deprecated.</summary>
    public bool Deprecated { get; init; } // additive

    /// <summary>Gets a value indicating whether the builtin is a relation that may yield several results (<c>walk</c>).</summary>
    public bool Relation { get; init; } // additive

    /// <summary>
    /// Gets the argument names and descriptions from <c>builtin_metadata.json</c>, one per <see cref="FunctionType.Args"/>
    /// entry; empty when no metadata is known for the builtin. An immutable snapshot.
    /// </summary>
    public IReadOnlyList<BuiltinParameter> Parameters { get; init => field = Snapshot.Of(value); } = []; // additive

    /// <summary>Gets the result name and description from <c>builtin_metadata.json</c>, when known.</summary>
    public BuiltinParameter? ResultParameter { get; init; } // additive

    /// <summary>Compares every field, including the collections element by element.</summary>
    public bool Equals(BuiltinDescriptor? other) =>
        other is not null
        && (ReferenceEquals(this, other)
            || (string.Equals(this.Name, other.Name, StringComparison.Ordinal)
                && this.Decl.Equals(other.Decl)
                && this.Nondeterministic == other.Nondeterministic
                && this.Deprecated == other.Deprecated
                && this.Relation == other.Relation
                && string.Equals(this.Infix, other.Infix, StringComparison.Ordinal)
                && string.Equals(this.Description, other.Description, StringComparison.Ordinal)
                && this.Categories.SequenceEqual(other.Categories, StringComparer.Ordinal)
                && this.Parameters.SequenceEqual(other.Parameters)
                && Equals(this.ResultParameter, other.ResultParameter)));

    /// <inheritdoc/>
    public override int GetHashCode() =>
        HashCode.Combine(this.Name, this.Decl, this.Nondeterministic, this.Deprecated, this.Relation, this.Infix);
}

/// <summary>Name and description of one builtin argument or result, for signature help and hover.</summary>
/// <param name="Name">Parameter name; <see langword="null"/> when upstream gives none (e.g. <c>internal.print</c>).</param>
/// <param name="Description">Parameter description, when present.</param>
public sealed record BuiltinParameter(string? Name, string? Description);
