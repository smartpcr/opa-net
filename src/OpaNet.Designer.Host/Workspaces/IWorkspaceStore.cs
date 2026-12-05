// -----------------------------------------------------------------------
// <copyright file="IWorkspaceStore.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Designer;

/// <summary>A designer workspace (architecture.md 4.5 <c>GET /api/v1/workspaces</c>).</summary>
/// <param name="Id">The workspace id, a single path segment.</param>
/// <param name="Name">The display name.</param>
public sealed record WorkspaceInfo(string Id, string Name);

/// <summary>A file in a workspace and its current etag.</summary>
/// <param name="Path">The normalized workspace-relative path, <c>/</c>-separated.</param>
/// <param name="ETag">The strong entity tag, quoted as in the HTTP <c>ETag</c> header.</param>
public sealed record WorkspaceFileInfo(string Path, string ETag);

/// <summary>A workspace file with its content (architecture.md 3.5 <c>WorkspaceFile</c>).</summary>
/// <param name="WorkspaceId">The workspace id.</param>
/// <param name="Path">The normalized workspace-relative path.</param>
/// <param name="Content">The file text.</param>
/// <param name="ETag">The strong entity tag, quoted.</param>
public sealed record WorkspaceFile(string WorkspaceId, string Path, string Content, string ETag);

/// <summary>The outcome of an etag-guarded write or delete.</summary>
public enum WriteOutcome
{
    /// <summary>The file did not exist and was created.</summary>
    Created,

    /// <summary>The file existed and was replaced (or, for a delete, removed).</summary>
    Updated,

    /// <summary>The <c>If-Match</c> precondition did not match the current etag; nothing changed.</summary>
    ETagMismatch,
}

/// <summary>The outcome of <see cref="IWorkspaceStore.WriteAsync"/>.</summary>
/// <param name="Outcome">What happened.</param>
/// <param name="ETag">The new etag; <see langword="null"/> when <paramref name="Outcome"/> is <see cref="WriteOutcome.ETagMismatch"/>.</param>
public readonly record struct WriteResult(WriteOutcome Outcome, string? ETag);

/// <summary>
/// Persists designer workspaces (architecture.md 4.3, tech-spec 7.0.5): <see cref="FileSystemWorkspaceStore"/> for the
/// local tool (D11), <see cref="InMemoryWorkspaceStore"/> for tests. Writes are guarded by optimistic concurrency on
/// strong, content-derived etags.
/// </summary>
/// <remarks>
/// Every method throws <see cref="WorkspacePathException"/> (an <see cref="ArgumentException"/>, mapped to
/// <c>400 opanet_invalid_path</c>) for a workspace id or path that is malformed or escapes the workspace root (C-62).
/// <see cref="WriteAsync"/> and <see cref="DeleteAsync"/> throw <see cref="WorkspacePathConflictException"/> (mapped to
/// <c>409 opanet_path_conflict</c>) when the path is a directory or a parent segment is a file.
/// </remarks>
public interface IWorkspaceStore
{
    /// <summary>Lists the workspaces, ordered by id.</summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The workspaces.</returns>
    Task<IReadOnlyList<WorkspaceInfo>> ListWorkspacesAsync(CancellationToken cancellationToken);

    /// <summary>Lists the files of a workspace, ordered by path; empty when the workspace does not exist.</summary>
    /// <param name="workspaceId">The workspace id.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The files with their etags.</returns>
    Task<IReadOnlyList<WorkspaceFileInfo>> ListFilesAsync(string workspaceId, CancellationToken cancellationToken);

    /// <summary>
    /// Reads, in one pass, every file of a workspace whose path ends with <paramref name="extension"/>
    /// (case-insensitive), ordered by path. Other files are not read.
    /// </summary>
    /// <param name="workspaceId">The workspace id.</param>
    /// <param name="extension">The file extension including the dot, for example <c>.rego</c>.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The files with their content, or <see langword="null"/> when the workspace does not exist.</returns>
    Task<IReadOnlyList<WorkspaceFile>?> ReadFilesAsync(string workspaceId, string extension, CancellationToken cancellationToken);

    /// <summary>Reads a file.</summary>
    /// <param name="workspaceId">The workspace id.</param>
    /// <param name="path">The workspace-relative path.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The file, or <see langword="null"/> when it does not exist.</returns>
    Task<WorkspaceFile?> ReadAsync(string workspaceId, string path, CancellationToken cancellationToken);

    /// <summary>Creates or replaces a file, creating the workspace when needed.</summary>
    /// <param name="workspaceId">The workspace id.</param>
    /// <param name="path">The workspace-relative path.</param>
    /// <param name="content">The new text.</param>
    /// <param name="ifMatch">
    /// The <c>If-Match</c> precondition: <see langword="null"/> writes unconditionally, <c>*</c> requires an existing
    /// file, otherwise one or more comma-separated quoted etags of which one must equal the current etag.
    /// </param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The outcome and the new etag.</returns>
    Task<WriteResult> WriteAsync(string workspaceId, string path, string content, string? ifMatch, CancellationToken cancellationToken);

    /// <summary>Deletes a file.</summary>
    /// <param name="workspaceId">The workspace id.</param>
    /// <param name="path">The workspace-relative path.</param>
    /// <param name="ifMatch">The <c>If-Match</c> precondition, as for <see cref="WriteAsync"/>.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>
    /// <see cref="WriteOutcome.Updated"/> when the file was removed, <see cref="WriteOutcome.ETagMismatch"/> when the
    /// precondition failed, <see langword="null"/> when the file does not exist.
    /// </returns>
    Task<WriteOutcome?> DeleteAsync(string workspaceId, string path, string? ifMatch, CancellationToken cancellationToken);
}
