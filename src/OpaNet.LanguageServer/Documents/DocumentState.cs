// -----------------------------------------------------------------------
// <copyright file="DocumentState.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.LanguageServer.Documents;

using System.Collections.Immutable;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Syntax;

/// <summary>
/// One open document at one version (architecture.md 3.6). Immutable: every edit produces a new state, so analysis
/// can run on a snapshot while newer versions arrive.
/// </summary>
/// <param name="Uri">The document URI; also the module name and <see cref="Location.File"/> of its diagnostics.</param>
/// <param name="Version">The LSP document version.</param>
/// <param name="SourceText">The text.</param>
/// <param name="SyntaxTree">The lossless tree of <paramref name="SourceText"/>.</param>
/// <param name="Module">The lowered module (rules with error nodes dropped), or <see langword="null"/> without a valid package.</param>
/// <param name="SyntaxDiagnostics">Parse and lowering diagnostics, published immediately after each reparse.</param>
public sealed record DocumentState(
    string Uri,
    int Version,
    SourceText SourceText,
    SyntaxTree SyntaxTree,
    Module? Module,
    IReadOnlyList<Diagnostic> SyntaxDiagnostics)
{
    /// <summary>Gets the compile and type diagnostics of the last debounced compile that ran at this version.</summary>
    public IReadOnlyList<Diagnostic> CompileDiagnostics { get; init; } = [];

    /// <summary>Gets the block ids by green node (architecture.md 3.6.2); maintained by the block projector (stage 6.3).</summary>
    public ImmutableDictionary<GreenNode, string> IdMap { get; init; } =
        ImmutableDictionary.Create<GreenNode, string>(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Gets the last error-free rule node per rule key (head name + ordinal, architecture.md 3.6.3); maintained by the
    /// block projector (stage 6.3) and carried across versions unchanged until then.
    /// </summary>
    public ImmutableDictionary<string, SyntaxNode> LastGoodRules { get; init; } =
        ImmutableDictionary.Create<string, SyntaxNode>(StringComparer.Ordinal);

    /// <summary>Parses and lowers <paramref name="text"/> into a fresh state.</summary>
    /// <param name="uri">The document URI.</param>
    /// <param name="version">The document version.</param>
    /// <param name="text">The text.</param>
    /// <param name="options">The parse options (baseline from the workspace).</param>
    /// <returns>The state.</returns>
    public static DocumentState Create(string uri, int version, string text, ParserOptions options) =>
        FromTree(uri, version, Parser.Instance.Parse(SourceText.From(text, uri, version), options));

    /// <summary>Lowers <paramref name="tree"/> into a state.</summary>
    /// <param name="uri">The document URI.</param>
    /// <param name="version">The document version.</param>
    /// <param name="tree">The parsed tree.</param>
    /// <returns>The state.</returns>
    public static DocumentState FromTree(string uri, int version, SyntaxTree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        var (module, diagnostics) = AstLowerer.Lower(tree);
        return new DocumentState(uri, version, tree.Source, tree, module, diagnostics);
    }

    /// <summary>
    /// Applies LSP content changes in order and reparses incrementally (unchanged statements keep their green nodes).
    /// <see cref="IdMap"/> and <see cref="LastGoodRules"/> carry over to the new state.
    /// </summary>
    /// <param name="version">The new version.</param>
    /// <param name="changes">The changes; a change without a range replaces the whole text.</param>
    /// <returns>The new state.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A range lies outside the text it applies to.</exception>
    public DocumentState WithChanges(int version, IEnumerable<Protocol.TextDocumentContentChangeEvent> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var text = this.SourceText;
        foreach (var change in changes)
        {
            if (change.Range is not { } range)
            {
                text = SourceText.From(change.Text ?? string.Empty, this.Uri, version);
                continue;
            }

            var start = text.GetOffset(new LinePosition(range.Start.Line, range.Start.Character));
            var end = text.GetOffset(new LinePosition(range.End.Line, range.End.Character));
            if (end < start)
            {
                throw new ArgumentOutOfRangeException(nameof(changes), $"Range end {range.End} precedes its start {range.Start}.");
            }

            text = text.WithChanges(new TextChange(TextSpan.FromBounds(start, end), change.Text ?? string.Empty));
        }

        var tree = Parser.Instance.Reparse(this.SyntaxTree, text.WithVersion(version));
        return FromTree(this.Uri, version, tree) with { IdMap = this.IdMap, LastGoodRules = this.LastGoodRules };
    }
}
