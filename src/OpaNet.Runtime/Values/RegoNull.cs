// -----------------------------------------------------------------------
// <copyright file="RegoNull.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime;

/// <summary>The Rego <c>null</c> singleton.</summary>
public sealed class RegoNull : RegoValue
{
    private RegoNull()
    {
    }

    /// <summary>Gets the only instance.</summary>
    public static RegoNull Instance { get; } = new();

    /// <inheritdoc/>
    public override RegoValueKind Kind => RegoValueKind.Null;

    /// <inheritdoc/>
    public override int GetHashCode() => 0x6E756C6C;

    /// <inheritdoc/>
    public override string ToString() => "null";

    private protected override int CompareSameKind(RegoValue other) => 0;
}
