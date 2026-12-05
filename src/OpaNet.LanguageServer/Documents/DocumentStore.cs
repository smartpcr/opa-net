// -----------------------------------------------------------------------
// <copyright file="DocumentStore.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.LanguageServer.Documents;

using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.Rego.Syntax;

/// <summary>
/// The open documents of one session, by URI (architecture.md 2.7). Thread-safe: notifications update it on the
/// session's serialized queue while debounced compiles read snapshots on the thread pool.
/// </summary>
public sealed class DocumentStore
{
    private readonly object gate = new();
    private readonly Dictionary<string, DocumentState> documents = new(StringComparer.Ordinal);
    private readonly ParserOptions parserOptions;

    /// <summary>Initializes a new instance of the <see cref="DocumentStore"/> class.</summary>
    /// <param name="parserOptions">The parse options of every document (the workspace baseline).</param>
    public DocumentStore(ParserOptions parserOptions)
    {
        this.parserOptions = parserOptions ?? throw new ArgumentNullException(nameof(parserOptions));
    }

    /// <summary>Gets the number of open documents.</summary>
    public int Count
    {
        get
        {
            lock (this.gate)
            {
                return this.documents.Count;
            }
        }
    }

    /// <summary>Handles <c>didOpen</c>: parses the text and stores it, replacing any earlier state of the URI.</summary>
    /// <param name="item">The opened document.</param>
    /// <returns>The new state.</returns>
    public DocumentState Open(TextDocumentItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var state = DocumentState.Create(item.Uri, item.Version, item.Text ?? string.Empty, this.parserOptions);
        lock (this.gate)
        {
            this.documents[item.Uri] = state;
        }

        return state;
    }

    /// <summary>Handles an incremental <c>didChange</c>.</summary>
    /// <param name="document">The document and its new version.</param>
    /// <param name="changes">The changes, applied in order.</param>
    /// <returns>The new state.</returns>
    /// <exception cref="KeyNotFoundException">The document is not open.</exception>
    public DocumentState Change(VersionedTextDocumentIdentifier document, IEnumerable<TextDocumentContentChangeEvent> changes)
    {
        ArgumentNullException.ThrowIfNull(document);
        lock (this.gate)
        {
            var next = this.Get(document.Uri).WithChanges(document.Version, changes);
            this.documents[document.Uri] = next;
            return next;
        }
    }

    /// <summary>Handles <c>didSave</c>: when the client sent text that differs from the current text, adopts it at the same version.</summary>
    /// <param name="uri">The document URI.</param>
    /// <param name="text">The saved text, if the client included it.</param>
    /// <returns>The current state.</returns>
    /// <exception cref="KeyNotFoundException">The document is not open.</exception>
    public DocumentState Save(string uri, string? text)
    {
        lock (this.gate)
        {
            var current = this.Get(uri);
            if (text is null || string.Equals(text, current.SourceText.Text, StringComparison.Ordinal))
            {
                return current;
            }

            var next = current.WithChanges(current.Version, [new TextDocumentContentChangeEvent(null, text)]);
            this.documents[uri] = next;
            return next;
        }
    }

    /// <summary>Handles <c>didClose</c>.</summary>
    /// <param name="uri">The document URI.</param>
    /// <returns>Whether the document was open.</returns>
    public bool Close(string uri)
    {
        lock (this.gate)
        {
            return this.documents.Remove(uri);
        }
    }

    /// <summary>Returns the current state of <paramref name="uri"/>.</summary>
    /// <param name="uri">The document URI.</param>
    /// <param name="state">The state.</param>
    /// <returns>Whether the document is open.</returns>
    public bool TryGet(string uri, out DocumentState state)
    {
        lock (this.gate)
        {
            return this.documents.TryGetValue(uri, out state!);
        }
    }

    /// <summary>Returns the open documents, ordered by URI.</summary>
    /// <returns>A snapshot.</returns>
    public IReadOnlyList<DocumentState> Snapshot()
    {
        lock (this.gate)
        {
            return [.. this.documents.Values.OrderBy(d => d.Uri, StringComparer.Ordinal)];
        }
    }

    /// <summary>
    /// Records compile diagnostics for <paramref name="uri"/> if it is still at <paramref name="version"/>; results of
    /// an older version are dropped.
    /// </summary>
    /// <param name="uri">The document URI.</param>
    /// <param name="version">The version the compile ran on.</param>
    /// <param name="diagnostics">The compile diagnostics.</param>
    /// <returns>The updated state, or <see langword="null"/> when the document closed or moved on.</returns>
    public DocumentState? SetCompileDiagnostics(string uri, int version, IReadOnlyList<Diagnostic> diagnostics)
    {
        lock (this.gate)
        {
            if (!this.documents.TryGetValue(uri, out var current) || current.Version != version)
            {
                return null;
            }

            var next = current with { CompileDiagnostics = diagnostics };
            this.documents[uri] = next;
            return next;
        }
    }

    /// <summary>
    /// Records the ids and last good rules of a projection of <paramref name="projected"/>, so the next projection
    /// keeps ids stable (architecture.md 3.6.2); dropped when the document closed or its text moved on.
    /// </summary>
    /// <param name="projected">The state that was projected.</param>
    /// <param name="projection">The projection.</param>
    /// <returns>Whether the projection was recorded.</returns>
    public bool SetProjection(DocumentState projected, Blocks.BlockProjection projection)
    {
        ArgumentNullException.ThrowIfNull(projected);
        ArgumentNullException.ThrowIfNull(projection);
        lock (this.gate)
        {
            // didSave can replace the text without a version bump, so compare the tree, not the version.
            if (!this.documents.TryGetValue(projected.Uri, out var current) || !ReferenceEquals(current.SyntaxTree, projected.SyntaxTree))
            {
                return false;
            }

            this.documents[projected.Uri] = current with { IdMap = projection.IdMap, LastGoodRules = projection.LastGoodRules };
            return true;
        }
    }

    private DocumentState Get(string uri) =>
        this.documents.TryGetValue(uri, out var state) ? state : throw new KeyNotFoundException($"Document '{uri}' is not open.");
}
