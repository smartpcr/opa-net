// -----------------------------------------------------------------------
// <copyright file="IRandom.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime;

using System.Security.Cryptography;

/// <summary>Random-number seam for <c>rand.*</c> and <c>uuid.*</c> builtins (C-43). Implementations are thread-safe.</summary>
public interface IRandom
{
    /// <summary>Returns a uniformly distributed integer in <c>[0, maxExclusive)</c>.</summary>
    /// <param name="maxExclusive">The exclusive upper bound; must be positive.</param>
    int NextInt32(int maxExclusive);

    /// <summary>Fills <paramref name="buffer"/> with random bytes.</summary>
    void NextBytes(Span<byte> buffer);
}

/// <summary>The default <see cref="IRandom"/>: the operating system's cryptographic generator.</summary>
public sealed class SystemRandom : IRandom
{
    private SystemRandom()
    {
    }

    /// <summary>Gets the shared instance.</summary>
    public static SystemRandom Instance { get; } = new();

    /// <inheritdoc/>
    public int NextInt32(int maxExclusive)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxExclusive);
        return RandomNumberGenerator.GetInt32(maxExclusive);
    }

    /// <inheritdoc/>
    public void NextBytes(Span<byte> buffer) => RandomNumberGenerator.Fill(buffer);
}

/// <summary>
/// A deterministic <see cref="IRandom"/> for tests and for <see cref="EvalOptions.Seed"/>: the same seed yields the
/// same sequence.
/// </summary>
public sealed class SeededRandom : IRandom
{
    private readonly Random random;
    private readonly Lock gate = new();

    /// <summary>Initializes a new instance of the <see cref="SeededRandom"/> class.</summary>
    /// <param name="seed">The seed.</param>
    public SeededRandom(int seed)
    {
        this.random = new Random(seed);
        this.Seed = seed;
    }

    /// <summary>Gets the seed.</summary>
    public int Seed { get; }

    /// <inheritdoc/>
    public int NextInt32(int maxExclusive)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxExclusive);
        lock (this.gate)
        {
            return this.random.Next(maxExclusive);
        }
    }

    /// <inheritdoc/>
    public void NextBytes(Span<byte> buffer)
    {
        lock (this.gate)
        {
            this.random.NextBytes(buffer);
        }
    }
}
