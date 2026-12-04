// -----------------------------------------------------------------------
// <copyright file="RegoArray.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime;

using System.Collections;
using System.Collections.Immutable;

/// <summary>Immutable Rego array; ordered element-wise, then shorter first.</summary>
public sealed class RegoArray : RegoValue, IReadOnlyList<RegoValue>
{
    private int hash;

    /// <summary>Initializes a new instance of the <see cref="RegoArray"/> class.</summary>
    /// <exception cref="ArgumentNullException">An element is <see langword="null"/>.</exception>
    public RegoArray(ImmutableArray<RegoValue> items)
    {
        items = items.IsDefault ? [] : items;
        foreach (var item in items)
        {
            ArgumentNullException.ThrowIfNull(item, nameof(items));
        }

        this.Items = items;
    }

    /// <summary>Initializes a new instance of the <see cref="RegoArray"/> class.</summary>
    public RegoArray(IEnumerable<RegoValue> items)
        : this(items?.ToImmutableArray() ?? throw new ArgumentNullException(nameof(items)))
    {
    }

    /// <summary>Gets the empty array.</summary>
    public static RegoArray Empty { get; } = new(ImmutableArray<RegoValue>.Empty);

    /// <summary>Gets the elements.</summary>
    public ImmutableArray<RegoValue> Items { get; }

    /// <inheritdoc/>
    public int Count => this.Items.Length;

    /// <inheritdoc/>
    public override RegoValueKind Kind => RegoValueKind.Array;

    /// <inheritdoc/>
    public RegoValue this[int index] => this.Items[index];

    /// <inheritdoc/>
    public IEnumerator<RegoValue> GetEnumerator() => ((IEnumerable<RegoValue>)this.Items).GetEnumerator();

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        if (this.hash == 0)
        {
            var combined = new HashCode();
            combined.Add(this.Items.Length);
            foreach (var item in this.Items)
            {
                combined.Add(item);
            }

            // 0 marks "not computed"; benign race, every thread computes the same value.
            this.hash = combined.ToHashCode() | 1;
        }

        return this.hash;
    }

    /// <inheritdoc/>
    public override string ToString() => "[" + string.Join(", ", this.Items) + "]";

    private protected override int CompareSameKind(RegoValue other) => CompareSequences(this.Items, ((RegoArray)other).Items);

    private protected override bool EqualsSameKind(RegoValue other)
    {
        var array = (RegoArray)other;
        var items = array.Items;
        if (items.Length != this.Items.Length || (this.hash != 0 && array.hash != 0 && this.hash != array.hash))
        {
            return false;
        }

        for (var i = 0; i < items.Length; i++)
        {
            if (!this.Items[i].Equals(items[i]))
            {
                return false;
            }
        }

        return true;
    }
}
