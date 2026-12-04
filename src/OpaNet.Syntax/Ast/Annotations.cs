// -----------------------------------------------------------------------
// <copyright file="Annotations.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Ast;

using System.Text.Json.Nodes;

/// <summary>A parsed <c># METADATA</c> block (<c>ast.Annotations</c>).</summary>
public sealed class Annotations : AstNode
{
    /// <summary>Gets the scope: <c>rule</c>, <c>document</c>, <c>package</c> or <c>subpackages</c>.</summary>
    public required string Scope { get; init; }

    /// <summary>Gets the title, or <see langword="null"/>.</summary>
    public string? Title { get; init; }

    /// <summary>Gets a value indicating whether the annotated rule or package is an entrypoint.</summary>
    public bool Entrypoint { get; init; }

    /// <summary>Gets the description, or <see langword="null"/>.</summary>
    public string? Description { get; init; }

    /// <summary>Gets the organizations.</summary>
    public IReadOnlyList<string> Organizations { get; init; } = [];

    /// <summary>Gets the related resources.</summary>
    public IReadOnlyList<RelatedResourceAnnotation> RelatedResources { get; init; } = [];

    /// <summary>Gets the authors.</summary>
    public IReadOnlyList<AuthorAnnotation> Authors { get; init; } = [];

    /// <summary>Gets the schema bindings, e.g. <c>input</c> to <c>schema.user</c>.</summary>
    public IReadOnlyList<SchemaAnnotation> Schemas { get; init; } = [];

    /// <summary>Gets the <c>custom</c> map (JSON-compatible YAML values), or <see langword="null"/>.</summary>
    public JsonObject? Custom { get; init; }
}

/// <summary>One <c>schemas</c> entry: a path bound to a schema reference or an inline definition.</summary>
public sealed class SchemaAnnotation
{
    /// <summary>Gets the annotated path, e.g. <c>input</c> or <c>data.x</c>.</summary>
    public required Ref Path { get; init; }

    /// <summary>Gets the schema reference, e.g. <c>schema.user</c>, or <see langword="null"/> for an inline definition.</summary>
    public Ref? Schema { get; init; }

    /// <summary>Gets the inline schema definition, or <see langword="null"/>.</summary>
    public JsonNode? Definition { get; init; }
}

/// <summary>One <c>authors</c> entry.</summary>
/// <param name="Name">The author name.</param>
/// <param name="Email">The email address, or <see langword="null"/>.</param>
public sealed record AuthorAnnotation(string Name, string? Email);

/// <summary>One <c>related_resources</c> entry.</summary>
/// <param name="Ref">The resource URL.</param>
/// <param name="Description">The description, or <see langword="null"/>.</param>
public sealed record RelatedResourceAnnotation(string Ref, string? Description);
