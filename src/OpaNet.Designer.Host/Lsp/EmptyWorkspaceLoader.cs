// -----------------------------------------------------------------------
// <copyright file="EmptyWorkspaceLoader.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Designer.Lsp;

using OpaNet.Rego.LanguageServer.Analysis;

/// <summary>
/// The default <see cref="IWorkspaceLoader"/> until the workspace store is wired in: every workspace is empty, so a
/// session analyses only the documents the designer opens.
/// </summary>
internal sealed class EmptyWorkspaceLoader : IWorkspaceLoader
{
    /// <inheritdoc/>
    public ValueTask<WorkspaceContent> LoadAsync(string? workspaceId, CancellationToken cancellationToken) =>
        ValueTask.FromResult(WorkspaceContent.Empty);
}
