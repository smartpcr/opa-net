// -----------------------------------------------------------------------
// <copyright file="FileSystemWorkspaceStore.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Designer;

using System.Text;

/// <summary>
/// The default <see cref="IWorkspaceStore"/> of the local designer (D11): every directory directly under the root
/// (<c>Workspace:Root</c>) is a workspace, and its files, recursively, are the workspace files.
/// </summary>
/// <remarks>
/// Paths are normalized by <see cref="WorkspacePaths"/> and then confined to the root (C-62, architecture.md 6.3): the
/// full path must stay under the root, and every existing component that is a symbolic link or junction must resolve
/// to a target under the root. Writes go to a temporary file in the target directory and are moved into place, so a
/// reader never sees a torn file. Writes and deletes are serialized in-process so the etag check and the change are
/// atomic for this host.
/// </remarks>
public sealed class FileSystemWorkspaceStore : IWorkspaceStore
{
    /// <summary>The configuration key naming the workspace root directory.</summary>
    public const string RootConfigurationKey = "Workspace:Root";

    private const string TempFilePrefix = ".opanet-";
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private readonly SemaphoreSlim writeGate = new(1, 1);
    private readonly string root;
    private readonly string resolvedRoot;

    /// <summary>Initializes a new instance of the <see cref="FileSystemWorkspaceStore"/> class.</summary>
    /// <param name="root">The workspace root directory; created when missing.</param>
    public FileSystemWorkspaceStore(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        this.root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var info = Directory.CreateDirectory(this.root);
        this.resolvedRoot = info.LinkTarget is null
            ? this.root
            : Path.TrimEndingDirectorySeparator(Path.GetFullPath(info.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? this.root));
    }

    /// <summary>Gets the absolute root directory.</summary>
    public string Root => this.root;

    /// <inheritdoc/>
    public Task<IReadOnlyList<WorkspaceInfo>> ListWorkspacesAsync(CancellationToken cancellationToken)
    {
        var workspaces = new List<WorkspaceInfo>();
        foreach (var directory in new DirectoryInfo(this.root).EnumerateDirectories("*", new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true }))
        {
            if (IsValidId(directory.Name))
            {
                workspaces.Add(new WorkspaceInfo(directory.Name, directory.Name));
            }
        }

        workspaces.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        return Task.FromResult<IReadOnlyList<WorkspaceInfo>>(workspaces);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<WorkspaceFileInfo>> ListFilesAsync(string workspaceId, CancellationToken cancellationToken)
    {
        var files = await this.ReadWorkspaceAsync(workspaceId, extension: null, cancellationToken).ConfigureAwait(false);
        return files is null ? [] : [.. files.Select(f => new WorkspaceFileInfo(f.Path, f.ETag))];
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<WorkspaceFile>?> ReadFilesAsync(string workspaceId, string extension, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(extension);
        return this.ReadWorkspaceAsync(workspaceId, extension, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<WorkspaceFile?> ReadAsync(string workspaceId, string path, CancellationToken cancellationToken)
    {
        var (id, normalized, full) = this.Resolve(workspaceId, path);
        var content = await TryReadAsync(full, cancellationToken).ConfigureAwait(false);
        return content is null ? null : new WorkspaceFile(id, normalized, content, WorkspaceETags.Compute(content));
    }

    /// <inheritdoc/>
    public async Task<WriteResult> WriteAsync(string workspaceId, string path, string content, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        var (id, normalized, full) = this.Resolve(workspaceId, path);
        await this.writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            this.ThrowIfOccupied(id, normalized);
            var current = await TryReadAsync(full, cancellationToken).ConfigureAwait(false);
            if (!WorkspaceETags.Satisfies(ifMatch, current is null ? null : WorkspaceETags.Compute(current)))
            {
                return new WriteResult(WriteOutcome.ETagMismatch, null);
            }

            var directory = Path.GetDirectoryName(full)!;
            try
            {
                Directory.CreateDirectory(directory);
            }
            catch (IOException) when (!Directory.Exists(directory))
            {
                // A parent segment became a file after the check above (another process).
                this.ThrowIfOccupied(id, normalized);
                throw;
            }

            // Re-check after creating directories: nothing on the way may have become a link out of the root.
            this.Resolve(workspaceId, path);
            var temp = Path.Combine(directory, TempFilePrefix + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                await File.WriteAllTextAsync(temp, content, Utf8NoBom, cancellationToken).ConfigureAwait(false);
                File.Move(temp, full, overwrite: true);
            }
            finally
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }
            }

            return new WriteResult(current is null ? WriteOutcome.Created : WriteOutcome.Updated, WorkspaceETags.Compute(content));
        }
        finally
        {
            this.writeGate.Release();
        }
    }

    /// <inheritdoc/>
    public async Task<WriteOutcome?> DeleteAsync(string workspaceId, string path, string? ifMatch, CancellationToken cancellationToken)
    {
        var (_, normalized, full) = this.Resolve(workspaceId, path);
        await this.writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Directory.Exists(full))
            {
                throw new WorkspacePathConflictException($"'{normalized}' is a directory, not a file.");
            }

            var current = await TryReadAsync(full, cancellationToken).ConfigureAwait(false);
            if (current is null)
            {
                return null;
            }

            if (!WorkspaceETags.Satisfies(ifMatch, WorkspaceETags.Compute(current)))
            {
                return WriteOutcome.ETagMismatch;
            }

            File.Delete(full);
            return WriteOutcome.Updated;
        }
        finally
        {
            this.writeGate.Release();
        }
    }

    private static bool IsValidId(string name)
    {
        try
        {
            WorkspacePaths.NormalizeWorkspaceId(name);
            return !name.StartsWith(TempFilePrefix, StringComparison.Ordinal);
        }
        catch (WorkspacePathException)
        {
            return false;
        }
    }

    private static async Task<string?> TryReadAsync(string full, CancellationToken cancellationToken)
    {
        try
        {
            return await File.ReadAllTextAsync(full, Utf8NoBom, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException && !File.Exists(full))
        {
            return null;
        }
    }

    // Reads the workspace's files (all, or those ending with `extension`) in one pass, ordered by path; null when the
    // workspace directory does not exist.
    private async Task<IReadOnlyList<WorkspaceFile>?> ReadWorkspaceAsync(string workspaceId, string? extension, CancellationToken cancellationToken)
    {
        var id = WorkspacePaths.NormalizeWorkspaceId(workspaceId);
        var directory = this.ResolveWorkspace(workspaceId);
        if (!Directory.Exists(directory))
        {
            return null;
        }

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = true,
        };
        var files = new List<WorkspaceFile>();
        foreach (var file in Directory.EnumerateFiles(directory, "*", options))
        {
            if (Path.GetFileName(file).StartsWith(TempFilePrefix, StringComparison.Ordinal)
                || (extension is not null && !file.EndsWith(extension, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var relative = Path.GetRelativePath(directory, file).Replace(Path.DirectorySeparatorChar, '/');
            string normalized;
            try
            {
                normalized = WorkspacePaths.NormalizeFilePath(relative);
            }
            catch (WorkspacePathException)
            {
                continue;
            }

            var content = await TryReadAsync(file, cancellationToken).ConfigureAwait(false);
            if (content is not null)
            {
                files.Add(new WorkspaceFile(id, normalized, content, WorkspaceETags.Compute(content)));
            }
        }

        files.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        return files;
    }

    private string ResolveWorkspace(string workspaceId) =>
        this.Confine(WorkspacePaths.NormalizeWorkspaceId(workspaceId), [WorkspacePaths.NormalizeWorkspaceId(workspaceId)]);

    private (string Id, string Path, string Full) Resolve(string workspaceId, string path)
    {
        var id = WorkspacePaths.NormalizeWorkspaceId(workspaceId);
        var normalized = WorkspacePaths.NormalizeFilePath(path);
        string[] segments = [id, .. normalized.Split('/')];
        return (id, normalized, this.Confine(path, segments));
    }

    // Confinement (C-62): the lexical full path must be under the root, and every existing component that is a link
    // (symlink or junction) must resolve under the root.
    private string Confine(string original, string[] segments)
    {
        var full = Path.GetFullPath(Path.Combine([this.root, .. segments]));
        if (!this.IsUnderRoot(full))
        {
            throw new WorkspacePathException($"The path '{original}' escapes the workspace root.");
        }

        var current = this.root;
        foreach (var segment in segments)
        {
            current = Path.Combine(current, segment);
            FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (info.LinkTarget is not null)
            {
                FileSystemInfo? target;
                try
                {
                    target = info.ResolveLinkTarget(returnFinalTarget: true);
                }
                catch (IOException ex)
                {
                    // A link cycle, or a chain too long to follow, cannot be confined.
                    throw new WorkspacePathException($"The path '{original}' passes through a link that cannot be resolved: {ex.Message}");
                }

                if (target is null || !this.IsUnderRoot(Path.GetFullPath(target.FullName)))
                {
                    throw new WorkspacePathException($"The path '{original}' passes through a link that leaves the workspace root.");
                }
            }
            else if (!info.Exists)
            {
                break;
            }
        }

        return full;
    }

    // A file cannot be written where the workspace has a directory, nor under a segment that is an existing file.
    private void ThrowIfOccupied(string id, string normalized)
    {
        var segments = normalized.Split('/');
        var current = Path.Combine(this.root, id);
        if (File.Exists(current))
        {
            throw new WorkspacePathConflictException($"The workspace '{id}' is a file, not a directory.");
        }

        for (var i = 0; i < segments.Length; i++)
        {
            current = Path.Combine(current, segments[i]);
            var last = i == segments.Length - 1;
            if (!last && File.Exists(current))
            {
                var parent = string.Join('/', segments, 0, i + 1);
                throw new WorkspacePathConflictException($"Cannot write '{normalized}': '{parent}' is a file, not a directory.");
            }

            if (last && Directory.Exists(current))
            {
                throw new WorkspacePathConflictException($"'{normalized}' is a directory, not a file.");
            }

            if (!last && !Directory.Exists(current))
            {
                return;
            }
        }
    }

    private bool IsUnderRoot(string full) => IsUnder(full, this.root) || IsUnder(full, this.resolvedRoot);

    private static bool IsUnder(string full, string directory) =>
        full.Length > directory.Length
        && full.StartsWith(directory, PathComparison)
        && (full[directory.Length] == Path.DirectorySeparatorChar || full[directory.Length] == Path.AltDirectorySeparatorChar);
}
