// -----------------------------------------------------------------------
// <copyright file="RegoSet.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime;

using System.Collections;
using System.Collections.Immutable;

/// <summary>
/// Immutable Rego set: hash-based membership, enumerated in sorted order because result order is
/// observable. Ordered element-wise over the sorted view, then size.
/// </summary>
public sealed class RegoSet : RegoValue, IReadOnlyCollection<RegoValue>
{
    private readonly ImmutableHashSet<RegoValue> set;
    private ImmutableArray<RegoValue> sorted;
    private int hash;

    /// <summary>Initializes a new instance of the <see cref="RegoSet"/> class; duplicates collapse.</summary>
    public RegoSet(IEnumerable<RegoValue> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var builder = ImmutableHashSet.CreateBuilder<RegoValue>();
        foreach (var item in items)
        {
            ArgumentNullException.ThrowIfNull(item, nameof(items));
            builder.Add(item);
        }

        this.set = builder.ToImmutable();
    }

    private RegoSet(ImmutableHashSet<RegoValue> set)
    {
        this.set = set;
    }

    /// <summary>Gets the empty set.</summary>
    public static RegoSet Empty { get; } = new(ImmutableHashSet<RegoValue>.Empty);

    /// <inheritdoc/>
    public override RegoValueKind Kind => RegoValueKind.Set;

    /// <inheritdoc/>
    public int Count => this.set.Count;

    /// <summary>Gets the elements in sorted order.</summary>
    public ImmutableArray<RegoValue> Items
    {
        get
        {
            if (this.sorted.IsDefault)
            {
                var items = this.set.ToArray();
                Array.Sort(items, RegoValue.Compare);
                ImmutableInterlocked.InterlockedInitialize(ref this.sorted, ImmutableArray.Create(items));
            }

            return this.sorted;
        }
    }

    /// <summary>Returns whether <paramref name="item"/> is a member.</summary>
    public bool Contains(RegoValue item) => this.set.Contains(item);

    /// <summary>Returns a copy including <paramref name="item"/>.</summary>
    public RegoSet Add(RegoValue item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var updated = this.set.Add(item);
        return ReferenceEquals(updated, this.set) ? this : new RegoSet(updated);
    }

    /// <summary>Returns a copy without <paramref name="item"/>.</summary>
    public RegoSet Remove(RegoValue item)
    {
        var updated = this.set.Remove(item);
        return ReferenceEquals(updated, this.set) ? this : new RegoSet(updated);
    }

    /// <summary>Enumerates elements in sorted order.</summary>
    public IEnumerator<RegoValue> GetEnumerator() => ((IEnumerable<RegoValue>)this.Items).GetEnumerator();

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        if (this.hash == 0)
        {
            this.hash = UnorderedHash(this.set.Select(e => e.GetHashCode()), this.set.Count) | 1;
        }

        return this.hash;
    }

    /// <inheritdoc/>
    public override string ToString() => this.Count == 0 ? "set()" : "{" + string.Join(", ", this.Items) + "}";

    private protected override int CompareSameKind(RegoValue other) => CompareSequences(this.Items, ((RegoSet)other).Items);

    private protected override bool EqualsSameKind(RegoValue other)
    {
        var otherSet = (RegoSet)other;
        return this.Count == otherSet.Count && this.GetHashCode() == otherSet.GetHashCode() && this.set.SetEquals(otherSet.set);
    }
}
