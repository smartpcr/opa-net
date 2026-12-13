// -----------------------------------------------------------------------
// <copyright file="FileSystemDriver.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Formats.Tar;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Support;
using OpaNet.TestFixtures;

/// <summary>
/// The driver behind <c>fixture.workspace</c>, <c>fixture.writeFiles</c>, <c>fixture.copy</c>, <c>fixture.generate</c>
/// and <c>fs.*</c> (architecture 4.x, <c>local-fs</c>). A workspace is a <see cref="TempDirFixture"/> under
/// <see cref="AcceptanceRun.FsRoot"/> or the OS temp directory, registered on the case's <see cref="ResourceStack"/> so
/// <c>case.end</c> deletes it. A relative path is resolved against the case's most recent workspace; reads and lists
/// accept any path, while every write stays inside one of the case's workspaces. Text is written as UTF-8 without a BOM
/// and with its line endings as authored; listed paths use <c>/</c> and are sorted ordinally on every OS.
/// </summary>
public sealed class FileSystemDriver : AcceptanceDriver
{
    /// <summary>The <see cref="AcceptanceCase.Items"/> key of the case's workspaces.</summary>
    public const string WorkspacesItem = "fs.workspaces";

    /// <summary>The <c>fixture.copy</c> prefix that names a directory of the embedded OPA corpus.</summary>
    public const string CorpusPrefix = "corpus:";

    /// <summary>The largest generated text whose value <c>fixture.generate</c> also captures.</summary>
    public const int SmallValueLimit = 1024 * 1024;

    // ERROR_PRIVILEGE_NOT_HELD: Windows refused a symbolic link to a process without the symlink privilege.
    private const int ErrorPrivilegeNotHeld = 1314;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly Lazy<IReadOnlyDictionary<string, byte[]>> Corpus =
        new(() => EmbeddedCorpus.ReadArchive(typeof(FileSystemDriver).Assembly, EmbeddedCorpus.CasesResource));

    private static readonly EnumerationOptions AllFiles = new() { RecurseSubdirectories = true, AttributesToSkip = 0 };

    private readonly AcceptanceRun run;

    /// <summary>Initializes a new instance of the <see cref="FileSystemDriver"/> class.</summary>
    /// <param name="run">The run, for the workspace root and the repository root.</param>
    /// <param name="context">The case whose workspaces the driver uses.</param>
    /// <param name="seams">The deterministic services.</param>
    public FileSystemDriver(AcceptanceRun run, AcceptanceCase context, ServiceSeams seams)
        : base(context, seams)
    {
        this.run = run ?? throw new ArgumentNullException(nameof(run));
    }

    /// <summary>Gets the case's workspaces, oldest first; the last one resolves relative paths.</summary>
    public IReadOnlyList<string> Workspaces => this.State.Snapshot();

    private WorkspaceList State => (WorkspaceList)this.Case.Items.GetOrAdd(WorkspacesItem, _ => new WorkspaceList());

    /// <summary>Returns the driver for the case <paramref name="request"/>'s step belongs to.</summary>
    /// <exception cref="ActionException">The case has not begun.</exception>
    public static FileSystemDriver For(ActionRequest request)
    {
        var run = AcceptanceRun.Of(request);
        return new FileSystemDriver(run, run.For(request), ServiceSeams.Default());
    }

    /// <summary><c>fixture.workspace</c>: creates a workspace and makes it the current one.</summary>
    public OrderedMap Workspace(StepReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var name = reader.Text("name");
        if (name is not null && (name is "" or "." or ".." || name.IndexOfAny(['/', '\\']) >= 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
        {
            throw reader.Fail($"name '{name}' must be a single folder name");
        }

        var path = this.run.CreateWorkspace(this.Case).Path;
        if (name is not null)
        {
            path = Path.Combine(path, name);
            Directory.CreateDirectory(path);
        }

        this.State.Add(path);
        return CaptureBuilder.For(reader.Spec).Set("path", path).Build();
    }

    /// <summary><c>fixture.writeFiles</c>: writes each file as UTF-8 without a BOM; an object or array as JSON.</summary>
    public OrderedMap WriteFiles(StepReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var files = reader.Map("files")!;
        var dir = reader.Text("dir");
        if (dir is not null && Path.IsPathRooted(dir))
        {
            throw reader.Fail($"dir '{dir}' must be relative to the workspace");
        }

        var paths = new List<object?>();
        foreach (var key in files.Keys)
        {
            if (key.Length == 0 || Path.IsPathRooted(key))
            {
                throw reader.Fail($"file '{key}' must be a relative path");
            }

            var target = this.Resolve(reader, dir is null ? key : Path.Combine(dir, key), write: true);
            var value = files.Value(key);
            WriteBytes(target, Utf8.GetBytes(value as string ?? JsonText.Write(value, $"{reader.Action}.files.{key}")));
            paths.Add(target);
        }

        return CaptureBuilder.For(reader.Spec).Set("paths", paths).Build();
    }

    /// <summary>
    /// <c>fixture.copy</c>: copies a directory or file of the embedded corpus (<c>corpus:&lt;dir&gt;</c>, never the
    /// file system) or of the repository checkout (read-only, through <see cref="RepoPath"/>) into the workspace.
    /// </summary>
    /// <returns><c>path</c>, the absolute destination, and <c>files</c>, the copied files relative to it, sorted.</returns>
    public OrderedMap Copy(StepReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var from = reader.RequiredText("from");
        var (sources, single, name) = from.StartsWith(CorpusPrefix, StringComparison.Ordinal)
            ? CorpusSources(reader, from[CorpusPrefix.Length..].Trim('/'))
            : this.RepositorySources(reader, from);
        var to = reader.Text("to") ?? name;
        if (Path.IsPathRooted(to))
        {
            throw reader.Fail($"to '{to}' must be relative to the workspace");
        }

        // A folder may be copied into the workspace itself (to: .); every file it writes is still checked on its own.
        var destination = this.Resolve(reader, to, write: true, allowRoot: !single);
        if (!single)
        {
            Directory.CreateDirectory(destination);
        }

        var files = new List<object?>();
        foreach (var (relative, read) in sources.OrderBy(s => s.Relative, StringComparer.Ordinal))
        {
            var target = single ? destination : this.Resolve(reader, Path.Combine(destination, relative), write: true);
            WriteBytes(target, read());
            files.Add(single ? Path.GetFileName(destination) : relative);
        }

        return CaptureBuilder.For(reader.Spec).Set("path", destination).Set("files", files).Build();
    }

    /// <summary>
    /// <c>fixture.generate</c>: generates seeded data (<see cref="FixtureGenerator"/>) and writes it to <c>path</c> when
    /// given. <c>path</c> is empty when nothing was written; <c>value</c> is <see langword="null"/> above
    /// <see cref="SmallValueLimit"/> bytes, and for kind json or input nested deeper than 999 levels (text only).
    /// </summary>
    public OrderedMap Generate(StepReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var generated = FixtureGenerator.Generate(reader);
        var bytes = Utf8.GetBytes(generated.Text);
        var total = (long)bytes.Length;
        var path = string.Empty;
        if (reader.Text("path") is { } relative)
        {
            path = this.Resolve(reader, relative, write: true);
            if (generated.Files is { } files)
            {
                // A policy set is a folder: each file is written below it, so path names the folder.
                total = 0;
                foreach (var (name, text) in files)
                {
                    var content = Utf8.GetBytes(text);
                    WriteBytes(this.Resolve(reader, Path.Combine(path, name), write: true), content);
                    total += content.Length;
                }
            }
            else if (generated.Archive is { } archive)
            {
                WriteBytes(path, archive);
                total = archive.Length;
            }
            else
            {
                WriteBytes(path, bytes);
            }
        }

        return CaptureBuilder.For(reader.Spec)
            .Set("path", path)
            .Set("bytes", total)
            .Set("value", total <= SmallValueLimit ? generated.Value : null)
            .Build();
    }

    /// <summary><c>fs.read</c>: reads a file, or reports <c>exists: false</c> with empty values when it is absent.</summary>
    public OrderedMap Read(StepReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var path = this.Resolve(reader, reader.RequiredText("path"), write: false);
        if (Directory.Exists(path))
        {
            throw reader.Fail($"'{path}' is a directory; use fs.list");
        }

        var capture = CaptureBuilder.For(reader.Spec);
        if (!File.Exists(path))
        {
            return capture.Set("exists", false).Set("content", string.Empty).Set("json", null).Set("bytes", 0L)
                .Set("lines", new List<object?>()).Set("mode", string.Empty).Set("sha256", string.Empty).Set("lastWriteTime", string.Empty).Build();
        }

        var bytes = File.ReadAllBytes(path);
        var content = Utf8.GetString(bytes);
        var lines = content.Split('\n').Select(l => (object?)l.TrimEnd('\r')).ToList();
        if (lines.Count > 0 && (string)lines[^1]! == string.Empty)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return capture.Set("exists", true).Set("content", content).Set("json", ParseContent(path, content)).Set("bytes", (long)bytes.Length)
            .Set("lines", lines).Set("mode", Mode(path)).Set("sha256", EmbeddedCorpus.Sha256Hex(bytes))
            .Set("lastWriteTime", File.GetLastWriteTimeUtc(path).ToString("O", CultureInfo.InvariantCulture)).Build();
    }

    /// <summary>
    /// <c>fs.list</c>: lists the files under a folder (with its folders too when not recursive) or the entries of a
    /// <c>.tar.gz</c> archive, relative, with <c>/</c> separators, sorted ordinally. A missing path lists nothing.
    /// </summary>
    public OrderedMap List(StepReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var path = this.Resolve(reader, reader.RequiredText("path"), write: false);
        var recursive = reader.Bool("recursive") ?? true;
        IEnumerable<string> entries;
        if (Directory.Exists(path))
        {
            entries = recursive
                ? Directory.EnumerateFiles(path, "*", AllFiles)
                : Directory.EnumerateFileSystemEntries(path, "*", new EnumerationOptions { AttributesToSkip = 0 });
            entries = entries.Select(e => Path.GetRelativePath(path, e).Replace('\\', '/'));
        }
        else if (File.Exists(path))
        {
            entries = path.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase)
                ? ArchiveEntries(path, recursive)
                : throw reader.Fail($"'{path}' is neither a folder nor a .tar.gz archive");
        }
        else
        {
            entries = [];
        }

        var sorted = entries.Order(StringComparer.Ordinal).Cast<object?>().ToList();
        return CaptureBuilder.For(reader.Spec).Set("entries", sorted).Set("count", (long)sorted.Count).Build();
    }

    /// <summary>
    /// <c>fs.mutate</c>: changes a file inside a workspace to set up a fault. Each <c>op</c> takes exactly its own
    /// parameters; an op the OS cannot perform (<c>chmod</c> on Windows) fails the step. <c>chmod</c> accepts a file or a
    /// folder; every other op that needs an existing path needs a file. <c>symlink</c> on Windows without the symlink
    /// privilege links a folder target with a junction and fails the step for a file target.
    /// </summary>
    public OrderedMap Mutate(StepReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var op = reader.RequiredText("op");
        string[] takes = op switch
        {
            "write" or "append" => ["content"],
            "replace" => ["find", "content"],
            "chmod" => ["mode"],
            "symlink" or "rename" => ["target"],
            _ => [],
        };
        foreach (var name in new[] { "content", "find", "mode", "target" })
        {
            if (reader.Has(name) != takes.Contains(name))
            {
                throw reader.Fail(takes.Contains(name) ? $"op {op} requires '{name}'" : $"op {op} does not take '{name}'");
            }
        }

        // delete, rename and symlink act on a link itself, never on what it points to, so only they accept one.
        var path = this.Resolve(reader, reader.RequiredText("path"), write: true, allowFinalLink: op is "delete" or "rename" or "symlink");
        var exists = File.Exists(path);
        if (op is "chmod" && !exists && Directory.Exists(path))
        {
            // chmod is the one content-free op that also applies to a folder, such as a read-only output folder.
            exists = true;
        }

        if (op is not ("write" or "append" or "symlink" or "delete" or "rename") && !exists)
        {
            throw reader.Fail($"op {op}: file '{path}' does not exist");
        }

        switch (op)
        {
            case "write":
                WriteBytes(path, Utf8.GetBytes(reader.Text("content")!));
                break;
            case "append":
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using (var stream = new FileStream(path, FileMode.Append, FileAccess.Write))
                {
                    stream.Write(Utf8.GetBytes(reader.Text("content")!));
                }

                break;
            case "replace":
                var text = Utf8.GetString(File.ReadAllBytes(path));
                var find = reader.Text("find")!;
                if (find.Length == 0 || !text.Contains(find, StringComparison.Ordinal))
                {
                    throw reader.Fail($"op replace: '{find}' does not occur in '{path}'");
                }

                File.WriteAllBytes(path, Utf8.GetBytes(text.Replace(find, reader.Text("content")!, StringComparison.Ordinal)));
                break;
            case "delete":
                if (IsLink(path))
                {
                    DeleteLink(path);
                }
                else if (Directory.Exists(path))
                {
                    Directory.Delete(path, recursive: true);
                }
                else
                {
                    File.Delete(exists ? path : throw reader.Fail($"op delete: '{path}' does not exist"));
                }

                break;
            case "rename":
                this.Rename(reader, path, exists);
                break;
            case "corrupt":
                var bytes = File.ReadAllBytes(path);
                if (bytes.Length == 0)
                {
                    throw reader.Fail($"op corrupt: '{path}' is empty");
                }

                bytes[bytes.Length / 2] ^= 0xFF;
                File.WriteAllBytes(path, bytes);
                break;
            case "truncate":
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Write))
                {
                    stream.SetLength(stream.Length / 2);
                }

                break;
            case "chmod":
                Chmod(reader, path, reader.Text("mode")!);
                break;
            case "symlink":
                this.Symlink(reader, path, reader.Text("target")!);
                break;
            case "lock":
                this.Lock(path);
                break;
        }

        return CaptureBuilder.For(reader.Spec).Set("ok", true).Build();
    }

    /// <summary>
    /// Resolves a path a step gives as the <c>fs.*</c> actions do: a relative path against the case's current workspace.
    /// With <paramref name="write"/>, the path must lie strictly inside one of the case's workspaces and not go through a
    /// link, so a driver that generates files (<see cref="KeyMaterialDriver"/>) keeps them in the workspace (HC-11).
    /// </summary>
    /// <exception cref="ActionException">The path is relative without a workspace, or a write would leave the workspaces.</exception>
    public string Locate(StepReader reader, string path, bool write)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(path);
        return this.Resolve(reader, path, write);
    }

    /// <summary>
    /// Writes a new file inside the case's workspaces (<see cref="Locate"/>), creating folders as needed. An existing
    /// file or folder fails the step: generated material is never overwritten.
    /// </summary>
    /// <returns>The absolute path written.</returns>
    public string WriteNew(StepReader reader, string path, byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var target = this.Locate(reader, path, write: true);
        if (File.Exists(target) || Directory.Exists(target))
        {
            throw reader.Fail($"'{target}' already exists; generated files are never overwritten");
        }

        WriteBytes(target, bytes);
        return target;
    }

    private static (IEnumerable<(string Relative, Func<byte[]> Read)> Sources, bool Single, string Name) CorpusSources(StepReader reader, string dir)
    {
        var corpus = Corpus.Value;
        var name = dir.Contains('/', StringComparison.Ordinal) ? dir[(dir.LastIndexOf('/') + 1)..] : dir;
        if (dir.Length > 0 && corpus.TryGetValue(dir, out var file))
        {
            return ([(name, () => file)], true, name);
        }

        var prefix = dir.Length == 0 ? string.Empty : dir + "/";
        var sources = corpus.Where(e => e.Key.StartsWith(prefix, StringComparison.Ordinal))
            .Select(e => (e.Key[prefix.Length..], (Func<byte[]>)(() => e.Value))).ToList();
        return sources.Count > 0
            ? (sources, false, dir.Length == 0 ? "corpus" : name)
            : throw reader.Fail($"'{CorpusPrefix}{dir}' names no file or directory of the embedded corpus {EmbeddedCorpus.CasesResource}");
    }

    private (IEnumerable<(string Relative, Func<byte[]> Read)> Sources, bool Single, string Name) RepositorySources(StepReader reader, string from)
    {
        string source;
        try
        {
            source = RepoPath.Resolve(this.run.RepoRoot, from);
        }
        catch (ArgumentException ex)
        {
            throw reader.Fail($"from '{from}': {ex.Message}");
        }

        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(source));
        if (File.Exists(source))
        {
            return ([(name, () => File.ReadAllBytes(source))], true, name);
        }

        return Directory.Exists(source)
            ? (Directory.EnumerateFiles(source, "*", AllFiles)
                .Select(f => (Path.GetRelativePath(source, f).Replace('\\', '/'), (Func<byte[]>)(() => File.ReadAllBytes(f)))).ToList(), false, name)
            : throw reader.Fail($"from '{from}' does not exist under the repository root {this.run.RepoRoot}");
    }

    private static IEnumerable<string> ArchiveEntries(string path, bool recursive)
    {
        var names = new List<string>();
        using var file = File.OpenRead(path);
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var tar = new TarReader(gzip);
        while (tar.GetNextEntry() is { } entry)
        {
            var name = entry.Name.Replace('\\', '/');
            if (entry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile &&
                (recursive || name.TrimStart('/').IndexOf('/', StringComparison.Ordinal) < 0))
            {
                names.Add(name);
            }
        }

        return names;
    }

    private static object? ParseContent(string path, string content)
    {
        try
        {
            using var document = JsonDocument.Parse(content);
            return FromJson(document.RootElement);
        }
        catch (JsonException)
        {
        }

        if (path.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".yml", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                return SuiteDocument.Load(content).Value;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
            }
        }

        return null;
    }

    private static object? FromJson(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var map = new OrderedMap();
                foreach (var property in element.EnumerateObject())
                {
                    map.Set(property.Name, FromJson(property.Value));
                }

                return map;
            case JsonValueKind.Array:
                return element.EnumerateArray().Select(FromJson).ToList();
            case JsonValueKind.String:
                return element.GetString();
            case JsonValueKind.Number:
                // Box each branch separately: a conditional of long and double would promote the long to double.
                if (element.TryGetInt64(out var integer))
                {
                    return integer;
                }

                return element.GetDouble();
            case JsonValueKind.True:
                return true;
            case JsonValueKind.False:
                return false;
            default:
                return null;
        }
    }

    private static string Mode(string path) =>
        OperatingSystem.IsWindows() ? string.Empty : Convert.ToString((int)File.GetUnixFileMode(path) & 0x1FF, 8).PadLeft(3, '0');

    private static void Chmod(StepReader reader, string path, string mode)
    {
        if (mode.Length is < 3 or > 4 || mode.Any(c => c is < '0' or > '7'))
        {
            throw reader.Fail($"op chmod: mode '{mode}' is not an octal permission such as 000 or 444");
        }

        if (OperatingSystem.IsWindows())
        {
            throw reader.Fail("op chmod is not supported on Windows");
        }

        File.SetUnixFileMode(path, (UnixFileMode)Convert.ToInt32(mode, 8));
    }

    private static void WriteBytes(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    private static bool IsLink(string path)
    {
        try
        {
            // Attributes are read without following the link: a symlink or a Windows junction is a reparse point.
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 || new FileInfo(path).LinkTarget is not null;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
    }

    // Removes the link only; a Windows directory link or junction is removed as a directory, without recursing.
    private static void DeleteLink(string path)
    {
        if (OperatingSystem.IsWindows() && (File.GetAttributes(path) & FileAttributes.Directory) != 0)
        {
            Directory.Delete(path);
        }
        else
        {
            File.Delete(path);
        }
    }

    private static void CreateJunction(StepReader reader, string path, string target)
    {
        // Windows paths cannot contain '"', so quoting each path keeps cmd from interpreting any other character.
        var start = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/d /c mklink /J \"{path}\" \"{target}\"")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var mklink = System.Diagnostics.Process.Start(start)!;
        var output = mklink.StandardOutput.ReadToEndAsync();
        var error = mklink.StandardError.ReadToEnd();
        mklink.WaitForExit();
        if (mklink.ExitCode != 0 || !IsLink(path))
        {
            throw reader.Fail($"op symlink: creating a junction '{path}' -> '{target}' failed (exit {mklink.ExitCode}): {error.Trim()} {output.Result.Trim()}".TrimEnd());
        }
    }

    // Every existing component below the workspace root must be a real folder (and the target a real file, unless the
    // op acts on a link itself), so a link planted in a workspace cannot carry a write outside it.
    private static void EnsureNoLinks(StepReader reader, string root, string full, bool allowFinalLink)
    {
        var parts = Path.GetRelativePath(root, full).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var current = root;
        for (var i = 0; i < parts.Length && parts[i] != "."; i++)
        {
            current = Path.Combine(current, parts[i]);
            if ((i < parts.Length - 1 || !allowFinalLink) && IsLink(current))
            {
                throw reader.Fail($"'{full}' goes through the link '{current}'; the harness never writes through a link, which can leave the case's workspaces");
            }
        }
    }

    private void Symlink(StepReader reader, string path, string target)
    {
        var resolved = this.Resolve(reader, target, write: false);

        // The parent first: on Windows File.Delete throws for a path under a folder that does not exist yet.
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (IsLink(path))
        {
            DeleteLink(path);
        }
        else if (Directory.Exists(path))
        {
            throw reader.Fail($"op symlink: '{path}' is a directory");
        }
        else if (File.Exists(path))
        {
            File.Delete(path);
        }

        var folder = Directory.Exists(resolved);
        try
        {
            if (folder)
            {
                Directory.CreateSymbolicLink(path, resolved);
            }
            else
            {
                File.CreateSymbolicLink(path, resolved);
            }
        }
        catch (IOException ex) when (OperatingSystem.IsWindows() && (ex.HResult & 0xFFFF) == ErrorPrivilegeNotHeld)
        {
            // Without SeCreateSymbolicLinkPrivilege or Developer Mode, a junction still plants a folder link; a file
            // has no unprivileged equivalent.
            if (!folder)
            {
                throw reader.Fail($"op symlink needs symlink privilege on Windows (Developer Mode or an elevated run) to link '{path}' to the file '{resolved}'; a folder target falls back to a junction");
            }

            CreateJunction(reader, path, resolved);
        }
    }

    // Moves a file, folder or link to target, which must be a new path inside a workspace.
    private void Rename(StepReader reader, string path, bool exists)
    {
        var isDirectory = Directory.Exists(path);
        if (!exists && !isDirectory && !IsLink(path))
        {
            throw reader.Fail($"op rename: '{path}' does not exist");
        }

        var destination = this.Resolve(reader, reader.Text("target")!, write: true);
        if (File.Exists(destination) || Directory.Exists(destination) || IsLink(destination))
        {
            throw reader.Fail($"op rename: target '{destination}' already exists");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        if (isDirectory)
        {
            Directory.Move(path, destination);
        }
        else
        {
            File.Move(path, destination);
        }
    }
    // The lock is held until case.end disposes the case's resources, so a later step meets a file it cannot open.
    private void Lock(string path)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        try
        {
            this.Case.Resources.Push($"lock {path}", stream);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private string Resolve(StepReader reader, string path, bool write, bool allowRoot = false, bool allowFinalLink = false)
    {
        string full;
        if (Path.IsPathRooted(path))
        {
            full = Path.GetFullPath(path);
        }
        else
        {
            var current = this.State.Current ?? throw reader.Fail($"path '{path}' is relative and the case has no fixture.workspace");
            full = Path.GetFullPath(Path.Combine(current, path));
        }

        if (write)
        {
            var root = this.State.RootOf(full, allowRoot)
                ?? throw reader.Fail($"'{full}' is outside the case's workspaces; the harness writes only inside fixture.workspace folders");
            EnsureNoLinks(reader, root, full, allowFinalLink);
        }

        return full;
    }
    /// <summary>The case's workspaces; steps of one case may run on different threads.</summary>
    private sealed class WorkspaceList
    {
        private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        private readonly List<string> paths = [];

        public string? Current
        {
            get
            {
                lock (this.paths)
                {
                    return this.paths.Count == 0 ? null : this.paths[^1];
                }
            }
        }

        public void Add(string path)
        {
            lock (this.paths)
            {
                this.paths.Add(Path.GetFullPath(path));
            }
        }

        public IReadOnlyList<string> Snapshot()
        {
            lock (this.paths)
            {
                return [.. this.paths];
            }
        }

        // The workspace holding full, strictly below it unless allowRoot: a step never writes over or deletes the
        // workspace folder itself, but a folder copy may target it.
        public string? RootOf(string full, bool allowRoot) => this.Snapshot().FirstOrDefault(root =>
        {
            var trimmed = Path.TrimEndingDirectorySeparator(root);
            return (allowRoot && string.Equals(Path.TrimEndingDirectorySeparator(full), trimmed, PathComparison)) ||
                (full.Length > trimmed.Length + 1 && full.StartsWith(trimmed + Path.DirectorySeparatorChar, PathComparison));
        });
    }
}