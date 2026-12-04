// -----------------------------------------------------------------------
// <copyright file="RegoBoolean.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime;

/// <summary>The Rego booleans; only <see cref="True"/> and <see cref="False"/> exist (false &lt; true).</summary>
public sealed class RegoBoolean : RegoValue
{
    private RegoBoolean(bool value)
    {
        this.Value = value;
    }

    /// <summary>Gets <c>true</c>.</summary>
    public static RegoBoolean True { get; } = new(true);

    /// <summary>Gets <c>false</c>.</summary>
    public static RegoBoolean False { get; } = new(false);

    /// <summary>Gets the CLR value.</summary>
    public bool Value { get; }

    /// <inheritdoc/>
    public override RegoValueKind Kind => RegoValueKind.Boolean;

    /// <summary>Returns the singleton for <paramref name="value"/>.</summary>
    public static RegoBoolean Of(bool value) => value ? True : False;

    /// <inheritdoc/>
    public override int GetHashCode() => this.Value ? 1 : 2;

    /// <inheritdoc/>
    public override string ToString() => this.Value ? "true" : "false";

    private protected override int CompareSameKind(RegoValue other) => this.Value.CompareTo(((RegoBoolean)other).Value);
}
