// -----------------------------------------------------------------------
// <copyright file="BlockModel.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The canvas wire model of architecture.md 3.6: the brief's ModuleModel / RuleBlock / GroupBlock / ConditionBlock /
// Operand plus the additive fields ModuleModel.version, staleScope, stale, staleRuleIds, RuleBlock kind 'code' with
// text/readOnly, and Operand.expectedType. web/designer/src/lsp/protocol.ts is generated from these records (C-55).
namespace OpaNet.Rego.LanguageServer.Blocks;

using System.Text.Json.Serialization;
using OpaNet.Rego.LanguageServer.Protocol;

/// <summary>How much of a <see cref="ModuleModel"/> is served from last-good projections (architecture.md 3.6.3).</summary>
[JsonConverter(typeof(WireEnumConverter<StaleScope>))]
public enum StaleScope
{
    /// <summary>Every rule is projected from the current text.</summary>
    None,

    /// <summary>Some rules have syntax errors and are served from their last good projection.</summary>
    Rules,

    /// <summary>The package or an import has errors: every rule is stale and the canvas is read-only.</summary>
    Module,
}

/// <summary>The kind of a <see cref="RuleBlock"/>.</summary>
[JsonConverter(typeof(WireEnumConverter<RuleKind>))]
public enum RuleKind
{
    /// <summary><c>name if body</c>: a single value that is <c>true</c> when the body holds.</summary>
    Boolean,

    /// <summary><c>name := value if body</c>.</summary>
    Value,

    /// <summary><c>name contains key if body</c>.</summary>
    Set,

    /// <summary><c>name[key] := value if body</c>.</summary>
    Object,

    /// <summary><c>name(args) := value if body</c>.</summary>
    Function,

    /// <summary><c>default name := value</c>.</summary>
    Default,

    /// <summary>A rule the projector does not model or that has errors and no last good projection; read-only.</summary>
    Code,
}

/// <summary>The kind of a <see cref="GroupBlock"/>.</summary>
[JsonConverter(typeof(WireEnumConverter<GroupKind>))]
public enum GroupKind
{
    /// <summary>Every child holds: a rule body or an <c>and</c> chain.</summary>
    All,

    /// <summary>At least one child holds: an <c>or</c> chain.</summary>
    Any,

    /// <summary>The children do not all hold: <c>not { ... }</c> or <c>not (...)</c>.</summary>
    None,
}

/// <summary>The kind of an <see cref="Operand"/>.</summary>
[JsonConverter(typeof(WireEnumConverter<OperandKind>))]
public enum OperandKind
{
    /// <summary>A reference or variable, e.g. <c>input.user.role</c>.</summary>
    Ref,

    /// <summary>A scalar literal, e.g. <c>"admin"</c>, <c>1</c>, <c>true</c>, <c>null</c>.</summary>
    Literal,

    /// <summary>A function call, e.g. <c>count(xs)</c>.</summary>
    Call,

    /// <summary>A template string, e.g. <c>$"user {name}"</c>.</summary>
    Template,

    /// <summary>A <c>__slot_&lt;n&gt;__</c> placeholder the user has not filled yet (architecture.md 3.6.3).</summary>
    Empty,

    /// <summary>Any other term (composite literal, comprehension, arithmetic), shown as source text.</summary>
    Code,
}

/// <summary>The form of an <see cref="IterateBlock"/>.</summary>
[JsonConverter(typeof(WireEnumConverter<IterateForm>))]
public enum IterateForm
{
    /// <summary><c>some x in xs</c>.</summary>
    Some,

    /// <summary><c>every x in xs { ... }</c>.</summary>
    Every,
}

/// <summary>The <c>kind</c> values of <see cref="ConditionBlock"/> variants (the three group kinds plus one per leaf variant).</summary>
public static class ConditionKinds
{
    /// <summary>An <c>all</c> <see cref="GroupBlock"/>.</summary>
    public const string All = "all";

    /// <summary>An <c>any</c> <see cref="GroupBlock"/>.</summary>
    public const string Any = "any";

    /// <summary>A <c>none</c> <see cref="GroupBlock"/>.</summary>
    public const string None = "none";

    /// <summary>A <see cref="CompareBlock"/>.</summary>
    public const string Compare = "compare";

    /// <summary>A <see cref="CallBlock"/>.</summary>
    public const string Call = "call";

    /// <summary>An <see cref="IterateBlock"/>.</summary>
    public const string Iterate = "iterate";

    /// <summary>An <see cref="AssignBlock"/>.</summary>
    public const string Assign = "assign";

    /// <summary>A <see cref="CodeBlock"/>.</summary>
    public const string Code = "code";

    /// <summary>Gets every kind, in wire order.</summary>
    public static IReadOnlyList<string> AllKinds { get; } = [All, Any, None, Compare, Call, Iterate, Assign, Code];
}

/// <summary>The operators a <see cref="CompareBlock"/> can carry (architecture.md 3.6.1).</summary>
public static class CompareOperators
{
    /// <summary>Gets every operator, in wire order.</summary>
    public static IReadOnlyList<string> All { get; } = ["==", "!=", "<", "<=", ">", ">=", "in"];
}

/// <summary>The canvas projection of one document (architecture.md 3.6, 4.4.2 <c>rego/blockModel</c>).</summary>
/// <param name="Uri">The document URI.</param>
/// <param name="Version">The document version the model was computed from.</param>
/// <param name="RegoVersion">The module's effective Rego version: 1 or 2.</param>
/// <param name="Package">The package path as written (e.g. <c>authz.users</c>), or <see langword="null"/> when the package declaration is broken.</param>
/// <param name="Rules">The rules in source order.</param>
/// <param name="StaleScope">Which rules are served from last-good projections.</param>
/// <param name="StaleRuleIds">The ids of the stale rules; every rule id when <paramref name="StaleScope"/> is <see cref="StaleScope.Module"/>.</param>
public sealed record ModuleModel(
    string Uri,
    int Version,
    [property: WireLiterals("1", "2")] int RegoVersion,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Package,
    IReadOnlyList<RuleBlock> Rules,
    StaleScope StaleScope,
    [property: BlockId] IReadOnlyList<string> StaleRuleIds)
{
    /// <summary>Gets a value indicating whether <see cref="StaleScope"/> is not <see cref="StaleScope.None"/>.</summary>
    public bool Stale => this.StaleScope != StaleScope.None;
}

/// <summary>One top-level rule (architecture.md 3.6).</summary>
/// <param name="Id">The block id (stable across edits that do not touch the rule, 3.6.2).</param>
/// <param name="Kind">The rule kind.</param>
/// <param name="Name">The head name; for <see cref="RuleKind.Code"/> the best-effort head name, else <see langword="null"/>.</param>
/// <param name="Range">The rule's range.</param>
/// <param name="Body">The body as an <c>all</c> group without explicit braces; always <see langword="null"/> for <see cref="RuleKind.Code"/> and for rules without a body.</param>
/// <param name="Text">The exact source text of the rule; present iff <paramref name="Kind"/> is <see cref="RuleKind.Code"/>.</param>
/// <param name="ReadOnly">Whether the canvas must not edit the rule: <see langword="true"/> for <c>code</c> rules and stale rules (3.6.3 rule 3).</param>
public sealed record RuleBlock(
    [property: BlockId, JsonPropertyOrder(-2)] string Id,
    [property: JsonPropertyOrder(-1)] RuleKind Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Name,
    Range Range,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] GroupBlock? Body,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Text,
    bool ReadOnly);

/// <summary>
/// A condition inside a rule body (architecture.md 3.6.1): a union discriminated by <c>kind</c>. Serialized as its
/// runtime type without an extra discriminator, because <see cref="GroupBlock"/> carries three <c>kind</c> values.
/// </summary>
/// <param name="Id">The block id.</param>
/// <param name="Range">The condition's range.</param>
[JsonDerivedType(typeof(GroupBlock))]
[JsonDerivedType(typeof(CompareBlock))]
[JsonDerivedType(typeof(CallBlock))]
[JsonDerivedType(typeof(IterateBlock))]
[JsonDerivedType(typeof(AssignBlock))]
[JsonDerivedType(typeof(CodeBlock))]
public abstract record ConditionBlock(
    [property: BlockId, JsonPropertyOrder(-2)] string Id,
    Range Range)
{
    /// <summary>Returns the wire <c>kind</c> (one of <see cref="ConditionKinds.AllKinds"/>).</summary>
    /// <returns>The kind.</returns>
    public abstract string GetConditionKind();
}

/// <summary>A group of conditions: a rule body, an <c>and</c>/<c>or</c> chain or a negation.</summary>
/// <param name="Id">The block id.</param>
/// <param name="Kind">The group kind.</param>
/// <param name="ExplicitBody">Whether the group is written as a braced body <c>{ ... }</c> (so it may hold iterate and assign blocks, C-54).</param>
/// <param name="Children">The conditions in source order.</param>
/// <param name="Range">The group's range.</param>
public sealed record GroupBlock(
    string Id,
    [property: JsonPropertyOrder(-1)] GroupKind Kind,
    bool ExplicitBody,
    IReadOnlyList<ConditionBlock> Children,
    Range Range)
    : ConditionBlock(Id, Range)
{
    /// <inheritdoc/>
    public override string GetConditionKind() => this.Kind switch
    {
        GroupKind.All => ConditionKinds.All,
        GroupKind.Any => ConditionKinds.Any,
        _ => ConditionKinds.None,
    };
}

/// <summary><c>left op right</c> for <c>==</c>, <c>!=</c>, <c>&lt;</c>, <c>&lt;=</c>, <c>&gt;</c>, <c>&gt;=</c> and <c>in</c>.</summary>
/// <param name="Id">The block id.</param>
/// <param name="Op">The operator.</param>
/// <param name="Left">The left operand.</param>
/// <param name="Right">The right operand.</param>
/// <param name="Range">The condition's range.</param>
public sealed record CompareBlock(
    string Id,
    [property: WireLiterals("==", "!=", "<", "<=", ">", ">=", "in")] string Op,
    Operand Left,
    Operand Right,
    Range Range)
    : ConditionBlock(Id, Range)
{
    /// <summary>Gets the wire <c>kind</c>.</summary>
    [JsonPropertyOrder(-1)]
    [WireLiteral]
    public string Kind => ConditionKinds.Compare;

    /// <inheritdoc/>
    public override string GetConditionKind() => this.Kind;
}

/// <summary>A function call used as a statement: <c>f(a, b)</c>.</summary>
/// <param name="Id">The block id.</param>
/// <param name="Name">The function name as written, e.g. <c>startswith</c> or <c>data.lib.f</c>.</param>
/// <param name="Args">The arguments.</param>
/// <param name="Range">The condition's range.</param>
public sealed record CallBlock(string Id, string Name, IReadOnlyList<Operand> Args, Range Range)
    : ConditionBlock(Id, Range)
{
    /// <summary>Gets the wire <c>kind</c>.</summary>
    [JsonPropertyOrder(-1)]
    [WireLiteral]
    public string Kind => ConditionKinds.Call;

    /// <inheritdoc/>
    public override string GetConditionKind() => this.Kind;
}

/// <summary><c>some vars in domain</c> or <c>every vars in domain { body }</c>.</summary>
/// <param name="Id">The block id.</param>
/// <param name="Form">The iteration form.</param>
/// <param name="Vars">The bound variables: <c>[value]</c> or <c>[key, value]</c>.</param>
/// <param name="Domain">The collection iterated over.</param>
/// <param name="Body">The <c>every</c> body as an explicit <c>all</c> group; absent for <c>some</c>.</param>
/// <param name="Range">The condition's range.</param>
public sealed record IterateBlock(
    string Id,
    IterateForm Form,
    IReadOnlyList<string> Vars,
    Operand Domain,
    GroupBlock? Body,
    Range Range)
    : ConditionBlock(Id, Range)
{
    /// <summary>Gets the wire <c>kind</c>.</summary>
    [JsonPropertyOrder(-1)]
    [WireLiteral]
    public string Kind => ConditionKinds.Iterate;

    /// <inheritdoc/>
    public override string GetConditionKind() => this.Kind;
}

/// <summary><c>name := value</c>.</summary>
/// <param name="Id">The block id.</param>
/// <param name="Name">The assigned variable.</param>
/// <param name="Value">The assigned value.</param>
/// <param name="Range">The condition's range.</param>
public sealed record AssignBlock(string Id, string Name, Operand Value, Range Range)
    : ConditionBlock(Id, Range)
{
    /// <summary>Gets the wire <c>kind</c>.</summary>
    [JsonPropertyOrder(-1)]
    [WireLiteral]
    public string Kind => ConditionKinds.Assign;

    /// <inheritdoc/>
    public override string GetConditionKind() => this.Kind;
}

/// <summary>A construct the canvas does not model, shown as its exact source text; read-only.</summary>
/// <param name="Id">The block id.</param>
/// <param name="Text">The exact source text at <paramref name="Range"/>.</param>
/// <param name="Range">The condition's range.</param>
public sealed record CodeBlock(string Id, string Text, Range Range)
    : ConditionBlock(Id, Range)
{
    /// <summary>Gets the wire <c>kind</c>.</summary>
    [JsonPropertyOrder(-1)]
    [WireLiteral]
    public string Kind => ConditionKinds.Code;

    /// <inheritdoc/>
    public override string GetConditionKind() => this.Kind;
}

/// <summary>One operand of a condition (architecture.md 3.6).</summary>
/// <param name="Kind">The operand kind; <see cref="OperandKind.Empty"/> for a slot placeholder.</param>
/// <param name="Text">The exact source text (the placeholder variable for an empty slot).</param>
/// <param name="Type">The type inferred by the type checker, when known.</param>
/// <param name="ExpectedType">The type the position expects (e.g. the other side of a comparison), when known.</param>
/// <param name="Range">The operand's range.</param>
public sealed record Operand(
    OperandKind Kind,
    string Text,
    string? Type,
    string? ExpectedType,
    Range Range);
