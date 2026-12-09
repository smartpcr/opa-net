// -----------------------------------------------------------------------
// <copyright file="fixture-and-file-system-driversSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;

using System.Collections;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>fixture-and-file-system-drivers.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase
/// "Engine and Fixture Actions H1", Stage 2.2 Fixture and File System Drivers). The built <c>OpaNet.Acceptance</c>
/// binding, its <c>Smartpcr.BddSuite</c> runtime and the <c>OpaNet.Acceptance.UnitTest</c> helpers
/// (<c>FakeActionRequest</c>, <c>CatalogShape</c>) are loaded from <c>OpaNet.Acceptance.UnitTest</c>'s output folder in
/// a separate <see cref="AssemblyLoadContext"/> (this project keeps their YamlDotNet and JsonSchema.Net ranges out of its
/// graph, NU1608), and the real <c>case.*</c>, <c>fixture.*</c> and <c>fs.*</c> handlers run against real workspaces.
/// Only BCL types cross the context boundary.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class FixtureAndFileSystemDriversSteps
{
    private const string FeatureTitle = "engine_and_fixture_actions_h1_fixture_and_file_system_drivers";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private readonly List<IDisposable> disposables = [];
    private readonly List<string> workspaces = [];

    private object? run;
    private string? caseName;
    private object? endCapture;

    private List<(string Path, string Content)> files = [];
    private object? writeCapture;

    private List<Dictionary<string, string>> generateRows = [];
    private readonly List<GeneratedTree> trees = [];

    private object? listCapture;

    private string? corpusDir;
    private IReadOnlyDictionary<string, byte[]> embedded = new Dictionary<string, byte[]>();
    private readonly List<(string Path, byte[] Bytes, FileStream Handle)> decoys = [];
    private object? copyCapture;

    [AfterScenario]
    public void DisposeScenarioResources()
    {
        foreach (var disposable in Enumerable.Reverse(this.disposables))
        {
            disposable.Dispose();
        }

        this.disposables.Clear();
    }

    // ---------------- shared: run, case and workspace ----------------

    [Given("an AcceptanceRun started with OPANET_E2E_FS_ROOT from the process environment and no journal")]
    public void GivenAnAcceptanceRunFromTheProcessEnvironment()
    {
        var variable = Acceptance.FsRootVariable;
        var value = Environment.GetEnvironmentVariable(variable);

        // Only the workspace root is passed through: a fake case must never reach OPANET_ACCEPTANCE_JOURNAL's journal.
        this.run = Acceptance.StartRun(name => name == variable ? value : null);
        Acceptance.Get(this.run, "Journal").Should().BeNull("the scenario's fake cases are not acceptance cases");
    }

    [Given("case {string} begun through {string} with a {string}")]
    public void GivenACaseBegunWithAWorkspace(string name, string beginAction, string workspaceAction)
    {
        this.GivenACaseBegun(name, beginAction);
        workspaceAction.Should().Be("fixture.workspace");
        this.NewWorkspace();
    }

    [Given("case {string} begun through {string}")]
    public void GivenACaseBegun(string name, string beginAction)
    {
        beginAction.Should().Be("case.begin");
        this.caseName = name;
        var begun = Acceptance.Handler(beginAction, Acceptance.FakeRequest(beginAction, string.Empty, this.run!, name))!;
        Acceptance.Call(begun, "Value", "case").Should().Be($"fake/{name}");
    }

    [Then("the workspace is under the run's workspace root")]
    public void ThenTheWorkspaceIsUnderTheRoot()
    {
        this.workspaces.Should().ContainSingle();
        this.AssertUnderWorkspaceRoot(this.workspaces[0]);
        Directory.Exists(this.workspaces[0]).Should().BeTrue();
    }

    [When("{string} runs for case {string}")]
    public void WhenCaseEndRuns(string action, string name)
    {
        action.Should().Be("case.end");
        name.Should().Be(this.caseName);
        this.endCapture = Acceptance.Handler(action, Acceptance.FakeRequest(action, string.Empty, this.run!, name));
    }

    [Then("the {string} capture reports disposed {int} and leaks {string}")]
    public void ThenTheCaseEndCaptureReports(string action, int disposed, string leaks)
    {
        this.endCapture.Should().NotBeNull("{0} returned its capture", action);
        Acceptance.Call(this.endCapture!, "Value", "disposed").Should().Be((long)disposed, "every workspace of the case is one resource on its ResourceStack");
        List<string> expected = leaks == "[]" ? [] : SplitList(leaks).ToList();
        Acceptance.Call(this.endCapture!, "Value", "leaks").Should().BeAssignableTo<IEnumerable>().Which.Cast<object?>().Should().Equal(expected);
    }

    [Then("every workspace of the case no longer exists")]
    public void ThenEveryWorkspaceIsGone()
    {
        this.workspaces.Should().NotBeEmpty();
        this.workspaces.Should().AllSatisfy(path => Directory.Exists(path).Should().BeFalse("case.end deleted {0}", path));
    }

    [Then("the run holds no live case")]
    public void ThenTheRunHoldsNoLiveCase() =>
        ((IDictionary)Acceptance.Get(this.run!, "Cases")!).Count.Should().Be(0);

    // ---------------- Workspace is removed by case.end ----------------

    [When("{string} writes these files into the workspace")]
    public void WhenWriteFilesWrites(string action, DataTable table)
    {
        action.Should().Be("fixture.writeFiles");
        this.files = table.Rows.Select(row => (row["path"], Unescape(row["content"]))).ToList();
        this.files.Should().NotBeEmpty();

        var yaml = new StringBuilder("files:\n");
        foreach (var (path, content) in this.files)
        {
            yaml.Append("  ").Append(Quote(path)).Append(": ").Append(Quote(content)).Append('\n');
        }

        this.writeCapture = this.Step(action, yaml.ToString());
    }

    [Then("the {string} paths are those files under the workspace, in order")]
    public void ThenTheWrittenPathsAreTheFiles(string action)
    {
        action.Should().Be("fixture.writeFiles");
        var paths = Strings(Acceptance.Call(this.writeCapture!, "Value", "paths"));
        paths.Should().Equal(this.files.Select(file => InWorkspace(this.workspaces[^1], file.Path)));
        paths.Should().AllSatisfy(path => File.Exists(path).Should().BeTrue());
    }

    [Then("{string} of each file returns its content byte for byte, UTF-8 without a BOM")]
    public void ThenFsReadReturnsEachFile(string action)
    {
        action.Should().Be("fs.read");
        this.files.Should().Contain(file => file.Content.Contains("\r\n", StringComparison.Ordinal), "one file is authored with CRLF, which must survive");
        this.files.Should().Contain(file => file.Content.Contains('\n') && !file.Content.Contains('\r'), "one file is authored with LF only, which must survive");

        foreach (var (path, content) in this.files)
        {
            var expected = Utf8.GetBytes(content);
            var onDisk = File.ReadAllBytes(InWorkspace(this.workspaces[^1], path));
            onDisk.Should().Equal(expected, "{0} is written as authored, UTF-8 without a BOM", path);
            onDisk.Take(3).Should().NotEqual(new byte[] { 0xEF, 0xBB, 0xBF });

            var read = this.Step(action, $"path: {Quote(path)}");
            Acceptance.Call(read, "Value", "exists").Should().Be(true);
            Acceptance.Call(read, "Text", "content").Should().Be(content);
            Acceptance.Call(read, "Value", "bytes").Should().Be((long)expected.Length);
            Acceptance.Call(read, "Text", "sha256").Should().Be(Sha256(expected));
        }
    }

    // ---------------- Seeded generation is deterministic ----------------

    [Given("these {string} steps")]
    public void GivenTheseGenerateSteps(string action, DataTable table)
    {
        action.Should().Be("fixture.generate");
        this.generateRows = table.Rows
            .Select(row => table.Header.ToDictionary(header => header, header => row[header], StringComparer.Ordinal))
            .ToList();
        this.generateRows.Should().NotBeEmpty().And.AllSatisfy(row => row.Keys.Should().Contain(["seed", "path"]));
    }

    [When("a fresh {string} is created and the steps run into it, twice")]
    public void WhenTheStepsRunTwice(string action)
    {
        action.Should().Be("fixture.workspace");
        this.trees.Add(this.GenerateTree(seed: null));
        this.trees.Add(this.GenerateTree(seed: null));
    }

    [When("both generated trees are hashed with SHA-256")]
    public void WhenBothTreesAreHashed()
    {
        this.trees.Should().HaveCount(2);
        foreach (var tree in this.trees)
        {
            this.Hash(tree);
        }
    }

    [Then("the two workspaces are different directories under the run's workspace root")]
    public void ThenTheTwoWorkspacesDiffer()
    {
        this.trees[0].Workspace.Should().NotBe(this.trees[1].Workspace);
        foreach (var tree in this.trees)
        {
            this.AssertUnderWorkspaceRoot(tree.Workspace);
        }
    }

    [Then("each {string} capture's bytes equals the size of the file it wrote")]
    public void ThenEachCaptureSizeMatches(string action)
    {
        action.Should().Be("fixture.generate");
        foreach (var tree in this.trees)
        {
            foreach (var (row, capture) in this.generateRows.Zip(tree.Captures))
            {
                var path = InWorkspace(tree.Workspace, row["path"]);
                Acceptance.Call(capture, "Text", "path").Should().Be(path);
                Acceptance.Call(capture, "Value", "bytes").Should().Be(new FileInfo(path).Length);
            }
        }
    }

    [Then("each file's SHA-256 is equal in both workspaces and equals its {string} sha256 capture")]
    public void ThenEachFileHashIsEqual(string action)
    {
        action.Should().Be("fs.read");
        var (first, second) = (this.trees[0], this.trees[1]);
        first.FileHashes.Should().NotBeEmpty().And.Equal(second.FileHashes);
        foreach (var tree in this.trees)
        {
            tree.ReadHashes.Should().Equal(tree.FileHashes, "fs.read hashes the same bytes the test reads from {0}", tree.Workspace);
        }
    }

    [Then("the two tree SHA-256 values are equal")]
    public void ThenTheTreeHashesAreEqual() =>
        this.trees[0].TreeHash.Should().NotBeNullOrEmpty().And.Be(this.trees[1].TreeHash);

    [Then("the tree SHA-256 is the committed golden {string}")]
    public void ThenTheTreeHashIsTheGolden(string golden) =>
        this.trees[0].TreeHash.Should().Be(golden, "seed 42 produces the same bytes on every OS and run (HC-8)");

    [Then("the same steps with seed {int} in a third workspace produce a different tree SHA-256")]
    public void ThenAnotherSeedDiffers(int seed)
    {
        var other = this.GenerateTree(seed);
        this.trees.Add(other);
        this.Hash(other);
        other.TreeHash.Should().NotBe(this.trees[0].TreeHash);
        foreach (var (path, hash) in other.FileHashes)
        {
            hash.Should().NotBe(this.trees[0].FileHashes[path], "seed {0} changes {1}", seed, path);
        }
    }

    // ---------------- fs.list is ordinal and separator-stable ----------------

    [When("{string} runs with {string}")]
    public void WhenTheActionRuns(string action, string yaml)
    {
        var capture = this.Step(action, Unescape(yaml));
        switch (action)
        {
            case "fs.list":
                this.listCapture = capture;
                break;
            case "fixture.copy":
                this.copyCapture = capture;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action), action, "Only fs.list and fixture.copy run through this step.");
        }
    }

    [Then("no two sibling folders of those files differ only by case")]
    public void ThenNoSiblingsDifferOnlyByCase()
    {
        var siblings = this.files.Select(file => file.Path.Split('/')[0]).Distinct(StringComparer.Ordinal).ToList();
        siblings.Distinct(StringComparer.OrdinalIgnoreCase).Should().HaveCount(siblings.Count, "the tree must be the same on NTFS and ext4");
        Directory.EnumerateDirectories(this.workspaces[^1]).Should().HaveCount(siblings.Count, "each top-level folder is its own directory on this OS");
    }

    [Then("the {string} entries are exactly {string} with count {int}")]
    public void ThenTheEntriesAre(string action, string expected, int count)
    {
        action.Should().Be("fs.list");
        Entries(this.listCapture!).Should().Equal(SplitList(expected));
        Acceptance.Call(this.listCapture!, "Value", "count").Should().Be((long)count);
    }

    [Then("every {string} entry separates folders with {string} and holds no backslash")]
    public void ThenEveryEntryUsesSlash(string action, string separator)
    {
        action.Should().Be("fs.list");
        Entries(this.listCapture!).Should().AllSatisfy(entry =>
        {
            entry.Should().Contain(separator);
            entry.Should().NotContain("\\");
        });
    }

    [Then("the entries are in ordinal order, while a case-insensitive sort of them puts {string} last")]
    public void ThenTheEntriesAreOrdinal(string last)
    {
        var entries = Entries(this.listCapture!);
        entries.Should().BeInAscendingOrder(StringComparer.Ordinal);
        entries.Order(StringComparer.OrdinalIgnoreCase).Last().Should().Be(last);
        entries.Should().NotEqual(entries.Order(StringComparer.OrdinalIgnoreCase), "the list is ordinal, not case-insensitive");
    }

    [Then("{string} with {string} returns exactly {string}")]
    public void ThenFsListReturns(string action, string yaml, string expected)
    {
        action.Should().Be("fs.list");
        var capture = this.Step(action, Unescape(yaml));
        var entries = SplitList(expected);
        Entries(capture).Should().Equal(entries);
        Acceptance.Call(capture, "Value", "count").Should().Be((long)entries.Count);
    }

    // ---------------- Corpus copy reads the embedded corpus ----------------

    [Given("an AcceptanceRun whose repository root is a decoy folder holding {string} and {string} with other bytes, each file held open with FileShare.None")]
    public void GivenARunOverADecoyRepository(string dir, string archive)
    {
        this.corpusDir = dir;
        this.embedded = EmbeddedCorpus.ReadArchive(Acceptance.BindingAssembly, EmbeddedCorpus.CasesResource);
        var entries = this.CorpusEntries();
        entries.Should().NotBeEmpty("the embedded corpus holds the directory {0}", dir);

        var decoy = new TempDirFixture();
        this.disposables.Add(decoy);
        var planted = entries.Select(entry => (Relative: $"{dir}/{entry.Key}", Bytes: Utf8.GetBytes($"decoy {dir}/{entry.Key}\n")))
            .Append((Relative: archive, Bytes: Utf8.GetBytes("decoy: not a gzip archive\n")));
        foreach (var (relative, bytes) in planted)
        {
            if (relative != archive)
            {
                bytes.Should().NotEqual(this.embedded[relative], "the decoy of {0} differs from the embedded entry", relative);
            }

            var path = decoy.WriteFile(relative, string.Empty);
            File.WriteAllBytes(path, bytes);

            // Held exclusively for the whole scenario, so any open of a decoy - by the driver or anyone else - throws.
            var handle = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            this.disposables.Add(handle);
            this.decoys.Add((path, bytes, handle));
        }

        var fsRoot = Environment.GetEnvironmentVariable(Acceptance.FsRootVariable)?.Trim();
        this.run = Acceptance.New(
            "OpaNet.Acceptance.Hosting.AcceptanceRun",
            decoy.Path,
            Path.Combine(decoy.Path, "packages"),
            string.IsNullOrEmpty(fsRoot) ? null : Path.GetFullPath(fsRoot, RepoRoot));
        Acceptance.Get(this.run, "RepoRoot").Should().Be(decoy.Path);
    }

    [Then("the {string} path is {string} under the workspace")]
    public void ThenTheCopyPathIs(string action, string relative)
    {
        action.Should().Be("fixture.copy");
        Acceptance.Call(this.copyCapture!, "Text", "path").Should().Be(InWorkspace(this.workspaces[^1], relative));
    }

    [Then("the {string} files are exactly the {string} entries of EmbeddedCorpus.ReadArchive over the OpaNet.Acceptance assembly, relative and in ordinal order")]
    public void ThenTheCopiedFilesAreTheEntries(string action, string prefix)
    {
        action.Should().Be("fixture.copy");
        prefix.Should().Be(this.corpusDir + "/");
        var copied = Strings(Acceptance.Call(this.copyCapture!, "Value", "files"));
        copied.Should().Equal(this.CorpusEntries().Select(entry => entry.Key));
        copied.Should().BeInAscendingOrder(StringComparer.Ordinal);
    }

    [Then("each copied file's bytes equal its EmbeddedCorpus.ReadArchive entry")]
    public void ThenEachCopiedFileMatches()
    {
        var destination = (string)Acceptance.Call(this.copyCapture!, "Text", "path")!;
        foreach (var (relative, bytes) in this.CorpusEntries())
        {
            File.ReadAllBytes(InWorkspace(destination, relative)).Should().Equal(bytes, relative);
        }

        Directory.EnumerateFiles(destination, "*", SearchOption.AllDirectories).Should().HaveCount(this.CorpusEntries().Count, "nothing else is copied");
    }

    [Then("those entries equal the {string} corpus this test assembly embeds")]
    public void ThenTheEntriesEqualThisAssemblysCorpus(string archive)
    {
        var mine = EmbeddedCorpus.Load(typeof(FixtureAndFileSystemDriversSteps).Assembly);
        var prefix = this.corpusDir + "/";
        var entries = this.CorpusEntries();
        mine.Keys.Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).Select(key => key[prefix.Length..])
            .Should().Equal(entries.Select(entry => entry.Key));
        foreach (var (relative, bytes) in entries)
        {
            mine[prefix + relative].Should().Equal(bytes, relative);
        }

        var committed = File.ReadAllBytes(Path.Combine([RepoRoot, .. archive.Split('/')]));
        EmbeddedCorpus.ReadBytes(Acceptance.BindingAssembly, EmbeddedCorpus.CasesResource).Should().Equal(committed, "OpaNet.Acceptance embeds the committed {0}", archive);
    }

    [Then("{string} of the single entry {string} copies exactly that entry's bytes")]
    public void ThenASingleEntryCopies(string action, string from)
    {
        action.Should().Be("fixture.copy");
        var (relative, bytes) = this.CorpusEntries().First();
        var source = from.Replace("<first file>", relative, StringComparison.Ordinal);
        var name = Path.GetFileName(relative);

        var capture = this.Step(action, $"from: {Quote(source)}");

        Acceptance.Call(capture, "Text", "path").Should().Be(InWorkspace(this.workspaces[^1], name));
        Strings(Acceptance.Call(capture, "Value", "files")).Should().Equal(name);
        File.ReadAllBytes(InWorkspace(this.workspaces[^1], name)).Should().Equal(bytes);
    }

    [Then("no repository file was opened: every decoy file is unchanged and none of its bytes reached the workspace")]
    public void ThenNoRepositoryFileWasOpened()
    {
        this.decoys.Should().NotBeEmpty();
        var copied = Directory.EnumerateFiles(this.workspaces[^1], "*", SearchOption.AllDirectories).Select(File.ReadAllBytes).ToList();
        copied.Should().NotBeEmpty();
        foreach (var (path, bytes, handle) in this.decoys)
        {
            // Read back through the scenario's own exclusive handle; nobody else could have opened the file.
            handle.Position = 0;
            using var buffer = new MemoryStream();
            handle.CopyTo(buffer);
            buffer.ToArray().Should().Equal(bytes, "{0} is unchanged", path);
            copied.Any(file => file.SequenceEqual(bytes)).Should().BeFalse("no byte of {0} reached the workspace", path);

            var open = () => File.ReadAllBytes(path);
            open.Should().Throw<IOException>("{0} is still held with FileShare.None, so the driver could not have read it", path);
        }
    }

    // ---------------- helpers ----------------

    private static string RepoRoot { get; } = FindRepoRoot();

    private static string InWorkspace(string workspace, string relative) =>
        Path.Combine([workspace, .. relative.Split('/')]);

    private static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static IReadOnlyList<string> SplitList(string names) =>
        names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static List<string> Strings(object? list) =>
        list.Should().BeAssignableTo<IEnumerable>().Which.Cast<object?>().Select(item => item.Should().BeOfType<string>().Which).ToList();

    private static List<string> Entries(object capture) => Strings(Acceptance.Call(capture, "Value", "entries"));

    /// <summary>Turns the <c>\r</c>, <c>\n</c> and <c>\t</c> escapes of a feature-file string into the characters.</summary>
    private static string Unescape(string text) =>
        text.Replace("\\r", "\r", StringComparison.Ordinal).Replace("\\n", "\n", StringComparison.Ordinal).Replace("\\t", "\t", StringComparison.Ordinal);

    /// <summary>A YAML double-quoted scalar holding <paramref name="text"/> exactly.</summary>
    private static string Quote(string text) =>
        "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal).Replace("\t", "\\t", StringComparison.Ordinal) + "\"";

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "OpaNet.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException($"OpaNet.sln was not found above {AppContext.BaseDirectory}.");
    }

    /// <summary>The embedded corpus entries under <see cref="corpusDir"/>, relative to it, in ordinal order.</summary>
    private List<KeyValuePair<string, byte[]>> CorpusEntries()
    {
        var prefix = this.corpusDir + "/";
        return this.embedded
            .Where(entry => entry.Key.StartsWith(prefix, StringComparison.Ordinal))
            .Select(entry => KeyValuePair.Create(entry.Key[prefix.Length..], entry.Value))
            .OrderBy(entry => entry.Key, StringComparer.Ordinal)
            .ToList();
    }

    private void AssertUnderWorkspaceRoot(string workspace)
    {
        var root = Acceptance.Get(this.run!, "FsRoot") as string ?? Path.Combine(Path.GetTempPath(), TempDirFixture.RootDirectoryName);
        workspace.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar, PathComparison)
            .Should().BeTrue("{0} is a TempDirFixture under {1}", workspace, root);
    }

    /// <summary>Runs <paramref name="action"/> through the real handler and checks its capture against the catalog.</summary>
    private object Step(string action, string yaml)
    {
        var capture = Acceptance.Handler(action, Acceptance.FakeRequest(action, yaml, this.run!, this.caseName!))!;
        Acceptance.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "AssertMatches", action, capture);
        return capture;
    }

    private string NewWorkspace()
    {
        var path = (string)Acceptance.Call(this.Step("fixture.workspace", string.Empty), "Text", "path")!;
        Directory.Exists(path).Should().BeTrue();
        this.workspaces.Add(path);

        // Safety net only: if case.end never runs, the scenario still removes the directory.
        this.disposables.Add(new DeleteDirectory(path));
        return path;
    }

    private GeneratedTree GenerateTree(int? seed)
    {
        var workspace = this.NewWorkspace();
        var captures = this.generateRows.Select(row =>
        {
            var yaml = new StringBuilder();
            foreach (var (key, value) in row)
            {
                var cell = key == "seed" && seed is { } given ? given.ToString(System.Globalization.CultureInfo.InvariantCulture) : value;
                yaml.Append(key).Append(": ").Append(long.TryParse(cell, out _) ? cell : Quote(cell)).Append('\n');
            }

            return this.Step("fixture.generate", yaml.ToString());
        }).ToList();
        return new GeneratedTree(workspace, captures);
    }

    /// <summary>Hashes each generated file as the test reads it and as <c>fs.read</c> reports it, then the whole tree.</summary>
    private void Hash(GeneratedTree tree)
    {
        var manifest = new StringBuilder();
        foreach (var relative in this.generateRows.Select(row => row["path"]).Order(StringComparer.Ordinal))
        {
            var path = InWorkspace(tree.Workspace, relative);
            var hash = Sha256(File.ReadAllBytes(path));
            tree.FileHashes[relative] = hash;
            tree.ReadHashes[relative] = (string)Acceptance.Call(this.Step("fs.read", $"path: {Quote(path)}"), "Text", "sha256")!;
            manifest.Append(relative).Append('\n').Append(hash).Append('\n');
        }

        tree.TreeHash = Sha256(Encoding.ASCII.GetBytes(manifest.ToString()));
    }

    /// <summary>One workspace of generated files, its captures and its hashes.</summary>
    private sealed class GeneratedTree(string workspace, List<object> captures)
    {
        public string Workspace { get; } = workspace;

        public List<object> Captures { get; } = captures;

        public SortedDictionary<string, string> FileHashes { get; } = new(StringComparer.Ordinal);

        public SortedDictionary<string, string> ReadHashes { get; } = new(StringComparer.Ordinal);

        public string? TreeHash { get; set; }
    }

    /// <summary>Deletes a directory on dispose when it still exists.</summary>
    private sealed class DeleteDirectory(string path) : IDisposable
    {
        public void Dispose()
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
    }

    /// <summary>
    /// Late-bound access to the acceptance binding, the Bdd.Suite runtime and the harness unit-test helpers, loaded once
    /// per test run from <c>OpaNet.Acceptance.UnitTest</c>'s output folder (built by this project's build-order reference
    /// in the same configuration). Reflection exceptions are unwrapped so the binding's own exception surfaces unchanged.
    /// </summary>
    private static class Acceptance
    {
        public const string HostAssemblyName = "OpaNet.Acceptance.UnitTest";

        private static readonly Dictionary<string, string> Handlers = new(StringComparer.Ordinal)
        {
            ["case.begin"] = "CaseBegin",
            ["case.end"] = "CaseEnd",
            ["fixture.workspace"] = "FixtureWorkspace",
            ["fixture.writeFiles"] = "FixtureWriteFiles",
            ["fixture.copy"] = "FixtureCopy",
            ["fixture.generate"] = "FixtureGenerate",
            ["fs.read"] = "FileSystemRead",
            ["fs.list"] = "FileSystemList",
        };

        private static readonly Lazy<string> HostPath = new(FindHostPath);
        private static readonly Lazy<BindingLoadContext> LoadContext = new(() => new BindingLoadContext(HostPath.Value));
        private static readonly Lazy<IReadOnlyList<Assembly>> Assemblies = new(Load);

        /// <summary>The name of the variable that roots case workspaces (<c>AcceptanceRun.FsRootVariable</c>).</summary>
        public static string FsRootVariable => (string)Constant("OpaNet.Acceptance.Hosting.AcceptanceRun", "FsRootVariable")!;

        /// <summary>The <c>OpaNet.Acceptance</c> assembly the handlers run from, which embeds the corpus they copy.</summary>
        public static Assembly BindingAssembly => Assemblies.Value.Single(assembly => assembly.GetName().Name == "OpaNet.Acceptance");

        public static Type Type(string fullName) =>
            Assemblies.Value.Select(assembly => assembly.GetType(fullName)).FirstOrDefault(type => type is not null)
            ?? throw new InvalidOperationException($"{fullName} is not in {string.Join(", ", Assemblies.Value.Select(a => a.GetName().Name))}.");

        public static object New(string typeName, params object?[] args)
        {
            var type = Type(typeName);
            var constructor = Resolve(type.GetConstructors(), args, typeName);
            return Unwrap(() => constructor.Invoke(Complete(constructor, args)))!;
        }

        public static object? Get(object target, string name) =>
            (target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)
                ?? throw new InvalidOperationException($"{target.GetType().FullName} has no public property {name}.")).GetValue(target);

        public static object? Constant(string typeName, string name) =>
            Type(typeName).GetField(name, BindingFlags.Public | BindingFlags.Static)?.GetValue(null)
            ?? throw new InvalidOperationException($"{typeName}.{name} is not a public constant.");

        public static object? Call(object target, string name, params object?[] args)
        {
            var method = Resolve(target.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.Name == name), args, name);
            return Unwrap(() => method.Invoke(target, Complete(method, args)));
        }

        public static object? CallStatic(string typeName, string name, params object?[] args)
        {
            var method = Resolve(Type(typeName).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == name), args, $"{typeName}.{name}");
            return Unwrap(() => method.Invoke(null, Complete(method, args)));
        }

        /// <summary>An <c>ActionRequest</c> built by the harness's own <c>FakeActionRequest</c> from a step written as YAML.</summary>
        public static object FakeRequest(string action, string yaml, object run, string caseName) =>
            CallStatic("OpaNet.Acceptance.UnitTest.FakeActionRequest", "For", action, yaml, run, caseName)!;

        /// <summary>Starts an <c>AcceptanceRun</c> the way <c>OpaNetExtension.Start</c> does, with a scenario-owned environment.</summary>
        public static object StartRun(Func<string, string?> environment) =>
            CallStatic("OpaNet.Acceptance.Hosting.AcceptanceRun", "Start", new Dictionary<string, string>(StringComparer.Ordinal), environment, RepoRoot)!;

        /// <summary>Runs the opanet handler registered for <paramref name="action"/>, which must be implemented.</summary>
        public static object? Handler(string action, object request)
        {
            Handlers.Should().ContainKey(action, "the scenarios drive only Stage 2.2's handlers and case.begin / case.end");
            ((IEnumerable<string>)Type("OpaNet.Acceptance.OpaNetActions").GetProperty("Implemented")!.GetValue(null)!)
                .Should().Contain(action, "{0} is implemented, not a stub", action);
            return CallStatic("OpaNet.Acceptance.OpaNetActions", Handlers[action], request);
        }

        private static T Resolve<T>(IEnumerable<T> candidates, object?[] args, string what)
            where T : MethodBase =>
            candidates.FirstOrDefault(candidate =>
            {
                var parameters = candidate.GetParameters();
                return parameters.Length >= args.Length &&
                    parameters.Skip(args.Length).All(p => p.HasDefaultValue) &&
                    parameters.Zip(args).All(pair => pair.Second is null
                        ? !pair.First.ParameterType.IsValueType || Nullable.GetUnderlyingType(pair.First.ParameterType) is not null
                        : pair.First.ParameterType.IsInstanceOfType(pair.Second));
            }) ?? throw new MissingMethodException($"No overload of {what} takes ({string.Join(", ", args.Select(a => a?.GetType().Name ?? "null"))}).");

        private static object?[] Complete(MethodBase method, object?[] args) =>
            [.. args, .. method.GetParameters().Skip(args.Length).Select(p => p.DefaultValue)];

        private static object? Unwrap(Func<object?> invoke)
        {
            try
            {
                return invoke();
            }
            catch (TargetInvocationException exception) when (exception.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
                throw;
            }
        }

        private static IReadOnlyList<Assembly> Load()
        {
            var context = LoadContext.Value;
            return
            [
                context.LoadFromAssemblyPath(HostPath.Value),
                context.LoadFromAssemblyName(new AssemblyName("OpaNet.Acceptance")),
                context.LoadFromAssemblyName(new AssemblyName("Bdd.Suite")),
            ];
        }

        private static string FindHostPath()
        {
            var configuration = typeof(FixtureAndFileSystemDriversSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
                ?? throw new InvalidOperationException("The test assembly records no build configuration.");
            var targetFramework = new DirectoryInfo(AppContext.BaseDirectory).Name;
            var path = Path.Combine(RepoRoot, "tests", "bdd", "bindings", "dotnet", HostAssemblyName, "bin", configuration, targetFramework, $"{HostAssemblyName}.dll");
            File.Exists(path).Should().BeTrue("{0} is built in {1} before the E2E tests run", HostAssemblyName, configuration);
            return path;
        }

        /// <summary>Resolves the harness's dependencies (Bdd.Suite, YamlDotNet 16, JsonSchema.Net 7, NodaTime, MSTest) from its deps.json.</summary>
        private sealed class BindingLoadContext(string mainAssemblyPath) : AssemblyLoadContext("OpaNet.Acceptance.FixtureDrivers")
        {
            private readonly AssemblyDependencyResolver resolver = new(mainAssemblyPath);

            protected override Assembly? Load(AssemblyName assemblyName)
            {
                var path = this.resolver.ResolveAssemblyToPath(assemblyName);
                return path is null ? null : this.LoadFromAssemblyPath(path);
            }
        }
    }
}
