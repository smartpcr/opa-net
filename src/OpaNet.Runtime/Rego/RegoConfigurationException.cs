// -----------------------------------------------------------------------
// <copyright file="RegoConfigurationException.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego;

/// <summary>
/// Raised when a capabilities profile names builtins the registry does not implement (tech-spec 7.1,
/// <c>opanet_missing_builtins</c>).
/// </summary>
public sealed class RegoConfigurationException : RegoException
{
    /// <summary>The catalog code of this exception.</summary>
    public const string MissingBuiltinsCode = "opanet_missing_builtins"; // additive

    /// <summary>Initializes a new instance of the <see cref="RegoConfigurationException"/> class.</summary>
    /// <param name="missingBuiltins">The unimplemented builtin names; must not be empty.</param>
    /// <exception cref="ArgumentException"><paramref name="missingBuiltins"/> is empty.</exception>
    public RegoConfigurationException(IReadOnlyList<string> missingBuiltins)
        : this(Snapshot(missingBuiltins))
    {
    }

    private RegoConfigurationException(string[] missing)
        : base(
            MissingBuiltinsCode,
            $"capabilities name {missing.Length} builtin(s) that are not implemented: {string.Join(", ", missing)}")
    {
        this.MissingBuiltins = missing;
    }

    /// <summary>Gets the unimplemented builtin names, sorted ordinally.</summary>
    public IReadOnlyList<string> MissingBuiltins { get; }

    private static string[] Snapshot(IReadOnlyList<string> missingBuiltins)
    {
        ArgumentNullException.ThrowIfNull(missingBuiltins);
        if (missingBuiltins.Count == 0)
        {
            throw new ArgumentException("At least one missing builtin is required.", nameof(missingBuiltins));
        }

        return missingBuiltins.Order(StringComparer.Ordinal).ToArray();
    }
}
