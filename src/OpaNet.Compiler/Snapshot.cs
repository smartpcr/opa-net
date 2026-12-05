// -----------------------------------------------------------------------
// <copyright file="Snapshot.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Compiler;

using System.Collections.Immutable;

/// <summary>
/// Defensive copies for the collections exposed by the declaration graph, so a caller can neither mutate state
/// through a downcast (<c>IList&lt;T&gt;.Clear</c>) nor through the list it passed in.
/// </summary>
internal static class Snapshot
{
    /// <summary>Returns an immutable copy of <paramref name="items"/>, reusing it when it is already immutable.</summary>
    /// <exception cref="ArgumentNullException">The sequence or one of its items is <see langword="null"/>.</exception>
    public static IReadOnlyList<T> Of<T>(IEnumerable<T> items, string? paramName = null)
    {
        ArgumentNullException.ThrowIfNull(items, paramName);
        var snapshot = items is ImmutableArray<T> array ? array : ImmutableArray.CreateRange(items);
        foreach (var item in snapshot)
        {
            if (item is null)
            {
                throw new ArgumentNullException(paramName, "The collection must not contain null items.");
            }
        }

        return snapshot;
    }

    /// <summary>Returns an immutable copy of <paramref name="items"/>, which may contain <see langword="null"/> items.</summary>
    /// <exception cref="ArgumentNullException">The sequence is <see langword="null"/>.</exception>
    public static IReadOnlyList<T?> OfNullable<T>(IEnumerable<T?> items, string? paramName = null)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(items, paramName);
        return items is ImmutableArray<T?> array ? array : ImmutableArray.CreateRange(items);
    }
}
