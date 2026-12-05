// -----------------------------------------------------------------------
// <copyright file="LspFeatureTypes.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// LSP 3.17 wire types of the IntelliSense stage (architecture.md 4.4.1): completion, formatting and document symbols.
// Members the server does not read (work-done tokens, client contexts) are omitted; System.Text.Json ignores them.
namespace OpaNet.Rego.LanguageServer.Protocol;

/// <summary>A document and a position in it (<c>completion</c>, <c>hover</c>, <c>signatureHelp</c> parameters).</summary>
/// <param name="TextDocument">The document.</param>
/// <param name="Position">The position.</param>
public sealed record TextDocumentPositionParams(TextDocumentIdentifier TextDocument, Position Position);

/// <summary>A text edit; <paramref name="Range"/> refers to the document as the request saw it.</summary>
/// <param name="Range">The replaced range.</param>
/// <param name="NewText">The replacement.</param>
public sealed record TextEdit(Range Range, string NewText);

/// <summary>Formatted documentation.</summary>
/// <param name="Kind"><c>markdown</c> or <c>plaintext</c>.</param>
/// <param name="Value">The text.</param>
public sealed record MarkupContent(string Kind, string Value)
{
    /// <summary>Creates markdown content.</summary>
    /// <param name="value">The markdown.</param>
    /// <returns>The content.</returns>
    public static MarkupContent Markdown(string value) => new("markdown", value);
}

/// <summary>One completion proposal.</summary>
/// <param name="Label">The label, also the inserted text.</param>
/// <param name="Kind">A <see cref="CompletionItemKind"/>.</param>
/// <param name="Detail">A one-line detail: a type or a builtin signature.</param>
/// <param name="Documentation">Longer documentation, when known.</param>
/// <param name="TextEdit">The edit replacing the word being completed with <paramref name="Label"/>.</param>
public sealed record CompletionItem(string Label, int Kind, string? Detail, MarkupContent? Documentation, TextEdit TextEdit);

/// <summary>A <c>textDocument/completion</c> result.</summary>
/// <param name="IsIncomplete">Whether typing more should re-request (never: items are already filtered by prefix).</param>
/// <param name="Items">The items, ordered by label.</param>
public sealed record CompletionList(bool IsIncomplete, IReadOnlyList<CompletionItem> Items);

/// <summary>Formatting options; the Rego formatter ignores them (<c>opa fmt</c> output is fixed).</summary>
/// <param name="TabSize">The tab size.</param>
/// <param name="InsertSpaces">Whether spaces are preferred.</param>
public sealed record FormattingOptions(int TabSize, bool InsertSpaces);

/// <summary><c>textDocument/formatting</c> parameters.</summary>
/// <param name="TextDocument">The document.</param>
/// <param name="Options">The client options (ignored).</param>
public sealed record DocumentFormattingParams(TextDocumentIdentifier TextDocument, FormattingOptions? Options = null);

/// <summary><c>textDocument/rangeFormatting</c> parameters.</summary>
/// <param name="TextDocument">The document.</param>
/// <param name="Range">The range to format.</param>
/// <param name="Options">The client options (ignored).</param>
public sealed record DocumentRangeFormattingParams(TextDocumentIdentifier TextDocument, Range Range, FormattingOptions? Options = null);

/// <summary><c>textDocument/documentSymbol</c> parameters.</summary>
/// <param name="TextDocument">The document.</param>
public sealed record DocumentSymbolParams(TextDocumentIdentifier TextDocument);

/// <summary>A hierarchical document symbol.</summary>
/// <param name="Name">The name: the package path or the rule head reference.</param>
/// <param name="Detail">The rule head text, or <see langword="null"/>.</param>
/// <param name="Kind">A <see cref="SymbolKind"/>.</param>
/// <param name="Range">The whole declaration.</param>
/// <param name="SelectionRange">The name within <paramref name="Range"/>.</param>
/// <param name="Children">The rules of a package, or <see langword="null"/>.</param>
public sealed record DocumentSymbol(string Name, string? Detail, int Kind, Range Range, Range SelectionRange, IReadOnlyList<DocumentSymbol>? Children = null);

/// <summary>A <c>textDocument/hover</c> result.</summary>
/// <param name="Contents">Markdown: the code line (type or signature), then annotation or builtin documentation.</param>
/// <param name="Range">The hovered reference.</param>
public sealed record Hover(MarkupContent Contents, Range Range);

/// <summary>A <c>textDocument/signatureHelp</c> result.</summary>
/// <param name="Signatures">The signatures of the called function (one: Rego has no overloads).</param>
/// <param name="ActiveSignature">The index of the active signature.</param>
/// <param name="ActiveParameter">The index of the argument the cursor is in.</param>
public sealed record SignatureHelp(IReadOnlyList<SignatureInformation> Signatures, int ActiveSignature, int ActiveParameter);

/// <summary>One function signature.</summary>
/// <param name="Label">E.g. <c>sprintf(format: string, values: any[]) =&gt; string</c>.</param>
/// <param name="Documentation">The builtin description or rule annotation, or <see langword="null"/>.</param>
/// <param name="Parameters">The parameters; each label is a substring of <paramref name="Label"/>.</param>
public sealed record SignatureInformation(string Label, MarkupContent? Documentation, IReadOnlyList<ParameterInformation> Parameters);

/// <summary>One parameter of a <see cref="SignatureInformation"/>.</summary>
/// <param name="Label">E.g. <c>format: string</c>.</param>
/// <param name="Documentation">The parameter description, or <see langword="null"/>.</param>
public sealed record ParameterInformation(string Label, MarkupContent? Documentation);

/// <summary><c>rego/schemaTree</c> parameters.</summary>
/// <param name="WorkspaceId">The workspace id given at <c>initialize</c>; another id is <c>-32602</c>.</param>
public sealed record SchemaTreeParams(string? WorkspaceId);

/// <summary>A node of the <c>rego/schemaTree</c> result (architecture.md 4.4).</summary>
/// <param name="Path">The full path, e.g. <c>input.user.role</c>.</param>
/// <param name="Type">The type kind: <c>object</c>, <c>array</c>, <c>set</c>, <c>string</c>, <c>number</c>, <c>boolean</c>, <c>null</c>, <c>any</c>, <c>package</c> or <c>function</c>.</param>
/// <param name="Children">The child nodes, ordered by key.</param>
public sealed record SchemaTreeNode(string Path, string Type, IReadOnlyList<SchemaTreeNode> Children);

/// <summary>The LSP <c>CompletionItemKind</c> values the server uses.</summary>
public static class CompletionItemKind
{
    /// <summary>A builtin or a user function.</summary>
    public const int Function = 3;

    /// <summary>A schema property.</summary>
    public const int Field = 5;

    /// <summary>A rule, <c>input</c> or <c>data</c>.</summary>
    public const int Variable = 6;

    /// <summary>A package.</summary>
    public const int Module = 9;

    /// <summary>A keyword.</summary>
    public const int Keyword = 14;
}

/// <summary>The LSP <c>SymbolKind</c> values the server uses.</summary>
public static class SymbolKind
{
    /// <summary>A package.</summary>
    public const int Package = 4;

    /// <summary>A function rule.</summary>
    public const int Function = 12;

    /// <summary>Any other rule.</summary>
    public const int Variable = 13;
}
