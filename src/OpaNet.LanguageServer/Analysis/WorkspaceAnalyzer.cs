// -----------------------------------------------------------------------
// <copyright file="WorkspaceAnalyzer.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.LanguageServer.Analysis;

using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Pipeline;
using OpaNet.Rego.Compiler.Types;
using OpaNet.Rego.LanguageServer.Documents;
using OpaNet.Rego.Syntax;

/// <summary>
/// Compiles a workspace through <c>CheckTypes</c> (architecture.md 2.7): every loaded module, with open documents
/// overriding loaded files of the same URI, against the workspace schemas and capabilities.
/// </summary>
public sealed class WorkspaceAnalyzer
{
    /// <summary>The last compiler stage the language server runs.</summary>
    public const string StopAfterStage = "CheckTypes";

    private readonly Workspace workspace;
    private readonly CompilerPipeline pipeline;
    private readonly object gate = new();

    // The saved workspace baseline: loaded at initialize, then replaced by each didSave. Open documents overlay it.
    private readonly Dictionary<string, Module> savedModules;

    // The type environment of the last compile (normally the debounced Analyze) and the modules it compiled.
    // Feature requests read it even when it is one debounce behind the open documents.
    private (IReadOnlyList<Module> Modules, TypeEnv? Types)? lastTypes;

    /// <summary>Initializes a new instance of the <see cref="WorkspaceAnalyzer"/> class.</summary>
    /// <param name="workspace">The workspace.</param>
    public WorkspaceAnalyzer(Workspace workspace)
    {
        this.workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        this.pipeline = CompilerPipeline.CreateDefault(workspace.Capabilities)
            .StopAfter(StopAfterStage)
            .WithSchemas(workspace.Schemas)
            .WithTypeCheckAnnotations(true);
        this.ParserOptions = new ParserOptions(workspace.DefaultRegoVersion);

        var loaded = new Dictionary<string, Module>(StringComparer.Ordinal);
        foreach (var file in workspace.Modules)
        {
            if (DocumentState.Create(file.Uri, 0, file.Text, this.ParserOptions).Module is { } module)
            {
                loaded[file.Uri] = module;
            }
        }

        this.savedModules = loaded;
    }

    /// <summary>Gets the options every document of the workspace parses with.</summary>
    public ParserOptions ParserOptions { get; }

    /// <summary>Gets the workspace.</summary>
    public Workspace Workspace => this.workspace;

    /// <summary>Gets the number of compilations run (diagnostics for tests).</summary>
    public int CompileCount { get; private set; }

    /// <summary>
    /// Gets the number of on-demand compilations <see cref="CurrentTypes"/> ran because no compile result existed
    /// yet (diagnostics for tests).
    /// </summary>
    public int TypesCompileCount { get; private set; }

    /// <summary>Gets the versions of the open documents at the last compile, by URI (diagnostics for tests).</summary>
    public IReadOnlyDictionary<string, int> LastCompiledVersions { get; private set; } = new Dictionary<string, int>();

    /// <summary>
    /// Records <paramref name="document"/> as the saved content of its URI, so it stays in the workspace after the
    /// document closes. A saved document without a valid package removes the URI from the baseline.
    /// </summary>
    /// <param name="document">The saved document state.</param>
    public void Save(DocumentState document)
    {
        ArgumentNullException.ThrowIfNull(document);
        lock (this.gate)
        {
            if (document.Module is { } module)
            {
                this.savedModules[document.Uri] = module;
            }
            else
            {
                this.savedModules.Remove(document.Uri);
            }
        }
    }

    /// <summary>
    /// Returns the modules of the workspace as the editor sees them: the saved baseline with each open document's
    /// module in place of its URI (an open document without a valid package hides its saved module). Ordered by URI.
    /// </summary>
    /// <param name="openDocuments">A snapshot of the open documents.</param>
    /// <returns>The modules.</returns>
    public IReadOnlyList<Module> CurrentModules(IReadOnlyList<DocumentState> openDocuments) => [.. this.CurrentModuleMap(openDocuments).Values];

    /// <summary>
    /// Returns the type environment <c>CheckTypes</c> built in the last compile (rule types under <c>data</c>), or
    /// <see langword="null"/> when that compile stopped before type checking. The result comes from the debounced
    /// diagnostics compile (<see cref="Analyze"/>) and may be one debounce behind the open documents; only when no
    /// compile has run yet does this compile on demand (<see cref="TypesCompileCount"/>), so a feature request never
    /// repeats the workspace compile after each keystroke.
    /// </summary>
    /// <param name="openDocuments">A snapshot of the open documents.</param>
    /// <returns>The type environment.</returns>
    public TypeEnv? CurrentTypes(IReadOnlyList<DocumentState> openDocuments)
    {
        ArgumentNullException.ThrowIfNull(openDocuments);
        lock (this.gate)
        {
            if (this.lastTypes is { } last)
            {
                return last.Types;
            }
        }

        var modules = this.CurrentModuleMap(openDocuments);
        TypeEnv? types = null;
        if (modules.Count > 0)
        {
            this.TypesCompileCount++;
            types = this.pipeline.Compile(modules).Context.TypeEnv;
        }

        lock (this.gate)
        {
            // A diagnostics compile that finished meanwhile is at least as recent; keep it.
            this.lastTypes ??= ([.. modules.Values], types);
            return this.lastTypes.Value.Types;
        }
    }

    private SortedDictionary<string, Module> CurrentModuleMap(IReadOnlyList<DocumentState> openDocuments)
    {
        ArgumentNullException.ThrowIfNull(openDocuments);
        SortedDictionary<string, Module> modules;
        lock (this.gate)
        {
            modules = new SortedDictionary<string, Module>(this.savedModules, StringComparer.Ordinal);
        }

        foreach (var document in openDocuments)
        {
            if (document.Module is { } module)
            {
                modules[document.Uri] = module;
            }
            else
            {
                modules.Remove(document.Uri);
            }
        }

        return modules;
    }

    /// <summary>
    /// Compiles the workspace with <paramref name="openDocuments"/> and returns the compile diagnostics of each open
    /// document. Errors without a file go to <paramref name="fallbackUri"/> (the last edited document).
    /// </summary>
    /// <param name="openDocuments">A snapshot of the open documents.</param>
    /// <param name="fallbackUri">Where file-less errors go, or <see langword="null"/> for the first open document.</param>
    /// <returns>The diagnostics by open-document URI; every open document has an entry.</returns>
    public IReadOnlyDictionary<string, IReadOnlyList<Diagnostic>> Analyze(IReadOnlyList<DocumentState> openDocuments, string? fallbackUri = null)
    {
        ArgumentNullException.ThrowIfNull(openDocuments);
        Dictionary<string, Module> modules;
        lock (this.gate)
        {
            modules = new Dictionary<string, Module>(this.savedModules, StringComparer.Ordinal);
        }

        var byUri = new Dictionary<string, List<Diagnostic>>(StringComparer.Ordinal);
        foreach (var document in openDocuments)
        {
            byUri[document.Uri] = [];
            if (document.Module is { } module)
            {
                modules[document.Uri] = module;
            }
            else
            {
                modules.Remove(document.Uri);
            }
        }

        this.CompileCount++;
        this.LastCompiledVersions = openDocuments.ToDictionary(d => d.Uri, d => d.Version, StringComparer.Ordinal);
        if (modules.Count == 0)
        {
            lock (this.gate)
            {
                this.lastTypes = ([], null);
            }

            return byUri.ToDictionary(p => p.Key, p => (IReadOnlyList<Diagnostic>)p.Value, StringComparer.Ordinal);
        }

        var fallback = fallbackUri is not null && byUri.ContainsKey(fallbackUri) ? fallbackUri : openDocuments.FirstOrDefault()?.Uri;
        var result = this.pipeline.Compile(modules);
        lock (this.gate)
        {
            this.lastTypes = ([.. modules.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Value)], result.Context.TypeEnv);
        }

        foreach (var error in result.Errors)
        {
            var file = error.Location?.File;
            if (file is not null && byUri.TryGetValue(file, out var list))
            {
                list.Add(error);
            }
            else if (string.IsNullOrEmpty(file) && fallback is not null)
            {
                // Without a file the location means nothing in the fallback document; report at its start.
                byUri[fallback].Add(error with { Location = null, Span = null });
            }
        }

        return byUri.ToDictionary(p => p.Key, p => (IReadOnlyList<Diagnostic>)p.Value, StringComparer.Ordinal);
    }
}
