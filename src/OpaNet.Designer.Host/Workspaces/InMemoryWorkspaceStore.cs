// -----------------------------------------------------------------------
// <copyright file="InMemoryWorkspaceStore.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Designer;

/// <summary>
/// An <see cref="IWorkspaceStore"/> held in memory (architecture.md 4.3): the default when <c>Workspace:Root</c> is not
/// configured, and the store host tests use. Thread-safe; applies the same path rules and etags as
/// <see cref="FileSystemWorkspaceStore"/>.
/// </summary>
public sealed class InMemoryWorkspaceStore : IWorkspaceStore
{
    private readonly object gate = new();
    private readonly SortedDictionary<string, SortedDictionary<string, string>> workspaces = new(StringComparer.Ordinal);

    /// <summary>Creates an empty workspace if it does not exist yet.</summary>
    /// <param name="workspaceId">The workspace id.</param>
    /// <exception cref="WorkspacePathException">The id is invalid.</exception>
    public void AddWorkspace(string workspaceId)
    {
        var id = WorkspacePaths.NormalizeWorkspaceId(workspaceId);
        lock (this.gate)
        {
            this.GetOrAdd(id);
        }
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<WorkspaceInfo>> ListWorkspacesAsync(CancellationToken cancellationToken)
    {
        lock (this.gate)
        {
            return Task.FromResult<IReadOnlyList<WorkspaceInfo>>([.. this.workspaces.Keys.Select(id => new WorkspaceInfo(id, id))]);
        }
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<WorkspaceFileInfo>> ListFilesAsync(string workspaceId, CancellationToken cancellationToken)
    {
        var id = WorkspacePaths.NormalizeWorkspaceId(workspaceId);
        lock (this.gate)
        {
            IReadOnlyList<WorkspaceFileInfo> files = this.workspaces.TryGetValue(id, out var ws)
                ? [.. ws.Select(f => new WorkspaceFileInfo(f.Key, WorkspaceETags.Compute(f.Value)))]
                : [];
            return Task.FromResult(files);
        }
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<WorkspaceFile>?> ReadFilesAsync(string workspaceId, string extension, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(extension);
        var id = WorkspacePaths.NormalizeWorkspaceId(workspaceId);
        lock (this.gate)
        {
            IReadOnlyList<WorkspaceFile>? files = this.workspaces.TryGetValue(id, out var ws)
                ? [.. ws.Where(f => f.Key.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                    .Select(f => new WorkspaceFile(id, f.Key, f.Value, WorkspaceETags.Compute(f.Value)))]
                : null;
            return Task.FromResult(files);
        }
    }

    /// <inheritdoc/>
    public Task<WorkspaceFile?> ReadAsync(string workspaceId, string path, CancellationToken cancellationToken)
    {
        var (id, normalized) = Normalize(workspaceId, path);
        lock (this.gate)
        {
            var file = this.workspaces.TryGetValue(id, out var ws) && ws.TryGetValue(normalized, out var content)
                ? new WorkspaceFile(id, normalized, content, WorkspaceETags.Compute(content))
                : null;
            return Task.FromResult(file);
        }
    }

    /// <inheritdoc/>
    public Task<WriteResult> WriteAsync(string workspaceId, string path, string content, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        var (id, normalized) = Normalize(workspaceId, path);
        lock (this.gate)
        {
            string? current = null;
            var exists = this.workspaces.TryGetValue(id, out var ws) && ws.TryGetValue(normalized, out current);
            if (!WorkspaceETags.Satisfies(ifMatch, exists ? WorkspaceETags.Compute(current!) : null))
            {
                return Task.FromResult(new WriteResult(WriteOutcome.ETagMismatch, null));
            }

            this.GetOrAdd(id)[normalized] = content;
            return Task.FromResult(new WriteResult(exists ? WriteOutcome.Updated : WriteOutcome.Created, WorkspaceETags.Compute(content)));
        }
    }

    /// <inheritdoc/>
    public Task<WriteOutcome?> DeleteAsync(string workspaceId, string path, string? ifMatch, CancellationToken cancellationToken)
    {
        var (id, normalized) = Normalize(workspaceId, path);
        lock (this.gate)
        {
            if (!this.workspaces.TryGetValue(id, out var ws) || !ws.TryGetValue(normalized, out var current))
            {
                return Task.FromResult<WriteOutcome?>(null);
            }

            if (!WorkspaceETags.Satisfies(ifMatch, WorkspaceETags.Compute(current)))
            {
                return Task.FromResult<WriteOutcome?>(WriteOutcome.ETagMismatch);
            }

            ws.Remove(normalized);
            return Task.FromResult<WriteOutcome?>(WriteOutcome.Updated);
        }
    }

    private static (string Id, string Path) Normalize(string workspaceId, string path) =>
        (WorkspacePaths.NormalizeWorkspaceId(workspaceId), WorkspacePaths.NormalizeFilePath(path));

    private SortedDictionary<string, string> GetOrAdd(string id)
    {
        if (!this.workspaces.TryGetValue(id, out var ws))
        {
            ws = new SortedDictionary<string, string>(StringComparer.Ordinal);
            this.workspaces[id] = ws;
        }

        return ws;
    }
}
