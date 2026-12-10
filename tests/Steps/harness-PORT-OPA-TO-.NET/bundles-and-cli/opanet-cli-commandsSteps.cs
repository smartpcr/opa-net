// -----------------------------------------------------------------------
// <copyright file="opanet-cli-commandsSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.bundles_and_cli;

using System.Text;
using System.Text.Json;
using FluentAssertions;
using OpaNet.Rego;
using OpaNet.Rego.Cli;
using OpaNet.Rego.Syntax;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>opanet-cli-commands.feature</c> (Stage 5.2). Every command goes through
/// <see cref="CliApp.Run(string[], IConsole, IFileSystemView)"/> with a <see cref="StringConsole"/>: the A12a / usage / --fail scenarios over an
/// <see cref="InMemoryFileSystemView"/>, the A12b scenarios over a <see cref="PhysicalFileSystemView"/> rooted at a
/// real <see cref="TempDirFixture"/> directory (service:local-fs).
/// </summary>
[Binding]
public sealed class OpanetCliCommandsSteps : IDisposable
{
    /// <summary>Compose-path root of the dedicated tmpfs; unset on the gate.</summary>
    public const string FsRootVariable = "OPANET_E2E_FS_ROOT";

    private static readonly Lazy<GoldenSet> CliGoldens = new(() => GoldenSet.Load(typeof(OpanetCliCommandsSteps).Assembly, "cli"));

    private readonly Dictionary<string, CliRun> namedRuns = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> originals = new(StringComparer.Ordinal);

    private IFileSystemView? view;
    private TempDirFixture? temp;
    private CliRun? last;
    private byte[]? firstRunOutput;

    /// <inheritdoc/>
    public void Dispose() => this.temp?.Dispose();

    [Given(@"^an opanet in-memory file view seeded with the committed CLI golden inputs ""([^""]+)"" and ""([^""]+)""$")]
    public void GivenGoldenInputs(string policy, string input)
    {
        var inputs = CliGoldens.Value.Inputs;
        inputs.Should().ContainKeys(policy, input);
        this.view = new InMemoryFileSystemView(
            new[] { policy, input }.Select(p => KeyValuePair.Create(p, Encoding.UTF8.GetString(inputs[p]))));
    }

    [Given(@"^the committed CLI goldens are not stale$")]
    public void GivenGoldensNotStale() => CliGoldens.Value.AssertNotStale();

    [Given(@"^an opanet in-memory file view with these files:$")]
    public void GivenInMemoryFiles(DataTable table) => this.view = new InMemoryFileSystemView(ReadFiles(table));

    [Given(@"^an opanet TempDirFixture working directory$")]
    public void GivenTempDir()
    {
        this.temp = new TempDirFixture();
        Directory.Exists(this.temp.Path).Should().BeTrue();

        // Compose path: TMPDIR points at the dedicated tmpfs, so the fixture must really live there.
        var fsRoot = Environment.GetEnvironmentVariable(FsRootVariable);
        if (!string.IsNullOrEmpty(fsRoot))
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(fsRoot)) + Path.DirectorySeparatorChar;
            Path.GetFullPath(this.temp.Path).Should().StartWith(root, $"{FsRootVariable} is set, so TempDirFixture must use it");
        }

        this.view = new PhysicalFileSystemView(this.temp.Path);
    }

    [Given(@"^the file ""([^""]+)"" in the opanet working directory holds:$")]
    public void GivenFileHolds(string path, string content)
    {
        var text = content.ReplaceLineEndings("\n") + "\n";
        this.originals[path] = text;
        this.Temp.WriteFile(path, text);
    }

    [Given(@"^the opanet working directory holds these files:$")]
    public void GivenWorkingDirectoryFiles(DataTable table)
    {
        foreach (var (path, content) in ReadFiles(table))
        {
            this.Temp.WriteFile(path, content);
        }
    }

    [When(@"^opanet runs ""([^""]*)""$")]
    public void WhenOpanetRunsInMemory(string commandLine)
    {
        this.View.Should().BeOfType<InMemoryFileSystemView>("this step drives the in-memory file view");
        this.last = Run(commandLine, this.View);
    }

    [When(@"^opanet runs ""([^""]*)"" with PhysicalFileSystemView$")]
    public void WhenOpanetRunsOnDisk(string commandLine)
    {
        this.View.Should().BeOfType<PhysicalFileSystemView>("this step drives the real file system");
        this.last = Run(commandLine, this.View);
        if (commandLine.StartsWith("fmt -w ", StringComparison.Ordinal))
        {
            this.firstRunOutput = File.ReadAllBytes(this.Temp.Combine(commandLine["fmt -w ".Length..]));
        }
    }

    [When(@"^opanet runs ""([^""]*)"" with PhysicalFileSystemView again$")]
    public void WhenOpanetRunsOnDiskAgain(string commandLine)
    {
        this.firstRunOutput.Should().NotBeNull("the command must have run once already");
        this.last = Run(commandLine, this.View);
    }

    [When(@"^opanet runs ""([^""]*)"" with PhysicalFileSystemView as ""([^""]+)""$")]
    public void WhenOpanetRunsOnDiskAs(string commandLine, string name)
    {
        this.View.Should().BeOfType<PhysicalFileSystemView>();
        this.namedRuns[name] = this.last = Run(commandLine, this.View);
    }

    [Then(@"^the opanet exit code is (\d+)$")]
    public void ThenExitCode(int exit) => this.Last.Exit.Should().Be(exit, "stdout: {0}\nstderr: {1}", this.Last.StdOut, this.Last.StdErr);

    [Then(@"^the opanet stdout equals the committed CLI golden ""([^""]+)""$")]
    public void ThenStdOutEqualsGolden(string golden)
    {
        CliGoldens.Value.Goldens.Should().ContainKey(golden);
        this.Last.StdOut.Should().Be(Encoding.UTF8.GetString(CliGoldens.Value.Goldens[golden]));
    }

    [Then(@"^the opanet stderr is empty$")]
    public void ThenStdErrEmpty() => this.Last.StdErr.Should().BeEmpty();

    [Then(@"^the opanet stdout is empty$")]
    public void ThenStdOutEmpty() => this.Last.StdOut.Should().BeEmpty();

    [Then(@"^the opanet stderr names ""([^""]+)""$")]
    public void ThenStdErrNames(string code) => this.Last.StdErr.Should().Contain(code);

    [Then(@"^the opanet stderr does not name ""([^""]+)""$")]
    public void ThenStdErrDoesNotName(string code) => this.Last.StdErr.Should().NotContain(code);

    [Then(@"^the opanet stdout is a JSON eval result that is (undefined|true|false)$")]
    public void ThenStdOutShape(string shape) => AssertShape(this.Last, shape);

    [Then(@"^the file ""([^""]+)"" on disk equals the formatter output of its original text$")]
    public void ThenFileIsFormatted(string path)
    {
        var original = this.originals[path];
        var expected = Formatter.Format(Parser.Instance.Parse(SourceText.From(original, path), new ParserOptions(RegoVersion.V2)));
        File.ReadAllText(this.Temp.Combine(path)).Should().Be(expected);
    }

    [Then(@"^the file ""([^""]+)"" on disk differs from its original text$")]
    public void ThenFileChanged(string path) => File.ReadAllText(this.Temp.Combine(path)).Should().NotBe(this.originals[path]);

    [Then(@"^the file ""([^""]+)"" on disk is byte-identical to the first run's output$")]
    public void ThenFileByteIdentical(string path) => File.ReadAllBytes(this.Temp.Combine(path)).Should().Equal(this.firstRunOutput);

    [Then(@"^the file ""([^""]+)"" exists on disk and starts with the gzip magic bytes$")]
    public void ThenArchiveExists(string path)
    {
        var full = this.Temp.Combine(path);
        File.Exists(full).Should().BeTrue($"build must write {path} to disk");
        File.ReadAllBytes(full).Take(2).Should().Equal((byte)0x1f, (byte)0x8b);
    }

    [Then(@"^the ""([^""]+)"" and ""([^""]+)"" opanet runs both exit 0 with identical stdout$")]
    public void ThenRunsAgree(string first, string second)
    {
        var a = this.namedRuns[first];
        var b = this.namedRuns[second];
        a.Exit.Should().Be(ExitCodes.Ok, a.StdErr);
        b.Exit.Should().Be(ExitCodes.Ok, b.StdErr);
        a.StdOut.Should().NotBeEmpty().And.Be(b.StdOut);
    }

    [Then(@"^the ""([^""]+)"" opanet run's stdout is a JSON eval result that is (undefined|true|false)$")]
    public void ThenNamedRunShape(string name, string shape) => AssertShape(this.namedRuns[name], shape);

    [Then(@"^disposing the opanet TempDirFixture deletes its directory$")]
    public void ThenDisposeDeletes()
    {
        var path = this.Temp.Path;
        this.temp!.Dispose();
        Directory.Exists(path).Should().BeFalse();
    }

    private IFileSystemView View => this.view ?? throw new InvalidOperationException("No file view has been set up.");

    private TempDirFixture Temp => this.temp ?? throw new InvalidOperationException("No TempDirFixture has been created.");

    private CliRun Last => this.last ?? throw new InvalidOperationException("opanet has not run.");

    private static CliRun Run(string commandLine, IFileSystemView files)
    {
        var console = new StringConsole();
        var exit = CliApp.Run(commandLine.Split(' ', StringSplitOptions.RemoveEmptyEntries), console, files);
        return new CliRun(exit, console.StdOut, console.StdErr);
    }

    private static void AssertShape(CliRun run, string shape)
    {
        using var doc = JsonDocument.Parse(run.StdOut);
        var hasResult = doc.RootElement.TryGetProperty("result", out var result);
        if (shape == "undefined")
        {
            hasResult.Should().BeFalse($"an undefined query prints {{}}, got {run.StdOut}");
            return;
        }

        hasResult.Should().BeTrue($"a defined query prints a result, got {run.StdOut}");
        result.GetArrayLength().Should().Be(1);
        result[0].GetProperty("expressions")[0].GetProperty("value").GetBoolean().Should().Be(bool.Parse(shape));
    }

    private static List<KeyValuePair<string, string>> ReadFiles(DataTable table) =>
        table.Rows.Select(r => KeyValuePair.Create(r["path"], r["content"].Replace("\\n", "\n", StringComparison.Ordinal))).ToList();

    private sealed record CliRun(int Exit, string StdOut, string StdErr);
}
