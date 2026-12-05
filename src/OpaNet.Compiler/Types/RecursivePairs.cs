// -----------------------------------------------------------------------
// <copyright file="RecursivePairs.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Compiler.Types;

using System.Runtime.CompilerServices;

/// <summary>
/// The pairs of types a structural relation (compare, unify, merge) is currently relating across a
/// <see cref="RecursiveType"/>. Every cycle in a type passes through a <see cref="RecursiveType"/>, and a type graph has
/// finitely many nodes, so a walk that records each pair it enters through one meets a recorded pair again on any cycle
/// and can stop there. Pairs are keyed by reference: structural equality would itself recurse into the cycle.
/// </summary>
internal sealed class RecursivePairs
{
    private readonly HashSet<(RegoType? A, RegoType? B)> active = new(PairComparer.Instance);

    /// <summary>Records the pair; false when it is already being related (a cycle closed).</summary>
    public bool Enter(RegoType? a, RegoType? b) => this.active.Add((a, b));

    /// <summary>Forgets the pair once relating it is finished.</summary>
    public void Exit(RegoType? a, RegoType? b) => this.active.Remove((a, b));

    private sealed class PairComparer : IEqualityComparer<(RegoType? A, RegoType? B)>
    {
        public static readonly PairComparer Instance = new();

        public bool Equals((RegoType? A, RegoType? B) x, (RegoType? A, RegoType? B) y) =>
            ReferenceEquals(x.A, y.A) && ReferenceEquals(x.B, y.B);

        public int GetHashCode((RegoType? A, RegoType? B) pair) =>
            HashCode.Combine(RuntimeHelpers.GetHashCode(pair.A), RuntimeHelpers.GetHashCode(pair.B));
    }
}
