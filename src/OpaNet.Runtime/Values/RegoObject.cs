// -----------------------------------------------------------------------
// <copyright file="RegoObject.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime;

using System.Collections;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

/// <summary>
/// Immutable Rego object: hash-based lookup by any <see cref="RegoValue"/> key, enumerated in sorted key
/// order because result order is observable. Ordered by sorted (key, value) pairs, then size.
/// </summary>
public sealed class RegoObject : RegoValue, IReadOnlyDictionary<RegoValue, RegoValue>
{
    private readonly ImmutableDictionary<RegoValue, RegoValue> map;
    private ImmutableArray<RegoValue> sortedKeys;
    private int hash;

    /// <summary>Initializes a new instance of the <see cref="RegoObject"/> class; a later duplicate key wins.</summary>
    public RegoObject(IEnumerable<KeyValuePair<RegoValue, RegoValue>> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var builder = ImmutableDictionary.CreateBuilder<RegoValue, RegoValue>();
        foreach (var (key, value) in entries)
        {
            ArgumentNullException.ThrowIfNull(key, nameof(entries));
            ArgumentNullException.ThrowIfNull(value, nameof(entries));
            builder[key] = value;
        }

        this.map = builder.ToImmutable();
    }

    private RegoObject(ImmutableDictionary<RegoValue, RegoValue> map)
    {
        this.map = map;
    }

    /// <summary>Gets the empty object.</summary>
    public static RegoObject Empty { get; } = new(ImmutableDictionary<RegoValue, RegoValue>.Empty);

    /// <inheritdoc/>
    public override RegoValueKind Kind => RegoValueKind.Object;

    /// <inheritdoc/>
    public int Count => this.map.Count;

    /// <summary>Gets the keys in sorted order.</summary>
    public ImmutableArray<RegoValue> Keys
    {
        get
        {
            if (this.sortedKeys.IsDefault)
            {
                var keys = this.map.Keys.ToArray();
                Array.Sort(keys, RegoValue.Compare);
                ImmutableInterlocked.InterlockedInitialize(ref this.sortedKeys, ImmutableArray.Create(keys));
            }

            return this.sortedKeys;
        }
    }

    /// <summary>Gets the values in sorted key order.</summary>
    public IEnumerable<RegoValue> Values => this.Keys.Select(k => this.map[k]);

    /// <inheritdoc/>
    IEnumerable<RegoValue> IReadOnlyDictionary<RegoValue, RegoValue>.Keys => this.Keys;

    /// <inheritdoc/>
    public RegoValue this[RegoValue key] => this.map[key];

    /// <summary>Creates an object with string keys; a later duplicate key wins.</summary>
    public static RegoObject FromStringKeys(IEnumerable<KeyValuePair<string, RegoValue>> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return new RegoObject(entries.Select(e => KeyValuePair.Create<RegoValue, RegoValue>(new RegoString(e.Key), e.Value)));
    }

    /// <inheritdoc/>
    public bool ContainsKey(RegoValue key) => this.map.ContainsKey(key);

    /// <inheritdoc/>
    public bool TryGetValue(RegoValue key, [MaybeNullWhen(false)] out RegoValue value) => this.map.TryGetValue(key, out value);

    /// <summary>Returns the value for <paramref name="key"/>, or <see langword="null"/> (undefined).</summary>
    public RegoValue? Get(RegoValue key) => this.map.GetValueOrDefault(key);

    /// <summary>Returns the value for the string key, or <see langword="null"/> (undefined).</summary>
    public RegoValue? Get(string key) => this.map.GetValueOrDefault(new RegoString(key));

    /// <summary>Returns a copy with <paramref name="key"/> set to <paramref name="value"/>.</summary>
    public RegoObject SetItem(RegoValue key, RegoValue value)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(value);
        var updated = this.map.SetItem(key, value);
        return ReferenceEquals(updated, this.map) ? this : new RegoObject(updated);
    }

    /// <summary>Returns a copy without <paramref name="key"/>.</summary>
    public RegoObject Remove(RegoValue key)
    {
        var updated = this.map.Remove(key);
        return ReferenceEquals(updated, this.map) ? this : new RegoObject(updated);
    }

    /// <summary>Enumerates entries in sorted key order.</summary>
    public IEnumerator<KeyValuePair<RegoValue, RegoValue>> GetEnumerator()
    {
        foreach (var key in this.Keys)
        {
            yield return KeyValuePair.Create(key, this.map[key]);
        }
    }

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        if (this.hash == 0)
        {
            this.hash = UnorderedHash(this.map.Select(e => HashCode.Combine(e.Key, e.Value)), this.map.Count) | 1;
        }

        return this.hash;
    }

    /// <inheritdoc/>
    public override string ToString() => "{" + string.Join(", ", this.Select(e => $"{e.Key}: {e.Value}")) + "}";

    private protected override int CompareSameKind(RegoValue other)
    {
        var otherObject = (RegoObject)other;
        var left = this.Keys;
        var right = otherObject.Keys;
        var length = Math.Min(left.Length, right.Length);
        for (var i = 0; i < length; i++)
        {
            var cmp = left[i].CompareTo(right[i]);
            if (cmp == 0)
            {
                cmp = this.map[left[i]].CompareTo(otherObject.map[right[i]]);
            }

            if (cmp != 0)
            {
                return cmp;
            }
        }

        return left.Length.CompareTo(right.Length);
    }

    private protected override bool EqualsSameKind(RegoValue other)
    {
        var otherObject = (RegoObject)other;
        if (this.Count != otherObject.Count || this.GetHashCode() != otherObject.GetHashCode())
        {
            return false;
        }

        foreach (var (key, value) in this.map)
        {
            if (!otherObject.map.TryGetValue(key, out var otherValue) || !value.Equals(otherValue))
            {
                return false;
            }
        }

        return true;
    }
}
