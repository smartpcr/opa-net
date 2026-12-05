// -----------------------------------------------------------------------
// <copyright file="IFileSystemView.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Cli;

/// <summary>
/// Every file the CLI reads or writes goes through this view (architecture.md 4.2), so command logic is testable
/// in memory (<see cref="InMemoryFileSystemView"/>) and against real files (<see cref="PhysicalFileSystemView"/>).
/// Paths are as typed on the command line: relative to the view's working directory, with <c>/</c> or <c>\</c>.
/// </summary>
public interface IFileSystemView
{
    /// <summary>Gets a value indicating whether <paramref name="path"/> is an existing file.</summary>
    /// <param name="path">The path.</param>
    /// <returns><see langword="true"/> when the file exists.</returns>
    bool FileExists(string path);

    /// <summary>Gets a value indicating whether <paramref name="path"/> is an existing directory.</summary>
    /// <param name="path">The path.</param>
    /// <returns><see langword="true"/> when the directory exists.</returns>
    bool DirectoryExists(string path);

    /// <summary>Reads a file.</summary>
    /// <param name="path">The path.</param>
    /// <returns>The file content.</returns>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    byte[] ReadAllBytes(string path);

    /// <summary>Creates or replaces a file, creating its parent directories.</summary>
    /// <param name="path">The path.</param>
    /// <param name="content">The content.</param>
    void WriteAllBytes(string path, byte[] content);

    /// <summary>Lists every file below <paramref name="directory"/>, recursively.</summary>
    /// <param name="directory">The directory.</param>
    /// <returns>Paths relative to <paramref name="directory"/> using <c>/</c>, in ordinal order.</returns>
    IReadOnlyList<string> EnumerateFiles(string directory);
}

/// <summary>The real file system, relative to a working directory.</summary>
public sealed class PhysicalFileSystemView : IFileSystemView
{
    private readonly string root;

    /// <summary>Initializes a new instance of the <see cref="PhysicalFileSystemView"/> class.</summary>
    /// <param name="workingDirectory">The directory relative paths resolve against; the process working directory when <see langword="null"/>.</param>
    public PhysicalFileSystemView(string? workingDirectory = null)
    {
        this.root = Path.GetFullPath(workingDirectory ?? Directory.GetCurrentDirectory());
    }

    /// <inheritdoc/>
    public bool FileExists(string path) => File.Exists(this.Resolve(path));

    /// <inheritdoc/>
    public bool DirectoryExists(string path) => Directory.Exists(this.Resolve(path));

    /// <inheritdoc/>
    public byte[] ReadAllBytes(string path) => File.ReadAllBytes(this.Resolve(path));

    /// <inheritdoc/>
    public void WriteAllBytes(string path, byte[] content)
    {
        var full = this.Resolve(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, content);
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> EnumerateFiles(string directory)
    {
        var full = this.Resolve(directory);
        var files = Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(full, f).Replace('\\', '/'))
            .ToList();
        files.Sort(StringComparer.Ordinal);
        return files;
    }

    private string Resolve(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Path.GetFullPath(Path.Combine(this.root, path.Length == 0 ? "." : path));
    }
}

/// <summary>An in-memory file tree keyed by <c>/</c>-separated relative paths (tests, architecture.md 9.1 A12a).</summary>
public sealed class InMemoryFileSystemView : IFileSystemView
{
    private readonly SortedDictionary<string, byte[]> files = new(StringComparer.Ordinal);

    /// <summary>Initializes a new instance of the <see cref="InMemoryFileSystemView"/> class.</summary>
    /// <param name="files">Initial files as path and UTF-8 text.</param>
    public InMemoryFileSystemView(IEnumerable<KeyValuePair<string, string>>? files = null)
    {
        foreach (var (path, text) in files ?? [])
        {
            this.WriteAllBytes(path, new System.Text.UTF8Encoding(false).GetBytes(text));
        }
    }

    /// <summary>Gets the files, keyed by normalized path.</summary>
    public IReadOnlyDictionary<string, byte[]> Files => this.files;

    /// <inheritdoc/>
    public bool FileExists(string path) => this.files.ContainsKey(Normalize(path));

    /// <inheritdoc/>
    public bool DirectoryExists(string path)
    {
        var prefix = DirectoryPrefix(path);
        return prefix.Length == 0 || this.files.Keys.Any(k => k.StartsWith(prefix, StringComparison.Ordinal));
    }

    /// <inheritdoc/>
    public byte[] ReadAllBytes(string path) =>
        this.files.TryGetValue(Normalize(path), out var content)
            ? content
            : throw new FileNotFoundException($"Could not find file '{path}'.", path);

    /// <inheritdoc/>
    public void WriteAllBytes(string path, byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var key = Normalize(path);
        if (key.Length == 0)
        {
            throw new ArgumentException("A file path is required.", nameof(path));
        }

        this.files[key] = content;
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> EnumerateFiles(string directory)
    {
        var prefix = DirectoryPrefix(directory);
        return [.. this.files.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).Select(k => k[prefix.Length..])];
    }

    private static string DirectoryPrefix(string path)
    {
        var normalized = Normalize(path);
        return normalized.Length == 0 ? string.Empty : normalized + "/";
    }

    private static string Normalize(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var segments = new List<string>();
        foreach (var segment in path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == "..")
            {
                if (segments.Count == 0)
                {
                    throw new ArgumentException($"Path '{path}' escapes the file view.", nameof(path));
                }

                segments.RemoveAt(segments.Count - 1);
            }
            else if (segment != ".")
            {
                segments.Add(segment);
            }
        }

        return string.Join('/', segments);
    }
}
