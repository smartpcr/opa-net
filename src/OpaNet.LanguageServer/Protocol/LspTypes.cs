// -----------------------------------------------------------------------
// <copyright file="LspTypes.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// LSP 3.17 wire types used by the session and diagnostics stage. Property names are serialized in camelCase and null
// members are omitted (LspJson.Options).
namespace OpaNet.Rego.LanguageServer.Protocol;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>A zero-based LSP position; <paramref name="Character"/> counts UTF-16 code units.</summary>
/// <param name="Line">The line.</param>
/// <param name="Character">The character offset in the line.</param>
public sealed record Position(int Line, int Character);

/// <summary>An LSP range (end exclusive).</summary>
/// <param name="Start">The start.</param>
/// <param name="End">The end.</param>
public sealed record Range(Position Start, Position End);

/// <summary>Identifies a document.</summary>
/// <param name="Uri">The document URI.</param>
public sealed record TextDocumentIdentifier(string Uri);

/// <summary>Identifies a document at a version.</summary>
/// <param name="Uri">The document URI.</param>
/// <param name="Version">The document version.</param>
public sealed record VersionedTextDocumentIdentifier(string Uri, int Version);

/// <summary>An opened document.</summary>
/// <param name="Uri">The document URI.</param>
/// <param name="LanguageId">The language id, e.g. <c>rego</c>.</param>
/// <param name="Version">The document version.</param>
/// <param name="Text">The full text.</param>
public sealed record TextDocumentItem(string Uri, string? LanguageId, int Version, string Text);

/// <summary>One content change; a <see langword="null"/> <paramref name="Range"/> replaces the whole document.</summary>
/// <param name="Range">The replaced range, or <see langword="null"/> for a full-text change.</param>
/// <param name="Text">The new text.</param>
public sealed record TextDocumentContentChangeEvent(Range? Range, string Text);

/// <summary><c>textDocument/didOpen</c> parameters.</summary>
/// <param name="TextDocument">The opened document.</param>
public sealed record DidOpenTextDocumentParams(TextDocumentItem TextDocument);

/// <summary><c>textDocument/didChange</c> parameters; changes apply in order.</summary>
/// <param name="TextDocument">The document and its new version.</param>
/// <param name="ContentChanges">The changes.</param>
public sealed record DidChangeTextDocumentParams(VersionedTextDocumentIdentifier TextDocument, IReadOnlyList<TextDocumentContentChangeEvent> ContentChanges);

/// <summary><c>textDocument/didClose</c> parameters.</summary>
/// <param name="TextDocument">The closed document.</param>
public sealed record DidCloseTextDocumentParams(TextDocumentIdentifier TextDocument);

/// <summary><c>textDocument/didSave</c> parameters.</summary>
/// <param name="TextDocument">The saved document.</param>
/// <param name="Text">The saved text when the client includes it.</param>
public sealed record DidSaveTextDocumentParams(TextDocumentIdentifier TextDocument, string? Text = null);

/// <summary>The designer's <c>initializationOptions</c> (architecture.md 4.4.1).</summary>
/// <param name="WorkspaceId">The workspace to load.</param>
/// <param name="DefaultRegoVersion">The baseline for modules without <c>import rego.v2</c>: 1 or 2 (default 2, C-2).</param>
public sealed record InitializationOptions(string? WorkspaceId, int? DefaultRegoVersion);

/// <summary><c>initialize</c> parameters (only the members the server reads).</summary>
/// <param name="ProcessId">The client process id.</param>
/// <param name="RootUri">The client's workspace root.</param>
/// <param name="InitializationOptions">The designer options.</param>
public sealed record InitializeParams(int? ProcessId, string? RootUri, InitializationOptions? InitializationOptions);

/// <summary>Text synchronization options.</summary>
/// <param name="OpenClose">Whether open and close notifications are sent.</param>
/// <param name="Change">The sync kind: 2 = incremental.</param>
/// <param name="Save">Save options.</param>
public sealed record TextDocumentSyncOptions(bool OpenClose, int Change, SaveOptions Save);

/// <summary>Save notification options.</summary>
/// <param name="IncludeText">Whether the client sends the text on save.</param>
public sealed record SaveOptions(bool IncludeText);

/// <summary>Completion options.</summary>
/// <param name="TriggerCharacters">Characters that trigger completion.</param>
public sealed record CompletionOptions(IReadOnlyList<string> TriggerCharacters);

/// <summary>Signature help options.</summary>
/// <param name="TriggerCharacters">Characters that trigger signature help.</param>
public sealed record SignatureHelpOptions(IReadOnlyList<string> TriggerCharacters);

/// <summary>
/// The server capabilities: exactly the features committed for this story (architecture.md 7). Definition,
/// references, rename, semantic tokens and code actions are follow-on and are never advertised.
/// </summary>
/// <param name="TextDocumentSync">Text synchronization.</param>
/// <param name="CompletionProvider">Completion.</param>
/// <param name="HoverProvider">Hover.</param>
/// <param name="SignatureHelpProvider">Signature help.</param>
/// <param name="DocumentFormattingProvider">Formatting.</param>
/// <param name="DocumentRangeFormattingProvider">Range formatting.</param>
/// <param name="DocumentSymbolProvider">Document symbols.</param>
/// <param name="Experimental">The server's non-standard capabilities (LSP <c>experimental</c>).</param>
public sealed record ServerCapabilities(
    TextDocumentSyncOptions TextDocumentSync,
    CompletionOptions CompletionProvider,
    bool HoverProvider,
    SignatureHelpOptions SignatureHelpProvider,
    bool DocumentFormattingProvider,
    bool DocumentRangeFormattingProvider,
    bool DocumentSymbolProvider,
    ExperimentalCapabilities? Experimental = null);

/// <summary>The designer-specific capabilities advertised under <c>experimental</c>.</summary>
/// <param name="CanvasEnabled">Whether the block canvas methods are served; when <see langword="false"/> the designer is text-only.</param>
public sealed record ExperimentalCapabilities(bool CanvasEnabled);

/// <summary>Server name and version.</summary>
/// <param name="Name">The server name.</param>
/// <param name="Version">The server version.</param>
public sealed record ServerInfo(string Name, string? Version);

/// <summary><c>initialize</c> result.</summary>
/// <param name="Capabilities">The server capabilities.</param>
/// <param name="ServerInfo">The server identity.</param>
public sealed record InitializeResult(ServerCapabilities Capabilities, ServerInfo ServerInfo);

/// <summary>An LSP diagnostic; <paramref name="Code"/> is the OPA error code (architecture.md 4.4.1).</summary>
/// <param name="Range">The range.</param>
/// <param name="Severity">1 = error, 2 = warning, 3 = information.</param>
/// <param name="Code">The OPA error code, e.g. <c>rego_parse_error</c>.</param>
/// <param name="Source">Always <c>opanet</c>.</param>
/// <param name="Message">The message.</param>
public sealed record LspDiagnostic(Range Range, int Severity, string Code, string Source, string Message);

/// <summary><c>textDocument/publishDiagnostics</c> parameters.</summary>
/// <param name="Uri">The document URI.</param>
/// <param name="Version">The document version the diagnostics were computed from.</param>
/// <param name="Diagnostics">Every diagnostic of the document (replaces earlier ones).</param>
public sealed record PublishDiagnosticsParams(string Uri, int? Version, IReadOnlyList<LspDiagnostic> Diagnostics);

/// <summary><c>window/logMessage</c> parameters.</summary>
/// <param name="Type">1 = error, 2 = warning, 3 = info, 4 = log.</param>
/// <param name="Message">The message.</param>
public sealed record LogMessageParams(int Type, string Message);

/// <summary><c>rego/blockModel</c> parameters (architecture.md 4.4.2).</summary>
/// <param name="TextDocument">The document to project.</param>
public sealed record BlockModelParams(TextDocumentIdentifier TextDocument);

/// <summary>JSON-RPC and LSP error codes the server returns.</summary>
public static class LspErrorCodes
{
    /// <summary>Invalid method parameters.</summary>
    public const int InvalidParams = -32602;

    /// <summary>A request arrived before <c>initialize</c>.</summary>
    public const int ServerNotInitialized = -32002;

    /// <summary>The request names a document version that is no longer current (LSP <c>ContentModified</c>).</summary>
    public const int ContentModified = -32801;

    /// <summary>A syntactically valid request the server refuses to serve (LSP <c>RequestFailed</c>).</summary>
    public const int RequestFailed = -32803;
}

/// <summary>The serializer options of the LSP wire format.</summary>
public static class LspJson
{
    /// <summary>Gets options with camelCase names and null members omitted.</summary>
    public static JsonSerializerOptions Options { get; } = Create(writeIndented: false);

    /// <summary>Creates wire options.</summary>
    /// <param name="writeIndented">Whether to indent (used for snapshots).</param>
    /// <returns>New options.</returns>
    public static JsonSerializerOptions Create(bool writeIndented) => new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = writeIndented,
    };
}
