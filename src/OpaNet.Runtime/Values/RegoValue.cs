// -----------------------------------------------------------------------
// <copyright file="RegoValue.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime;

/// <summary>Kind of a <see cref="RegoValue"/>. Declaration order is the OPA sort order (C-8).</summary>
public enum RegoValueKind
{
    /// <summary><c>null</c>.</summary>
    Null,

    /// <summary><c>true</c> / <c>false</c>.</summary>
    Boolean,

    /// <summary>Arbitrary-precision number.</summary>
    Number,

    /// <summary>Unicode string.</summary>
    String,

    /// <summary>Ordered array.</summary>
    Array,

    /// <summary>Object with arbitrary value keys.</summary>
    Object,

    /// <summary>Set of values.</summary>
    Set,
}

/// <summary>
/// Immutable Rego value. <see cref="CompareTo"/> implements the OPA total order
/// null &lt; boolean &lt; number &lt; string &lt; array &lt; object &lt; set, and
/// <see cref="Equals(RegoValue)"/> / <see cref="GetHashCode"/> are consistent with it.
/// </summary>
public abstract class RegoValue : IEquatable<RegoValue>, IComparable<RegoValue>, IComparable
{
    private protected RegoValue()
    {
    }

    /// <summary>Gets the kind of the value.</summary>
    public abstract RegoValueKind Kind { get; }

    public static bool operator ==(RegoValue? left, RegoValue? right) => left is null ? right is null : left.Equals(right);

    public static bool operator !=(RegoValue? left, RegoValue? right) => !(left == right);

    public static bool operator <(RegoValue? left, RegoValue? right) => Compare(left, right) < 0;

    public static bool operator >(RegoValue? left, RegoValue? right) => Compare(left, right) > 0;

    public static bool operator <=(RegoValue? left, RegoValue? right) => Compare(left, right) <= 0;

    public static bool operator >=(RegoValue? left, RegoValue? right) => Compare(left, right) >= 0;

    /// <summary>Compares two values; <see langword="null"/> sorts first.</summary>
    public static int Compare(RegoValue? left, RegoValue? right) =>
        left is null ? (right is null ? 0 : -1) : left.CompareTo(right);

    /// <summary>Converts a <see cref="System.Text.Json.JsonElement"/>, preserving raw number text (<see cref="RegoNumber.RawText"/>).</summary>
    public static RegoValue FromJson(System.Text.Json.JsonElement element) => RegoJson.FromJsonElement(element);

    /// <summary>Writes this value as JSON with sorted object keys (see <see cref="RegoJson.Write"/>).</summary>
    public void WriteJson(System.Text.Json.Utf8JsonWriter writer) => RegoJson.Write(writer, this);

    /// <inheritdoc/>
    public int CompareTo(RegoValue? other)
    {
        if (other is null)
        {
            return 1;
        }

        if (ReferenceEquals(this, other))
        {
            return 0;
        }

        var byKind = ((int)this.Kind).CompareTo((int)other.Kind);
        return byKind != 0 ? byKind : this.CompareSameKind(other);
    }

    /// <inheritdoc/>
    int IComparable.CompareTo(object? obj) => obj is null or RegoValue
        ? this.CompareTo((RegoValue?)obj)
        : throw new ArgumentException("Object must be a RegoValue.", nameof(obj));

    /// <inheritdoc/>
    public bool Equals(RegoValue? other) =>
        other is not null && (ReferenceEquals(this, other) || (this.Kind == other.Kind && this.EqualsSameKind(other)));

    /// <inheritdoc/>
    public sealed override bool Equals(object? obj) => this.Equals(obj as RegoValue);

    /// <inheritdoc/>
    public abstract override int GetHashCode();

    /// <summary>Compares with a value of the same <see cref="Kind"/>.</summary>
    private protected abstract int CompareSameKind(RegoValue other);

    /// <summary>Equality with a value of the same <see cref="Kind"/>; must agree with <see cref="CompareSameKind"/> == 0.</summary>
    private protected virtual bool EqualsSameKind(RegoValue other) => this.CompareSameKind(other) == 0;

    /// <summary>Order-independent hash of a collection, consistent with set/object equality.</summary>
    private protected static int UnorderedHash(IEnumerable<int> hashes, int count)
    {
        var sum = 0UL;
        foreach (var hash in hashes)
        {
            // Mix each element so permutations collide but simple cancellations (a + b == c + d) are rare.
            var x = (ulong)(uint)hash * 0x9E3779B97F4A7C15UL;
            sum += x ^ (x >> 29);
        }

        return HashCode.Combine(count, sum);
    }

    /// <summary>Lexicographic comparison of two sorted sequences, shorter first on a common prefix.</summary>
    private protected static int CompareSequences(IReadOnlyList<RegoValue> left, IReadOnlyList<RegoValue> right)
    {
        var length = Math.Min(left.Count, right.Count);
        for (var i = 0; i < length; i++)
        {
            var cmp = left[i].CompareTo(right[i]);
            if (cmp != 0)
            {
                return cmp;
            }
        }

        return left.Count.CompareTo(right.Count);
    }
}
