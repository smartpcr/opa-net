// -----------------------------------------------------------------------
// <copyright file="BlockScopeRules.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.LanguageServer.Blocks;

using System.Text.Json.Serialization;

/// <summary>Where a condition sits, for the <c>and</c>/<c>or</c> scoping rule (C-54).</summary>
[JsonConverter(typeof(WireEnumConverter<BlockContainer>))]
public enum BlockContainer
{
    /// <summary>Directly in a rule's top-level body group.</summary>
    RuleBody,

    /// <summary>In a group written as a braced body: <c>{ ... }</c> operands, <c>not { ... }</c>, <c>every</c> bodies.</summary>
    ExplicitBody,

    /// <summary>In a non-explicit operand of an <c>and</c>/<c>or</c> chain or <c>not (...)</c>.</summary>
    Operand,
}

/// <summary>The containers one condition kind may be placed in.</summary>
/// <param name="Kind">The condition kind (one of <see cref="ConditionKinds.AllKinds"/>).</param>
/// <param name="AllowedIn">The containers that accept it.</param>
public sealed record ScopeRule(string Kind, IReadOnlyList<BlockContainer> AllowedIn);

/// <summary>
/// The scope-rule table shared by the canvas (generated into <c>protocol.ts</c>) and <c>BlockEditPlanner</c> (C-54):
/// iterate and assign blocks bind variables, so they are accepted only directly in a rule body or in an explicit body,
/// never as a bare <c>and</c>/<c>or</c> operand. Every other kind is accepted everywhere.
/// </summary>
public static class BlockScopeRules
{
    private static readonly BlockContainer[] Everywhere = [BlockContainer.RuleBody, BlockContainer.ExplicitBody, BlockContainer.Operand];
    private static readonly BlockContainer[] BodiesOnly = [BlockContainer.RuleBody, BlockContainer.ExplicitBody];

    /// <summary>Gets one rule per condition kind, in <see cref="ConditionKinds.AllKinds"/> order.</summary>
    public static IReadOnlyList<ScopeRule> Table { get; } =
        [.. ConditionKinds.AllKinds.Select(kind => new ScopeRule(kind, BindsVariables(kind) ? BodiesOnly : Everywhere))];

    /// <summary>Returns the container the children of <paramref name="group"/> sit in.</summary>
    /// <param name="group">The receiving group.</param>
    /// <param name="isRuleBody">Whether <paramref name="group"/> is a rule's top-level body.</param>
    /// <returns>The container.</returns>
    public static BlockContainer ContainerOf(GroupBlock group, bool isRuleBody)
    {
        ArgumentNullException.ThrowIfNull(group);
        return isRuleBody ? BlockContainer.RuleBody : group.ExplicitBody ? BlockContainer.ExplicitBody : BlockContainer.Operand;
    }

    /// <summary>Returns whether a condition of <paramref name="kind"/> may be placed in <paramref name="container"/>.</summary>
    /// <param name="kind">The condition kind.</param>
    /// <param name="container">The container.</param>
    /// <returns><see langword="true"/> when allowed; unknown kinds are never allowed.</returns>
    public static bool IsAllowed(string kind, BlockContainer container) =>
        Table.FirstOrDefault(r => string.Equals(r.Kind, kind, StringComparison.Ordinal)) is { } rule && rule.AllowedIn.Contains(container);

    private static bool BindsVariables(string kind) => kind is ConditionKinds.Iterate or ConditionKinds.Assign;
}
