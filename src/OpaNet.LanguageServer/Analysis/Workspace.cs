// -----------------------------------------------------------------------
// <copyright file="Workspace.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.LanguageServer.Analysis;

using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Types;

/// <summary>A file of a workspace: a <c>.rego</c> module or a JSON data document.</summary>
/// <param name="Uri">The file URI, matching the URI clients open it under.</param>
/// <param name="Text">The file text.</param>
public sealed record WorkspaceFile(string Uri, string Text);

/// <summary>What an <see cref="IWorkspaceLoader"/> returns for a workspace id.</summary>
/// <param name="Modules">The <c>.rego</c> modules.</param>
/// <param name="DataFiles">The JSON data files (kept for later stages; not compiled).</param>
/// <param name="Schemas">The input/data schemas used by type checking, or <see langword="null"/> for none.</param>
public sealed record WorkspaceContent(
    IReadOnlyList<WorkspaceFile> Modules,
    IReadOnlyList<WorkspaceFile> DataFiles,
    SchemaSet? Schemas)
{
    /// <summary>Gets an empty workspace.</summary>
    public static WorkspaceContent Empty { get; } = new([], [], null);
}

/// <summary>Resolves the <c>initializationOptions.workspaceId</c> of <c>initialize</c> to workspace content.</summary>
public interface IWorkspaceLoader
{
    /// <summary>Loads the workspace.</summary>
    /// <param name="workspaceId">The id from <c>initializationOptions</c>; <see langword="null"/> when the client sent none.</param>
    /// <param name="cancellationToken">Cancels the load.</param>
    /// <returns>The content.</returns>
    ValueTask<WorkspaceContent> LoadAsync(string? workspaceId, CancellationToken cancellationToken);
}

/// <summary>
/// The analysis context of one session (architecture.md 2.7): every module and data file of the workspace, its
/// schemas, the capabilities compilations target and the Rego version documents parse as.
/// </summary>
public sealed class Workspace
{
    /// <summary>Initializes a new instance of the <see cref="Workspace"/> class.</summary>
    /// <param name="workspaceId">The workspace id.</param>
    /// <param name="content">The loaded content.</param>
    /// <param name="capabilities">The capabilities profile.</param>
    /// <param name="defaultRegoVersion">The Rego version documents parse as.</param>
    public Workspace(string? workspaceId, WorkspaceContent content, Capabilities capabilities, RegoVersion defaultRegoVersion = RegoVersion.V2)
    {
        ArgumentNullException.ThrowIfNull(content);
        this.WorkspaceId = workspaceId;
        this.Modules = content.Modules;
        this.DataFiles = content.DataFiles;
        this.Schemas = content.Schemas;
        this.Capabilities = capabilities ?? throw new ArgumentNullException(nameof(capabilities));
        this.DefaultRegoVersion = defaultRegoVersion;
    }

    /// <summary>Gets the workspace id.</summary>
    public string? WorkspaceId { get; }

    /// <summary>Gets the modules as loaded; open documents override them by URI.</summary>
    public IReadOnlyList<WorkspaceFile> Modules { get; }

    /// <summary>Gets the data files.</summary>
    public IReadOnlyList<WorkspaceFile> DataFiles { get; }

    /// <summary>Gets the schemas, or <see langword="null"/> for none.</summary>
    public SchemaSet? Schemas { get; }

    /// <summary>Gets the capabilities profile.</summary>
    public Capabilities Capabilities { get; }

    /// <summary>Gets the Rego version documents parse as (V2 unless the client asked for V1).</summary>
    public RegoVersion DefaultRegoVersion { get; }
}
