// -----------------------------------------------------------------------
// <copyright file="WireAttributes.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Metadata the protocol generator (tools/ProtocolGen) reads to emit web/designer/src/lsp/protocol.ts from the C# wire
// records (C-55). Wire names and ignore conditions come from the System.Text.Json contract itself; these attributes
// only carry what that contract cannot express as TypeScript.
namespace OpaNet.Rego.LanguageServer.Blocks;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Marks a <see cref="string"/> property (or list of strings) whose values are block ids: emitted as <c>BlockId</c>.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class BlockIdAttribute : Attribute
{
}

/// <summary>
/// Marks a computed, constant <see cref="string"/> property (a union discriminator such as <c>kind</c>): emitted as the
/// string literal type of its value.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class WireLiteralAttribute : Attribute
{
}

/// <summary>Restricts a <see cref="string"/> property to a closed set of values: emitted as a string literal union.</summary>
/// <param name="values">The allowed values.</param>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class WireLiteralsAttribute(params string[] values) : Attribute
{
    /// <summary>Gets the allowed values.</summary>
    public IReadOnlyList<string> Values { get; } = values;
}

/// <summary>Serializes an enum as its camelCase member name (e.g. <c>SetGroupKind</c> -> <c>"setGroupKind"</c>).</summary>
/// <typeparam name="TEnum">The enum.</typeparam>
public sealed class WireEnumConverter<TEnum>() : JsonStringEnumConverter<TEnum>(JsonNamingPolicy.CamelCase, allowIntegerValues: false)
    where TEnum : struct, Enum;
