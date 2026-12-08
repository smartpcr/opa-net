// -----------------------------------------------------------------------
// <copyright file="WorkspaceResource.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Hosting;

/// <summary>
/// A case workspace directory on an <see cref="AcceptanceCase"/>'s <see cref="ResourceStack"/>: disposing it deletes
/// the directory recursively, retrying a bounded number of times while a file in it is locked (an antivirus scan or a
/// child process that has not released a handle yet on Windows, R-8). The last failure is rethrown with the path, so
/// <c>case.end</c> reports the workspace as a leak.
/// </summary>
public sealed class WorkspaceResource : IAsyncDisposable
{
    /// <summary>How many times a delete is attempted by default.</summary>
    public const int DefaultAttempts = 5;

    /// <summary>The wait between two attempts by default.</summary>
    public static readonly TimeSpan DefaultRetryDelay = TimeSpan.FromMilliseconds(200);

    private readonly TimeProvider time;
    private readonly int maxAttempts;
    private readonly TimeSpan retryDelay;
    private readonly Action<string> delete;

    /// <summary>Initializes a new instance of the <see cref="WorkspaceResource"/> class.</summary>
    /// <param name="path">The workspace directory.</param>
    /// <param name="time">Times the wait between attempts.</param>
    /// <param name="maxAttempts">How many times the delete is attempted, at least 1.</param>
    /// <param name="retryDelay">The wait between two attempts; <see cref="DefaultRetryDelay"/> by default.</param>
    /// <param name="delete">Deletes the directory; by default clears read-only attributes under it, then deletes it recursively.</param>
    public WorkspaceResource(string path, TimeProvider time, int maxAttempts = DefaultAttempts, TimeSpan? retryDelay = null, Action<string>? delete = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxAttempts, 1);
        this.Path = path;
        this.time = time ?? throw new ArgumentNullException(nameof(time));
        this.maxAttempts = maxAttempts;
        this.retryDelay = retryDelay ?? DefaultRetryDelay;
        this.delete = delete ?? DeleteDirectory;
    }

    /// <summary>Gets the workspace directory.</summary>
    public string Path { get; }

    /// <summary>Gets how many delete attempts disposal made.</summary>
    public int Attempts { get; private set; }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        while (true)
        {
            this.Attempts++;
            try
            {
                this.delete(this.Path);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (this.Attempts >= this.maxAttempts)
                {
                    throw new IOException(
                        $"could not delete workspace {this.Path} after {this.Attempts} attempt(s): {exception.Message}",
                        exception);
                }
            }

            await Task.Delay(this.retryDelay, this.time).ConfigureAwait(false);
        }
    }

    private static void DeleteDirectory(string path)
    {
        var root = new DirectoryInfo(path);
        if (!root.Exists)
        {
            return;
        }

        // A read-only entry makes a recursive delete fail deterministically on Windows, which retrying cannot fix.
        ClearReadOnly(root);
        var entries = root.EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 });
        foreach (var entry in entries)
        {
            ClearReadOnly(entry);
        }

        root.Delete(recursive: true);
    }

    private static void ClearReadOnly(FileSystemInfo entry)
    {
        var attributes = entry.Attributes;
        if ((attributes & FileAttributes.ReadOnly) != 0 && (attributes & FileAttributes.ReparsePoint) == 0)
        {
            entry.Attributes = attributes & ~FileAttributes.ReadOnly;
        }
    }
}
