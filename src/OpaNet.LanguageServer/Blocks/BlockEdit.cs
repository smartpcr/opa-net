// -----------------------------------------------------------------------
// <copyright file="BlockEdit.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// rego/applyBlockEdit request and result (architecture.md 3.6, 4.4.2; tech-spec 7.2). The per-op payload schema is
// tech-spec 7.2 and is validated by BlockEditPlanner (stage 6.4); on the wire it is an opaque JSON value here.
namespace OpaNet.Rego.LanguageServer.Blocks;

using System.Text.Json;
using System.Text.Json.Serialization;
using OpaNet.Rego.LanguageServer.Protocol;

/// <summary>The operation of a <see cref="BlockEdit"/> (architecture.md 4.4.2).</summary>
[JsonConverter(typeof(WireEnumConverter<BlockEditOp>))]
public enum BlockEditOp
{
    /// <summary>Insert a new condition into a group.</summary>
    Insert,

    /// <summary>Move a condition to another position or group.</summary>
    Move,

    /// <summary>Delete a condition or rule.</summary>
    Delete,

    /// <summary>Change a group between <c>all</c>, <c>any</c> and <c>none</c>.</summary>
    SetGroupKind,

    /// <summary>Change a comparison operator.</summary>
    SetOperator,

    /// <summary>Replace one operand.</summary>
    SetOperand,

    /// <summary>Insert a new rule.</summary>
    InsertRule,

    /// <summary>Wrap contiguous sibling conditions in a new group.</summary>
    WrapInGroup,
}

/// <summary>Why the planner refused a <see cref="BlockEdit"/> (architecture.md 4.4.2, 3.6.3 rule 3).</summary>
public static class BlockEditRejectionCodes
{
    /// <summary>An iterate or assign block dropped into a non-explicit <c>and</c>/<c>or</c> operand (C-54).</summary>
    public const string ScopeBindingInOperand = "scope_binding_in_operand";

    /// <summary>A referenced id does not exist at the request version.</summary>
    public const string UnknownBlock = "unknown_block";

    /// <summary>A referenced id is inside a <c>code</c> rule or <c>code</c> condition.</summary>
    public const string UnmodelledTarget = "unmodelled_target";

    /// <summary>The addressing or payload does not fit the op.</summary>
    public const string InvalidPayload = "invalid_payload";

    /// <summary>The post-check found a new error node in the edited text (C-53).</summary>
    public const string WouldBreakSyntax = "would_break_syntax";

    /// <summary>A referenced id belongs to a rule in <see cref="ModuleModel.StaleRuleIds"/>.</summary>
    public const string StaleTarget = "stale_target";

    /// <summary>The model's <see cref="ModuleModel.StaleScope"/> is <see cref="StaleScope.Module"/>; every op is rejected.</summary>
    public const string StaleModel = "stale_model";

    /// <summary>Gets every code, in wire order.</summary>
    public static IReadOnlyList<string> All { get; } =
        [ScopeBindingInOperand, UnknownBlock, UnmodelledTarget, InvalidPayload, WouldBreakSyntax, StaleTarget, StaleModel];
}

/// <summary><c>rego/applyBlockEdit</c> parameters (architecture.md 3.6; addressing per op in tech-spec 7.2.1).</summary>
/// <param name="Uri">The document URI.</param>
/// <param name="Version">The document version whose <see cref="ModuleModel"/> the ids come from.</param>
/// <param name="Op">The operation.</param>
/// <param name="Target">The node acted on; absent for <see cref="BlockEditOp.Insert"/> and <see cref="BlockEditOp.InsertRule"/>.</param>
/// <param name="Parent">The receiving group for <see cref="BlockEditOp.Insert"/> and <see cref="BlockEditOp.Move"/>.</param>
/// <param name="Index">The position in the receiving container; append when absent.</param>
/// <param name="Payload">The op-specific payload (tech-spec 7.2).</param>
public sealed record BlockEdit(
    string Uri,
    int Version,
    BlockEditOp Op,
    [property: BlockId] string? Target,
    [property: BlockId] string? Parent,
    int? Index,
    JsonElement Payload);

/// <summary>
/// <c>rego/applyBlockEdit</c> result: <see cref="AppliedBlockEdit"/> or <see cref="RejectedBlockEdit"/>, discriminated
/// by <c>kind</c>. Both carry the document version the planner resolved against.
/// </summary>
/// <param name="Version">The document version the planner resolved against.</param>
[JsonDerivedType(typeof(AppliedBlockEdit))]
[JsonDerivedType(typeof(RejectedBlockEdit))]
public abstract record BlockEditResult([property: JsonPropertyOrder(-1)] int Version);

/// <summary>The edit was planned: apply <paramref name="Edits"/> to the document at <paramref name="Version"/> as one undo stop.</summary>
/// <param name="Version">The document version the edits are valid for.</param>
/// <param name="Edits">The text edits.</param>
public sealed record AppliedBlockEdit(int Version, IReadOnlyList<TextEdit> Edits) : BlockEditResult(Version)
{
    /// <summary>Gets the wire <c>kind</c>.</summary>
    [JsonPropertyOrder(-2)]
    [WireLiteral]
    public string Kind => "applied";
}

/// <summary>The edit was refused; nothing is applied.</summary>
/// <param name="Version">The document version the planner resolved against.</param>
/// <param name="Code">The rejection code (one of <see cref="BlockEditRejectionCodes.All"/>).</param>
/// <param name="Reason">A human-readable reason the canvas shows.</param>
public sealed record RejectedBlockEdit(
    int Version,
    [property: WireLiterals(
        BlockEditRejectionCodes.ScopeBindingInOperand,
        BlockEditRejectionCodes.UnknownBlock,
        BlockEditRejectionCodes.UnmodelledTarget,
        BlockEditRejectionCodes.InvalidPayload,
        BlockEditRejectionCodes.WouldBreakSyntax,
        BlockEditRejectionCodes.StaleTarget,
        BlockEditRejectionCodes.StaleModel)]
    string Code,
    string Reason)
    : BlockEditResult(Version)
{
    /// <summary>Gets the wire <c>kind</c>.</summary>
    [JsonPropertyOrder(-2)]
    [WireLiteral]
    public string Kind => "rejected";
}
