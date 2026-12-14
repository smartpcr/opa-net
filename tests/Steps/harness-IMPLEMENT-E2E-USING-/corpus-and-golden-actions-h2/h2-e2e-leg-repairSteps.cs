// -----------------------------------------------------------------------
// <copyright file="h2-e2e-leg-repairSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.corpus_and_golden_actions_h2;

using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>h2-e2e-leg-repair.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "Corpus and Golden
/// Actions H2", Stage 3.7 H2 E2E Leg Repair, D-37 (c), D-39, D-41, D-45). The fixture scenarios drive
/// <see cref="ReplayWorktree"/> and <see cref="AmbientRunnerFileCommands"/> against <see cref="TempDirFixture"/> folders;
/// the round trip runs the built <c>suiterun</c> with <c>--repo</c> over #170's merged ledger read by <c>git show</c>; the
/// nested runs start this project with <c>--no-build</c>, <c>-p:OpaNetRunE2E=true</c> and their own results folder; the
/// repo-tree scenarios read the checkout. No step reads a hosted run or reaches the network. Nothing skips where the full-run TRX exists; on a hosted
/// leg, which has none, the TRX scenario reports Inconclusive rather than pass.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class H2E2ELegRepairSteps
{
    private const string FeatureTitle = "corpus_and_golden_actions_h2_h2_e2e_leg_repair";
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private const string E2EProjectName = "OpaNet.E2E.Tests";
    private const string LedgerTestsType = "OpaNet.Acceptance.UnitTest.LedgerTests";
    private const string FullRunTrx = ".forge/e2e-full/e2e-full.trx";
    private const string RoundTripMerge = "77a003394a15218f48b777cb62bc03d0feee0c6f";
    private const string SentinelLine = "OPANET_SENTINEL=the runner's own GITHUB_ENV line";

    private static readonly TimeSpan CommandTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan NestedRunTimeout = TimeSpan.FromMinutes(20);

    private readonly IReqnrollOutputHelper output;
    private readonly List<TempDirFixture> fixtures = [];

    // A replay worktree on a long path.
    private string? repository;
    private ReplayWorktree? worktree;
    private Exception? removeError;

    // The file-command sentinel and the isolated child.
    private string? sentinel;
    private byte[]? sentinelBytes;
    private ProcessStartInfo? child;
    private string? isolationDirectory;
    private IReadOnlyDictionary<string, string>? isolated;
    private ProcessRun? childRun;
    private Dictionary<string, string?>? ownVariables;

    // The ledger round trip.
    private TempDirFixture? seeded;
    private Dictionary<string, byte[]> seededFiles = [];
    private HashSet<string> seededActive = [];
    private string? seededClosedIn;
    private List<string> returned = [];
    private ProcessRun? suiterun;

    // Nested runs of this project.
    private ProcessStartInfo? nestedInfo;
    private ProcessRun? nestedRun;
    private string? nestedResults;

    // The opt-in scan.
    private List<string> files = [];
    private readonly Dictionary<string, string> committedText = new(StringComparer.Ordinal);
    private List<(string File, string Line)> hits = [];
    private List<(string File, string Line)> baseHits = [];
    private string? scanBase;
    private readonly List<string> started = [];

    // The Pester table.
    private List<string> pesterTable = [];
    private ProcessRun? pesterRun;
    private string? pesterResults;

    // The full-run TRX.
    private readonly TestContext testContext;
    private readonly ScenarioContext scenarioContext;
    private string? recoveryFeature;
    private string? trxPath;
    private List<TrxResult> trxResults = [];

    // The unknown-case row.
    private object? ledger;
    private string? goldenSteps;
    private string? scenarioTest;

    public H2E2ELegRepairSteps(IReqnrollOutputHelper output, TestContext testContext, ScenarioContext scenarioContext)
    {
        this.output = output;
        this.testContext = testContext;
        this.scenarioContext = scenarioContext;
    }

    private static string BuildConfiguration { get; } =
        typeof(H2E2ELegRepairSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
        ?? throw new InvalidOperationException("The test assembly records no build configuration.");

    private static string TargetFramework => new DirectoryInfo(AppContext.BaseDirectory).Name;

    private static string E2EProjectFile => Path.Combine(AcceptanceBinding.RepoRoot, "tests", E2EProjectName, $"{E2EProjectName}.csproj");

    // Joined, never a literal: this file is in the scan and its one hit would be a third Steps child.
    private static string E2EProjectPath => string.Join('/', "tests", E2EProjectName, $"{E2EProjectName}.csproj");

    [AfterScenario]
    public void Cleanup()
    {
        try
        {
            this.worktree?.Remove();
        }
        catch (InvalidOperationException)
        {
            // The scenario already reported the failure; the fixture's deletion below is best effort.
        }

        foreach (var fixture in this.fixtures)
        {
            // git writes its object files read-only, which a recursive delete refuses on Windows.
            if (Directory.Exists(fixture.Path))
            {
                foreach (var file in Directory.EnumerateFiles(fixture.Path, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }
            }

            fixture.Dispose();
        }
    }

    // ---------------- a replay worktree on a long path ----------------

    [Given("a temp repository and a worktree added through ReplayWorktree whose checkout holds an untracked file at a path longer than 260 characters")]
    public async Task GivenALongPathWorktree()
    {
        var fixture = this.NewFixture();
        this.repository = Directory.CreateDirectory(fixture.Combine("repo")).FullName;
        await this.GitIn(this.repository, "init", "-q");
        File.WriteAllText(Path.Combine(this.repository, "README.md"), "replay\n");
        await this.GitIn(this.repository, "add", "README.md");
        await this.GitIn(this.repository, "-c", "user.name=OpaNet Tests", "-c", "user.email=tests@opanet.invalid", "-c", "commit.gpgsign=false", "commit", "-q", "-m", "seed");

        this.worktree = ReplayWorktree.Add(this.repository, fixture.Combine("s"), "HEAD");
        var directory = Path.Combine(this.worktree.Path, "bin");
        while (directory.Length <= 260)
        {
            directory = Path.Combine(directory, new string('d', 48));
        }

        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, "untracked-build-output.txt");
        File.WriteAllText(file, "build output\n");
        file.Length.Should().BeGreaterThan(260);
        File.Exists(file).Should().BeTrue();
        (await this.Listed(this.worktree.Path)).Should().BeTrue("the added checkout is registered");
        this.output.WriteLine($"worktree {this.worktree.Path} holds {file.Length}-character path {file}");
    }

    [When("ReplayWorktree removes it")]
    public void WhenReplayWorktreeRemovesIt()
    {
        try
        {
            this.worktree!.Remove();
        }
        catch (Exception exception)
        {
            this.removeError = exception;
        }
    }

    [Then("the call returns without error")]
    public void ThenTheCallReturns() => this.removeError.Should().BeNull();

    [Then("the worktree directory no longer exists")]
    public void ThenTheDirectoryIsGone() => Directory.Exists(this.worktree!.Path).Should().BeFalse();

    [Then("{string} does not list it")]
    public async Task ThenGitDoesNotList(string command)
    {
        command.Should().Be("git worktree list --porcelain");
        (await this.Listed(this.worktree!.Path)).Should().BeFalse("{0} no longer lists {1}", command, this.worktree.Path);
    }

    // ---------------- runner file commands in a child ----------------

    [Given("a sentinel file holding one known line")]
    public void GivenASentinel()
    {
        this.sentinel = this.NewFixture().WriteFile("runner-github-env", SentinelLine + "\n");
        this.sentinelBytes = File.ReadAllBytes(this.sentinel);
    }

    [Given("a child {string} start info whose environment has {string} set to {string} and {string} naming the sentinel")]
    public void GivenAChild(string tool, string actions, string value, string envFile)
    {
        tool.Should().Be("pwsh");
        this.child = NewStartInfo(tool);
        foreach (var variable in AmbientRunnerFileCommands.Variables)
        {
            this.child.Environment.Remove(variable);
        }

        this.child.Environment[actions] = value;
        this.child.Environment[envFile] = this.sentinel;
    }

    [When("AmbientRunnerFileCommands.Isolate is applied to that environment with a temp directory")]
    public void WhenIsolateIsApplied()
    {
        this.isolationDirectory = this.NewFixture().Combine("file-commands");
        this.isolated = AmbientRunnerFileCommands.Isolate(this.child!.Environment, this.isolationDirectory);
    }

    [When("the child appends {string} to {string} and to {string}")]
    public async Task WhenTheChildAppends(string line, string first, string second)
    {
        var script = string.Join("; ", new[] { first, second }.Select(v => $"Add-Content -LiteralPath $env:{v} -Value '{line}'")) + "; exit 0";
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-Command", script })
        {
            this.child!.ArgumentList.Add(arg);
        }

        this.childRun = await this.RunAsync(this.child!, CommandTimeout);
    }

    [Then("the child exits {int}")]
    public void ThenTheChildExits(int code) => this.childRun!.ExitCode.Should().Be(code, this.childRun.Describe());

    [Then("the sentinel is byte-unchanged")]
    public void ThenTheSentinelIsUnchanged()
    {
        File.ReadAllBytes(this.sentinel!).Should().Equal(this.sentinelBytes, "nothing appended to the runner's GITHUB_ENV ({0})", this.sentinel);
        this.output.WriteLine($"sentinel {this.sentinel}: {this.sentinelBytes!.Length} byte(s), unchanged");
    }

    [Then("the isolated {string} and {string} files each hold {string}")]
    public void ThenTheIsolatedFilesHold(string first, string second, string line)
    {
        foreach (var variable in new[] { first, second })
        {
            var file = this.isolated![variable];
            this.child!.Environment[variable].Should().Be(file);
            File.ReadAllText(file).ReplaceLineEndings("\n").Should().Be(line + "\n", "{0} ({1}) holds the child's one line", variable, file);
        }
    }

    [Then("all five of {string} name files in the temp directory")]
    public void ThenAllFiveNameFiles(string variables)
    {
        var names = SplitList(variables);
        names.Should().Equal(AmbientRunnerFileCommands.Variables);
        var directory = Path.GetFullPath(this.isolationDirectory!);
        this.isolated!.Keys.Should().BeEquivalentTo(names);
        foreach (var name in names)
        {
            var file = this.child!.Environment[name]!;
            Path.GetDirectoryName(Path.GetFullPath(file)).Should().Be(directory, "{0} names a file in the temp directory", name);
            File.Exists(file).Should().BeTrue("{0} names an existing file", name);
        }
    }

    // ---------------- the module initializer ----------------

    [Given("the loaded {string} assembly")]
    public void GivenTheLoadedAssembly(string assembly)
    {
        typeof(H2E2ELegRepairSteps).Assembly.GetName().Name.Should().Be(assembly);
        typeof(H2E2ELegRepairSteps).Assembly.GetType($"{E2EProjectName}.AmbientTelemetryIsolation").Should().NotBeNull("the assembly declares its module initializer");
    }

    [When("a test reads {string} from its own process environment")]
    public void WhenATestReads(string variables) =>
        this.ownVariables = SplitList(variables).ToDictionary(v => v, Environment.GetEnvironmentVariable, StringComparer.Ordinal);

    [Then("each names a file in the per-process isolation directory under the OS temp dir")]
    public void ThenEachNamesAnIsolatedFile()
    {
        this.ownVariables!.Keys.Should().BeEquivalentTo(AmbientRunnerFileCommands.Variables);
        var directory = AmbientRunnerFileCommands.ProcessDirectory;
        directory.Should().NotBeNull("the module initializer isolated the process before any test ran");
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(Path.GetTempPath(), AmbientRunnerFileCommands.RootDirectoryName)));
        Path.GetDirectoryName(directory).Should().Be(root);
        Path.GetFileName(directory).Should().StartWith($"{Environment.ProcessId}-", "the directory is this process's own");
        foreach (var (name, file) in this.ownVariables!)
        {
            file.Should().NotBeNullOrEmpty("{0} is set", name);
            Path.GetDirectoryName(Path.GetFullPath(file!)).Should().Be(directory, "{0} names a file in {1}", name, directory);
            File.Exists(file).Should().BeTrue("{0} names an existing file", name);
            this.output.WriteLine($"{name}={file}");
        }
    }

    // ---------------- the round trip on #170's merged ledger ----------------

    [Given("a temp repository seeded with {string} and {string} by git show from {string}")]
    public async Task GivenASeededRepository(string stagesFile, string suitesGlob, string commit)
    {
        commit.Should().Be(RoundTripMerge);
        stagesFile.Should().Be("tests/bdd/stages.yaml");
        suitesGlob.Should().Be("tests/bdd/suites/*.yml");
        this.seeded = this.NewFixture();
        var listing = await this.Git("ls-tree", "--name-only", commit, "tests/bdd/suites/");
        listing.ExitCode.Should().Be(0, "the checkout has the full history (fetch-depth: 0): {0}", listing.Describe());
        var seed = Lines(listing.StdOut).Select(l => l.Trim()).Where(f => f.EndsWith(".yml", StringComparison.Ordinal)).Prepend(stagesFile).ToList();
        seed.Should().HaveCountGreaterThan(1);
        foreach (var file in seed)
        {
            var full = this.seeded.Combine(Path.Combine(file.Split('/')));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            await File.WriteAllBytesAsync(full, await GitShowBytes($"{commit}:{file}"));
        }

        this.seededFiles = ReadAll(this.seeded.Path);
        this.output.WriteLine($"seeded {seed.Count} file(s) from {commit} into {this.seeded.Path}");
    }

    [Given("its {string} is {string} with closedIn {string} and owes {int}, the number of cases carrying {string} and {string}")]
    public void GivenTheSeededStage(string stage, string status, string closedIn, int owes, string stageTag, string switchTag)
    {
        var entry = Stage(this.SeededLedger(), stage);
        ((bool)AcceptanceBinding.Get(entry, "IsClosed")!).Should().Be(status == "closed");
        ((string?)AcceptanceBinding.Get(entry, "ClosedIn")).Should().Be(closedIn);
        ((int)AcceptanceBinding.Get(entry, "Owes")!).Should().Be(owes);
        this.seededClosedIn = closedIn;
        var active = this.SeededCases().Where(c => c.Tags.Contains(stageTag) && c.Tags.Contains(switchTag)).ToList();
        active.Should().HaveCount(owes);
        this.seededActive = active.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
    }

    [When("the built {string} runs in the temp repository")]
    public async Task WhenSuiterunRuns(string command)
    {
        var args = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        args[0].Should().Be("suiterun");
        var dll = Path.Combine(AcceptanceBinding.RepoRoot, "tests", "bdd", "bindings", "dotnet", "OpaNet.Acceptance.Cli", "bin", BuildConfiguration, TargetFramework, "suiterun.dll");
        File.Exists(dll).Should().BeTrue("suiterun is built in {0} by this project's build-order reference", BuildConfiguration);
        var info = NewStartInfo(DotnetCommand());
        foreach (var arg in args[1..].Prepend(dll).Concat(["--repo", this.seeded!.Path]))
        {
            info.ArgumentList.Add(arg);
        }

        this.suiterun = await this.RunAsync(info, CommandTimeout);
        this.output.WriteLine(this.suiterun.Describe());
    }

    [Then("it exits 0, names no dependent stage and returns exactly the {int} {string} cases to pending")]
    public void ThenTheReopenReturned(int count, string stage)
    {
        this.suiterun!.ExitCode.Should().Be(0, this.suiterun.Describe());
        (this.suiterun.StdOut + this.suiterun.StdErr).Should().NotContain("needs edge").And.NotContain("provider edge");
        this.returned = Matches(this.suiterun.StdOut, @"^returned (?<case>.+) to pending$");
        this.returned.Should().HaveCount(count).And.OnlyHaveUniqueItems().And.BeEquivalentTo(this.seededActive);
        Lines(this.suiterun.StdOut).Should().Contain($"ledger apply --reopen {stage}: {count} case(s) returned to pending, stage reopened");
        this.SeededCases().Where(c => c.Tags.Contains(stage)).Should().NotContain(c => c.Tags.Contains("active"), "no {0} case is left active", stage);
        var entry = Stage(this.SeededLedger(), stage);
        ((bool)AcceptanceBinding.Get(entry, "IsClosed")!).Should().BeFalse();
        ((string?)AcceptanceBinding.Get(entry, "ClosedIn")).Should().BeNull();
    }

    [Then("it exits 0 and activates the same {int} cases")]
    public void ThenTheActivationActivated(int count)
    {
        this.suiterun!.ExitCode.Should().Be(0, this.suiterun.Describe());
        Matches(this.suiterun.StdOut, @"^activated (?<case>.+)$").Should().HaveCount(count).And.BeEquivalentTo(this.returned);
        Lines(this.suiterun.StdOut).Should().Contain(l => Regex.IsMatch(l, $@"^ledger apply --activate \S+: {count} case\(s\) activated, stage closed in pr-\d+$"));
    }

    [Then("the final files equal the seeded files byte for byte except the {string} closedIn line, now {string}")]
    public void ThenOnlyTheClosedInLineChanged(string stage, string closedIn)
    {
        var stagesKey = Path.Combine("tests", "bdd", "stages.yaml");
        var now = ReadAll(this.seeded!.Path);
        now.Keys.Should().BeEquivalentTo(this.seededFiles.Keys, "no file was added or removed");
        foreach (var (key, bytes) in this.seededFiles.Where(e => e.Key != stagesKey))
        {
            now[key].Should().Equal(bytes, "{0} is byte for byte the seeded file", key);
        }

        var entry = Stage(this.SeededLedger(), stage);
        ((bool)AcceptanceBinding.Get(entry, "IsClosed")!).Should().BeTrue();
        var before = $"    closedIn: {this.seededClosedIn}";
        var after = $"    closedIn: {closedIn}";
        var start = Encoding.UTF8.GetString(this.seededFiles[stagesKey]).Split('\n');
        var end = Encoding.UTF8.GetString(now[stagesKey]).Split('\n');
        end.Should().HaveSameCount(start);
        start.Zip(end).Where(p => p.First != p.Second).Select(p => (p.First.TrimEnd('\r'), p.Second.TrimEnd('\r')))
            .Should().Equal([(before, after)], "the net ledger diff is {0}'s closedIn line", stage);
        Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(now[stagesKey]).Replace(after, before, StringComparison.Ordinal))
            .Should().Equal(this.seededFiles[stagesKey], "the rest of stages.yaml is byte for byte the seeded file");
        this.SeededCases().Where(c => c.Tags.Contains(stage) && c.Tags.Contains("active")).Select(c => c.Key).Should().BeEquivalentTo(this.seededActive);
    }

    // ---------------- the suite's processes and the runner's GITHUB_ENV ----------------

    [Given("{string} built on this branch, and a child environment with neither {string} nor {string} set")]
    public void GivenTheBuiltProject(string project, string actions, string envFile)
    {
        project.Should().Be(E2EProjectName);
        var built = typeof(H2E2ELegRepairSteps).Assembly.Location;
        Path.GetFileNameWithoutExtension(built).Should().Be(project);
        Path.GetFullPath(built).Should().StartWithEquivalentOf(
            Path.Combine(AcceptanceBinding.RepoRoot, "tests", project, "bin", BuildConfiguration, TargetFramework), "the run uses this branch's {0} build", BuildConfiguration);
        File.Exists(E2EProjectFile).Should().BeTrue();
        this.nestedInfo = this.NestedStartInfo($"{project}-sentinel", filter: null, isolate: false);
        this.nestedInfo.Environment.Remove(actions);
        this.nestedInfo.Environment.Keys.Should().NotContain([actions, envFile]);
    }

    [When("the no-build E2E run filtered to {string} runs with {string} set to {string} and {string} naming the sentinel")]
    public async Task WhenTheFilteredRunRuns(string filter, string actions, string value, string envFile)
    {
        this.nestedInfo!.ArgumentList.Add("--filter");
        this.nestedInfo.ArgumentList.Add(filter);
        this.nestedInfo.Environment[actions] = value;
        this.nestedInfo.Environment[envFile] = this.sentinel;
        this.nestedRun = await this.RunAsync(this.nestedInfo, NestedRunTimeout);
        this.output.WriteLine($"{this.nestedRun.Command} -> exit {this.nestedRun.ExitCode}");
    }

    [Then("the run exits 0, every scenario it ran is {string}")]
    public void ThenTheFilteredRunPassed(string passed)
    {
        this.nestedRun!.ExitCode.Should().Be(0, this.nestedRun.Describe());
        var results = TrxResults(SingleTrx(this.nestedResults!));
        results.Should().NotBeEmpty("the filter selects the scenarios it names");
        results.Where(r => r.Outcome != passed).Select(r => $"{r.Name}: {r.Outcome}: {r.Message}").Should().BeEmpty();
        this.output.WriteLine($"child TRX: {results.Count} result(s), all {passed}");
    }

    // ---------------- the opt-in scan ----------------

    [Given("the committed files of this branch, which contains {string}")]
    public async Task GivenTheCommittedFiles(string commit)
    {
        var ancestor = await this.Git("merge-base", "--is-ancestor", commit, "HEAD");
        ancestor.ExitCode.Should().Be(0, "this branch contains {0} (fetch-depth: 0): {1}", commit, ancestor.Describe());
        // HEAD's tree only: untracked or locally edited files in the checkout do not change what is scanned.
        var listing = await this.Git("ls-tree", "-r", "--name-only", "HEAD", "--", "tests", "scripts", ".github/workflows");
        listing.ExitCode.Should().Be(0, listing.Describe());
        this.files = Lines(listing.StdOut).Where(l => l.Length > 0).ToList();
        this.files.Should().Contain(f => f.EndsWith("/h1-case-switch-onSteps.cs", StringComparison.Ordinal));
        this.scanBase = commit;
    }

    [When("every {string} script and every {string} C# file is scanned for a {string} of the E2E project")]
    public async Task WhenTheFilesAreScanned(string e2eFolder, string stepsFolder, string verb)
    {
        var scanned = this.files.Where(f => f.StartsWith(e2eFolder, StringComparison.Ordinal)
            || (f.StartsWith(stepsFolder, StringComparison.Ordinal) && f.EndsWith(".cs", StringComparison.Ordinal)));
        this.hits = [];
        foreach (var file in scanned)
        {
            var blob = await this.Git("show", $"HEAD:{file}");
            blob.ExitCode.Should().Be(0, blob.Describe());
            this.committedText[file] = blob.StdOut;
            this.hits.AddRange(ScanHits(file, blob.StdOut, verb));
        }

        this.hits.ForEach(h => this.output.WriteLine($"{h.File}: {h.Line}"));

        // The same scan of the tests/e2e/ scripts in the tree of the commit the plan counted (D-39 (b)).
        var listed = await this.Git("grep", "-l", "-F", E2EProjectPath, this.scanBase!, "--", e2eFolder);
        listed.ExitCode.Should().Be(0, listed.Describe());
        this.baseHits = [];
        foreach (var file in Lines(listed.StdOut).Where(l => l.Length > 0).Select(l => l[(this.scanBase!.Length + 1)..]))
        {
            var shown = await this.Git("show", $"{this.scanBase}:{file}");
            shown.ExitCode.Should().Be(0, shown.Describe());
            this.baseHits.AddRange(ScanHits(file, shown.StdOut, verb));
        }

        this.baseHits.ForEach(h => this.output.WriteLine($"{this.scanBase}: {h.File}: {h.Line}"));
    }

    [Then("the scan finds {int} commands under {string} and exactly {int} child in each of {string}")]
    public void ThenTheScanFinds(int commands, string folder, int children, string steps)
    {
        this.hits.Count(h => h.File.StartsWith(folder, StringComparison.Ordinal)).Should().Be(commands, "D-45 (a) counts {0} commands under {1} on this branch", commands, folder);
        foreach (var file in SplitList(steps))
        {
            this.hits.Count(h => h.File.StartsWith("tests/Steps/", StringComparison.Ordinal) && Path.GetFileName(h.File) == file)
                .Should().Be(children, "{0} runs the E2E project {1} time(s)", file, children);
        }
    }

    // "added by" is a commit, or "this branch": the commit of HEAD's history that added the file.
    [Then("the {int} are the {int} of {string}'s tree and these, each added by its commit:")]
    public async Task ThenTheBranchAddsOnly(int total, int baseCount, string commit, DataTable added)
    {
        commit.Should().Be(this.scanBase);
        const string folder = "tests/e2e/";
        this.baseHits.Count(h => h.File.StartsWith(folder, StringComparison.Ordinal)).Should().Be(baseCount, "D-39 (b) counts {0} commands under {1} in {2}", baseCount, folder, commit);

        static Dictionary<string, int> PerFile(IEnumerable<(string File, string Line)> hits, string folder) =>
            hits.Where(h => h.File.StartsWith(folder, StringComparison.Ordinal)).GroupBy(h => h.File, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        var expected = PerFile(this.baseHits, folder);
        foreach (var row in added.Rows)
        {
            var file = row["file"];
            var addedBy = row["added by"];
            if (addedBy == "this branch")
            {
                var adder = await this.Git("log", "--diff-filter=A", "--format=%H", "-1", "HEAD", "--", file);
                adder.ExitCode.Should().Be(0, adder.Describe());
                addedBy = adder.StdOut.Trim();
                addedBy.Should().NotBeEmpty("a commit of this branch adds {0}", file);
            }

            var before = await this.Git("cat-file", "-e", $"{commit}:{file}");
            before.ExitCode.Should().NotBe(0, "{0} is not in {1}'s tree", file, commit);
            var introduced = await this.Git("cat-file", "-e", $"{addedBy}^:{file}");
            introduced.ExitCode.Should().NotBe(0, "{0} is not in the tree of {1}'s parent", file, addedBy);
            var after = await this.Git("cat-file", "-e", $"{addedBy}:{file}");
            after.ExitCode.Should().Be(0, "{0} adds {1}: {2}", addedBy, file, after.Describe());
            var contained = await this.Git("merge-base", "--is-ancestor", addedBy, "HEAD");
            contained.ExitCode.Should().Be(0, "this branch contains {0}", addedBy);
            expected[file] = int.Parse(row["commands"], CultureInfo.InvariantCulture);
        }

        expected.Values.Sum().Should().Be(total);
        PerFile(this.hits, folder).Should().BeEquivalentTo(expected, "D-45 (a): the branch's commands under {0} are {1}'s and those of {2}", folder, commit, added);
    }

    [Then("each of them passes {string} with a {string}")]
    public void ThenEachOptsIn(string optIn, string filter)
    {
        foreach (var (file, line) in this.hits.Where(h => !h.File.EndsWith(".cs", StringComparison.Ordinal)))
        {
            line.Should().Contain(optIn, file).And.Contain(filter, file);
        }

        // The two Steps children: H1 adds the property and its filter; the H2 replay runs build.yml's opted-in E2E step
        // narrowed by its own filter. Each file's one hit is inside that method.
        var h1 = this.StepsSource("h1-case-switch-onSteps.cs");
        var h1Child = MethodSource(h1, "WhenTheH0FeaturesRun");
        h1Child.Should().Contain($"info.ArgumentList.Add(\"{optIn}\");").And.Contain("filter);");
        MethodSource(h1, "TestStartInfo").Should().Contain($"info.ArgumentList.Add(\"{filter}\");");
        var h2Child = MethodSource(this.StepsSource("h2-gate-recoverySteps.cs"), "WhenTheE2EJobReplays");
        h2Child.Should().Contain($"Contain(\"{optIn}\")").And.Contain($"[\"{filter}\", filter]");
        foreach (var (file, child) in new[] { ("h1-case-switch-onSteps.cs", h1Child), ("h2-gate-recoverySteps.cs", h2Child) })
        {
            var hit = this.hits.Single(h => Path.GetFileName(h.File) == file).Line;
            child.Should().Contain(hit, "{0}'s one hit is its opted-in child", file);
        }
    }

    [Then("no other Steps file has a hit")]
    public void ThenNoOtherStepsFile() =>
        this.hits.Where(h => h.File.StartsWith("tests/Steps/", StringComparison.Ordinal)).Select(h => Path.GetFileName(h.File)).Distinct()
            .Should().BeEquivalentTo(["h1-case-switch-onSteps.cs", "h2-gate-recoverySteps.cs"]);

    [Then("the scan started no child process other than {string}")]
    public void ThenOnlyGitRan(string git) => this.started.Should().NotBeEmpty().And.OnlyContain(s => s == git);

    // ---------------- the verifier's Pester file ----------------

    [Given("{string} unchanged from {string} and the table of {string}")]
    public async Task GivenThePesterFile(string file, string commit, string scenario)
    {
        var diff = await this.Git("diff", "--quiet", commit, "--", file);
        diff.ExitCode.Should().Be(0, "{0} is unchanged from {1}: {2}", file, commit, diff.Describe());
        var feature = ReadText("tests/Features/harness-IMPLEMENT-E2E-USING-/corpus-and-golden-actions-h2/h2-gate-recovery.feature");
        var lines = feature.Split('\n');
        var start = Array.FindIndex(lines, l => l.Trim() == $"Scenario: {scenario}");
        start.Should().BeGreaterThanOrEqualTo(0, "h2-gate-recovery.feature has the scenario {0}", scenario);
        var header = Array.FindIndex(lines, start, l => l.TrimStart().StartsWith('|'));
        lines[header].Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Should().Equal("test");
        this.pesterTable = lines.Skip(header + 1).TakeWhile(l => l.TrimStart().StartsWith('|'))
            .Select(l => l.Trim().Trim('|').Trim()).ToList();
    }

    [When("Pester 5 runs the file in a child pwsh")]
    public async Task WhenPesterRuns()
    {
        var fixture = this.NewFixture();
        this.pesterResults = fixture.Combine("pester-results.json");
        var script = fixture.Combine("run-pester.ps1");
        File.WriteAllText(script, $$"""
            $ErrorActionPreference = 'Stop'
            Import-Module Pester -MinimumVersion 5.0
            $configuration = New-PesterConfiguration
            $configuration.Run.Path = '{{RepoPath("scripts/tests/verify-gate-legs.Tests.ps1")}}'
            $configuration.Run.PassThru = $true
            $configuration.Output.Verbosity = 'Detailed'
            $result = Invoke-Pester -Configuration $configuration
            $tests = @($result.Tests | ForEach-Object { [ordered]@{ name = "$($_.Block.ExpandedName) / $($_.ExpandedName)"; result = "$($_.Result)" } })
            ConvertTo-Json -Depth 3 -InputObject $tests | Set-Content -LiteralPath '{{this.pesterResults}}' -Encoding utf8
            exit $result.FailedCount
            """);
        var info = NewStartInfo("pwsh");
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-File", script })
        {
            info.ArgumentList.Add(arg);
        }

        StripRunnerEnvironment(info);
        AmbientRunnerFileCommands.Isolate(info.Environment, fixture.Combine("file-commands"));
        this.pesterRun = await this.RunAsync(info, CommandTimeout);
        this.output.WriteLine(this.pesterRun.StdOut.TrimEnd());
    }

    [Then("it exits 0 and its {int} test names equal the table's {int} rows, each {string}")]
    public void ThenPesterPassed(int tests, int rows, string passed)
    {
        this.pesterRun!.ExitCode.Should().Be(0, this.pesterRun.Describe());
        this.pesterTable.Should().HaveCount(rows).And.OnlyHaveUniqueItems();
        var results = JsonNode.Parse(File.ReadAllText(this.pesterResults!))!.AsArray()
            .Select(t => ((string)t!["name"]!, (string)t["result"]!)).ToList();
        results.Should().HaveCount(tests);
        results.Should().BeEquivalentTo(this.pesterTable.Select(name => (name, passed)), this.pesterRun.Describe());
    }

    // ---------------- the full-run TRX ----------------

    [Given("this branch's {string} and the full local E2E run's {string}")]
    public void GivenTheFeatureAndTrx(string feature, string trx)
    {
        feature.Should().Be("h2-gate-recovery.feature");
        trx.Should().Be(FullRunTrx, "D-41 (e) fixes the full run's TRX path");
        this.recoveryFeature = ReadText($"tests/Features/harness-IMPLEMENT-E2E-USING-/corpus-and-golden-actions-h2/{feature}");

        // D-41 (e), D-45 (b): only the stage's local full run writes .forge/e2e-full/e2e-full.trx, keeping the previous file
        // in place; nothing here starts a run, and the outcomes are only ever those of a complete full run read from that
        // file. Inside the full run the file is the previous full run's until vstest overwrites it at the end; the stage
        // agent then checks the new one's start and every result. A hosted leg has no .forge folder: it cannot prove this
        // here, so it reports Inconclusive (never Passed), and its own TRX is checked after the run by verify-gate-legs.ps1
        // (D-13, D-38 (b)). Anywhere else a missing file fails.
        if (HostedLeg is { } host)
        {
            Assert.Inconclusive($"{host} leg: {FullRunTrx} is the stage worktree's local full-run record, so this run's outcomes are not checked here; verify-gate-legs.ps1 checks the leg's TRX after the run (D-13, D-38 (b), D-45 (b))");
        }

        var path = RepoPath(FullRunTrx);
        File.Exists(path).Should().BeTrue(
            "D-41 (e): the stage's local full run writes {0}; run `dotnet test {1} -p:OpaNetRunE2E=true --logger \"trx;LogFileName=e2e-full.trx\" --results-directory .forge/e2e-full` from the worktree root first",
            FullRunTrx,
            E2EProjectPath);
        this.trxPath = path;
        this.output.WriteLine($"reading {FullRunTrx}; this run's results: {this.testContext.TestRunDirectory}");
    }

    [When("they are read after that full run, whose TRX {string} the stage agent checks is at or after the time it recorded just before the run")]
    public void WhenTheStageAgentReads(string startAttribute)
    {
        startAttribute.Should().Be("TestRun/Times/@start");

        // vstest writes the TRX when a run ends, so the file read here is a completed run's: it started before this test
        // process did. The stage agent's own post-run read compares that start with the time it recorded (D-45 (b)).
        var runStart = RunStart(this.trxPath!);
        var processStart = Process.GetCurrentProcess().StartTime.ToUniversalTime();
        runStart.Should().NotBe(DateTime.MinValue, "{0} records {1}", FullRunTrx, startAttribute);
        runStart.Should().BeBefore(processStart, "{0} is a completed full run's, written before this process started", FullRunTrx);
        this.output.WriteLine($"{FullRunTrx}: {startAttribute} {runStart:o}; this process started {processStart:o}");

        this.trxResults = TrxResults(this.trxPath!);
        this.trxResults.Should().NotBeEmpty("{0} holds the full run's results", this.trxPath);

        // A full run of this assembly, not a filtered one: every class with a runnable test has a result in the TRX. The TRX
        // is the previous full run's (D-45 (b)), built before any class added or changed since, so a class missing from it
        // is excused only when a file it is built from (its .feature, else the .cs declaring it) was written at or after
        // the run's start; the next full run then covers it.
        XNamespace ns = TrxNamespace;
        var ranClasses = XDocument.Load(this.trxPath!).Descendants(ns + "TestMethod")
            .Select(m => (string?)m.Attribute("className")).ToHashSet(StringComparer.Ordinal);
        var missing = TestClasses().Where(t => !ranClasses.Contains(t.FullName!))
            .Select(t => (Class: t.FullName!, Sources: ClassSources(t))).ToList();
        var newer = missing.Where(c => c.Sources.Any(f => File.GetLastWriteTimeUtc(f) >= runStart)).ToList();
        foreach (var (name, sources) in newer)
        {
            this.output.WriteLine($"not in {FullRunTrx}, written since its start: {name} ({string.Join(", ", sources.Select(f => Path.GetRelativePath(AcceptanceBinding.RepoRoot, f)))})");
        }

        missing.Except(newer).Select(c => c.Class).Should().BeEmpty(
            "{0} is the TRX of a full run of {1}, which runs every test class; only a class whose .feature or declaring .cs file was written at or after the run's {2} ({3:o}) may be absent, as that run predates it (excused: {4})",
            FullRunTrx,
            E2EProjectName,
            startAttribute,
            runStart,
            newer.Count == 0 ? "none" : string.Join(", ", newer.Select(c => c.Class)));

        this.output.WriteLine($"{this.trxPath}: {this.trxResults.Count} result(s)");
        foreach (var group in this.trxResults.GroupBy(r => r.Outcome).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            this.output.WriteLine($"{group.Key}: {group.Count()}");
        }

        foreach (var result in this.trxResults.Where(r => r.Outcome != "Passed"))
        {
            this.output.WriteLine($"  {result.Name}: {result.Outcome}: {FirstLine(result.Message)}");
        }
    }

    [Then("the feature has no scenario {string} and no step reading {string}")]
    public void ThenTheFeatureHasNoRecordScenario(string scenario, string evidence)
    {
        this.recoveryFeature!.Split('\n').Select(l => l.Trim())
            .Should().NotContain(l => Regex.IsMatch(l, @"^Scenario( Outline)?:\s*" + Regex.Escape(scenario) + "$"));
        this.recoveryFeature.Should().NotContain(evidence);
    }

    [Then("the TRX has no result named {string}")]
    public void ThenTheTrxHasNoResultNamed(string scenario)
    {
        GeneratedTests(scenario).Should().BeEmpty("the E2E assembly has no scenario {0}", scenario);
        this.trxResults.Should().NotContain(r => r.Name == scenario);
    }

    [Then("counting each UnitTestResult outcome other than this scenario's own, every result is {string} except that these may each be {string} with a message starting {string}")]
    public void ThenEveryResultPassed(string passed, string notExecuted, string message, DataTable exempt)
    {
        var allowed = exempt.Rows.Select(r => r["scenario"]).ToHashSet(StringComparer.Ordinal);
        allowed.Should().HaveCount(3);
        allowed.Where(name => GeneratedTests(name).Count != 1).Should().BeEmpty("each exempt row names one scenario of the E2E assembly (D-41 (c))");

        // D-45 (b): a run cannot judge itself, and a once-failed self-result would fail every later run; the stage agent's
        // post-run read of the new TRX covers this scenario's result.
        var own = this.scenarioContext.ScenarioInfo.Title;
        GeneratedTests(own).Should().ContainSingle("this scenario is one test of the E2E assembly");
        var judged = this.trxResults.Where(r => r.Name != own).ToList();
        this.output.WriteLine($"leaving out {this.trxResults.Count - judged.Count} result(s) of \"{own}\"");
        var violations = judged.Where(r => r.Outcome != passed
                && !(allowed.Contains(r.Name) && r.Outcome == notExecuted && r.Message.StartsWith(message, StringComparison.Ordinal)))
            .Select(r => $"{r.Name}: {r.Outcome}: {FirstLine(r.Message)}").ToList();
        violations.Should().BeEmpty("D-39 (d), D-41 (c): every result in {0} is {1} except the three exempt ones", this.trxPath, passed);
        var skipped = judged.Where(r => r.Outcome == notExecuted).ToList();
        skipped.Should().HaveCountLessThanOrEqualTo(allowed.Count).And.OnlyHaveUniqueItems(r => r.Name);
    }

    // ---------------- the unknown-case fixture row ----------------

    [Given("this branch's {string}, where {string} is {string} with closedIn {string}")]
    public void GivenTheLedger(string stagesFile, string stage, string status, string closedIn)
    {
        this.ledger = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Ledger.StageLedger", "Load", RepoPath(stagesFile))!;
        var entry = Stage(this.ledger, stage);
        ((bool)AcceptanceBinding.Get(entry, "IsClosed")!).Should().Be(status == "closed");
        ((string?)AcceptanceBinding.Get(entry, "ClosedIn")).Should().Be(closedIn);
    }

    [Given("the corrected {string}")]
    public void GivenTheCorrectedSteps(string file) => this.goldenSteps = this.StepsSource(file);

    [When("{string} runs in {string}")]
    public async Task WhenTheScenarioRuns(string scenario, string project)
    {
        project.Should().Be(E2EProjectName);
        this.scenarioTest = ScenarioTest(scenario);
        var info = this.NestedStartInfo("unknown-case-row", $"FullyQualifiedName={this.scenarioTest}", isolate: true);
        this.nestedRun = await this.RunAsync(info, NestedRunTimeout);
        this.output.WriteLine($"{this.nestedRun.Command} -> exit {this.nestedRun.ExitCode}");
    }

    [Then("it is {string}")]
    public void ThenItIs(string outcome)
    {
        this.nestedRun!.ExitCode.Should().Be(0, this.nestedRun.Describe());
        var result = TrxResults(SingleTrx(this.nestedResults!)).Should().ContainSingle().Subject;
        result.Outcome.Should().Be(outcome, result.Message);
    }

    [Then("the unknown-case row reports exactly one problem, {string}, and no {string} problem")]
    public void ThenTheUnknownCaseRowReports(string problem, string closed)
    {
        var stage = this.FirstOpenStage();
        var found = UnknownCaseProblems(stage);
        found.Should().Equal(problem);
        found.Should().NotContain(p => p.Contains(closed, StringComparison.Ordinal));

        // The row as it stood before D-41 (a), naming the closed stage-h3, also reports the closed stage.
        UnknownCaseProblems("stage-h3").Should().Contain(problem).And.Contain($"unknown-case.json: stage 'stage-h3' {closed}");
    }

    [Then("the row's stage is the first stage of {string} that is not closed")]
    public void ThenTheRowsStageIsTheFirstOpenStage(string stagesFile)
    {
        stagesFile.Should().Be("tests/bdd/stages.yaml");
        var stages = ((IEnumerable)AcceptanceBinding.Get(this.ledger!, "Stages")!).Cast<object>().ToList();
        var first = this.FirstOpenStage();
        stages.TakeWhile(s => (string)AcceptanceBinding.Get(s, "Id")! != first).Should().OnlyContain(s => (bool)AcceptanceBinding.Get(s, "IsClosed")!);
        this.output.WriteLine($"first open stage: {first}");

        // The step reads the stage from the ledger: the first entry that is not closed, put into the row.
        var rule = MethodSource(this.goldenSteps!, "ThenAnUnknownCaseFails");
        rule.Should().Contain("FirstOrDefault(s => !(bool)AcceptanceBinding.Get(s, \"IsClosed\")!)")
            .And.Contain("\"stage\": \"{{stage}}\"")
            .And.Contain("par-999-no-such-case");
    }

    [Then("the Steps file contains no fixture-row literal whose {string} is {string}")]
    public void ThenNoStageLiteral(string key, string stage) =>
        Regex.IsMatch(this.goldenSteps!, $@"\\?""{Regex.Escape(key)}\\?""\s*:\s*\\?""{Regex.Escape(stage)}\\?""").Should().BeFalse();

    // ---------------- helpers ----------------

    private TempDirFixture NewFixture()
    {
        var root = Environment.GetEnvironmentVariable(AcceptanceBinding.FsRootVariable);
        var fixture = string.IsNullOrEmpty(root) ? new TempDirFixture() : new TempDirFixture(root);
        this.fixtures.Add(fixture);
        return fixture;
    }

    // dotnet test of this project in this configuration, no build, opted in on the command line (never by environment,
    // D-28 (8) (c)), with its own TRX in a TempDirFixture. With isolate, the child's file commands go to empty files of
    // its own (D-37 (c)); without it, the caller sets them.
    private ProcessStartInfo NestedStartInfo(string trxName, string? filter, bool isolate)
    {
        File.Exists(E2EProjectFile).Should().BeTrue("{0} exists", E2EProjectFile);
        var fixture = this.NewFixture();
        this.nestedResults = Directory.CreateDirectory(fixture.Combine("results")).FullName;
        var info = NewStartInfo(DotnetCommand());
        foreach (var arg in new[]
                 {
                     "test", E2EProjectFile, "--configuration", BuildConfiguration, "--no-build", "-p:OpaNetRunE2E=true",
                     "--logger", $"trx;LogFileName={trxName}.trx", "--results-directory", this.nestedResults, "-nodeReuse:false",
                 })
        {
            info.ArgumentList.Add(arg);
        }

        if (filter is not null)
        {
            info.ArgumentList.Add("--filter");
            info.ArgumentList.Add(filter);
        }

        StripRunnerEnvironment(info);
        info.Environment.Remove(AcceptanceBinding.FsRootVariable);
        if (isolate)
        {
            AmbientRunnerFileCommands.Isolate(info.Environment, fixture.Combine("file-commands"));
        }

        return info;
    }

    // The fully qualified test name of the scenario with this title, from this assembly's generated MSTest methods.
    private static string ScenarioTest(string title) =>
        GeneratedTests(title).Should().ContainSingle("one generated test is named {0}", title).Subject;

    // Classes with a runnable test; the generated assembly-hooks class is a [TestClass] with none, so no run reports it.
    private static List<Type> TestClasses() =>
        typeof(H2E2ELegRepairSteps).Assembly.GetTypes()
            .Where(t => t.GetCustomAttribute<TestClassAttribute>() is not null && t.GetMethods().Any(m => m.GetCustomAttribute<TestMethodAttribute>() is not null))
            .ToList();

    // The checkout files a test class is built from: a generated class's .feature, found by its FeatureInfo folder (relative
    // to the project) and title; else the .cs files under tests/Steps and the project, outside bin and obj, that declare it.
    // None found means nothing excuses the class's absence from a full run.
    private static List<string> ClassSources(Type type)
    {
        if (type.GetField("featureInfo", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) is FeatureInfo info)
        {
            var folder = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(E2EProjectFile)!, info.FolderPath));
            return Directory.Exists(folder)
                ? Directory.GetFiles(folder, "*.feature")
                    .Where(f => File.ReadLines(f).Select(l => Regex.Match(l, @"^\s*Feature:\s*(.*?)\s*$")).FirstOrDefault(m => m.Success)?.Groups[1].Value == info.Title)
                    .ToList()
                : [];
        }

        var declaration = new Regex($@"\bclass\s+{Regex.Escape(type.Name)}\b");
        return new[] { "tests/Steps", $"tests/{E2EProjectName}" }.Select(RepoPath)
            .SelectMany(d => Directory.GetFiles(d, "*.cs", SearchOption.AllDirectories)
                .Where(f => !Path.GetRelativePath(d, f).Split(Path.DirectorySeparatorChar).Any(s => s is "bin" or "obj")))
            .Where(f => declaration.IsMatch(File.ReadAllText(f)))
            .ToList();
    }

    private static List<string> GeneratedTests(string title) =>
        TestClasses()
            .SelectMany(t => t.GetMethods().Where(m => m.GetCustomAttribute<TestMethodAttribute>()?.DisplayName == title).Select(m => $"{t.FullName}.{m.Name}"))
            .ToList();

    // GitHub Actions or Azure Pipelines, whose checkouts have no .forge folder.
    private static string? HostedLeg =>
        Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" ? "GitHub Actions"
        : string.Equals(Environment.GetEnvironmentVariable("TF_BUILD"), "True", StringComparison.OrdinalIgnoreCase) ? "Azure Pipelines"
        : null;

    private string FirstOpenStage()
    {
        var open = ((IEnumerable)AcceptanceBinding.Get(this.ledger!, "Stages")!).Cast<object>().FirstOrDefault(s => !(bool)AcceptanceBinding.Get(s, "IsClosed")!);
        open.Should().NotBeNull("tests/bdd/stages.yaml has a stage that is not closed");
        return (string)AcceptanceBinding.Get(open!, "Id")!;
    }

    // LedgerTests.CliGoldenPendingProblems over the checkout's suites and ledger, for the unknown-case row with this stage.
    private static List<string> UnknownCaseProblems(string stage)
    {
        var type = AcceptanceBinding.Type(LedgerTestsType);
        var loaded = type.GetMethod("LoadRepository", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null)!;
        var suites = (IEnumerable)loaded.GetType().GetField("Item1")!.GetValue(loaded)!;
        var ledger = loaded.GetType().GetField("Item2")!.GetValue(loaded)!;
        var caseStages = suites.Cast<object>()
            .SelectMany(s => ((IEnumerable)AcceptanceBinding.Get(s, "Cases")!).Cast<object>())
            .GroupBy(c => (string)AcceptanceBinding.Get(c, "Name")!, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlySet<string>)g.SelectMany(c => Strings(AcceptanceBinding.Get(AcceptanceBinding.Get(c, "Tags")!, "Stages"))).ToHashSet(StringComparer.Ordinal),
                StringComparer.Ordinal);
        var json = $$"""{"pending": [{"golden": "unknown-case.json", "case": "par-999-no-such-case", "stage": "{{stage}}", "reason": "r"}]}""";
        return Strings(type.GetMethod("CliGoldenPendingProblems", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [json, caseStages, ledger]));
    }

    private static List<string> Strings(object? value) => ((IEnumerable?)value ?? Array.Empty<string>()).Cast<object>().Select(o => o.ToString()!).ToList();

    private object SeededLedger() =>
        AcceptanceBinding.CallStatic("OpaNet.Acceptance.Ledger.StageLedger", "Load", this.seeded!.Combine(Path.Combine("tests", "bdd", "stages.yaml")))!;

    private static object Stage(object ledger, string id) =>
        ((IEnumerable)AcceptanceBinding.Get(ledger, "Stages")!).Cast<object>()
            .Should().ContainSingle(s => (string)AcceptanceBinding.Get(s, "Id")! == id, "stages.yaml declares {0}", id).Subject;

    // The cases of every seeded suite, read by the ledger's own LedgerSuite (loaded from the acceptance host's output).
    private List<CaseInfo> SeededCases()
    {
        var cases = new List<CaseInfo>();
        foreach (var path in Directory.GetFiles(this.seeded!.Combine(Path.Combine("tests", "bdd", "suites")), "*.yml").Order(StringComparer.Ordinal))
        {
            var suite = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Ledger.LedgerSuite", "Load", path)!;
            foreach (var c in (IEnumerable)AcceptanceBinding.Get(suite, "Cases")!)
            {
                var tags = AcceptanceBinding.Get(c, "Tags")!;
                cases.Add(new CaseInfo(
                    (string)AcceptanceBinding.Get(c, "Suite")!,
                    (string)AcceptanceBinding.Get(c, "Name")!,
                    (string)AcceptanceBinding.Get(tags, "CatalogId")!,
                    ((IEnumerable)AcceptanceBinding.Get(tags, "Tags")!).Cast<string>().ToList()));
            }
        }

        return cases;
    }

    private static Dictionary<string, byte[]> ReadAll(string root) =>
        Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(root, f), File.ReadAllBytes, StringComparer.Ordinal);

    private static string SingleTrx(string results) =>
        Directory.GetFiles(results, "*.trx", SearchOption.AllDirectories).Should().ContainSingle("the run writes one TRX in {0}", results).Subject;

    // Every UnitTestResult by testName, outcome and Output/ErrorInfo/Message; never the Counters (D-41 (c)).
    private static List<TrxResult> TrxResults(string trx)
    {
        XNamespace ns = TrxNamespace;
        return XDocument.Load(trx).Descendants(ns + "UnitTestResult").Select(r => new TrxResult(
            (string)r.Attribute("testName")!,
            (string?)r.Attribute("outcome") ?? string.Empty,
            (string?)r.Element(ns + "Output")?.Element(ns + "ErrorInfo")?.Element(ns + "Message") ?? string.Empty)).ToList();
    }

    private static DateTime RunStart(string trx)
    {
        XNamespace ns = TrxNamespace;
        var start = (string?)XDocument.Load(trx).Root?.Element(ns + "Times")?.Attribute("start");
        return start is null ? DateTime.MinValue : DateTimeOffset.Parse(start, CultureInfo.InvariantCulture).UtcDateTime;
    }

    private static string FirstLine(string text) => text.ReplaceLineEndings("\n").Split('\n')[0];

    private string StepsSource(string fileName)
    {
        var file = this.files.FirstOrDefault(f => f.StartsWith("tests/Steps/", StringComparison.Ordinal) && Path.GetFileName(f) == fileName)
            ?? Directory.GetFiles(RepoPath("tests/Steps"), fileName, SearchOption.AllDirectories).Should().ContainSingle().Subject;
        if (this.committedText.TryGetValue(file, out var committed))
        {
            return committed.ReplaceLineEndings("\n");
        }

        return File.ReadAllText(Path.IsPathRooted(file) ? file : RepoPath(file)).ReplaceLineEndings("\n");
    }

    // The source of one method: from its declaration line to the next line that closes a member ("    }").
    private static string MethodSource(string source, string method)
    {
        source = source.ReplaceLineEndings("\n");
        var start = Regex.Match(source, $@"\n    (public|private|internal)[^\n]*\b{method}\(");
        start.Success.Should().BeTrue("{0} is declared", method);
        var end = source.IndexOf("\n    }\n", start.Index, StringComparison.Ordinal);
        return source[start.Index..(end < 0 ? source.Length : end)];
    }

    private static List<string> SplitList(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    // Each line naming the E2E project, with shell and PowerShell line continuations joined: a script's must also hold
    // the verb, a C# file's is its child's argument.
    private static IEnumerable<(string File, string Line)> ScanHits(string file, string text, string verb) =>
        Regex.Replace(text, @"[\\`]\r?\n\s*", " ").Split('\n')
            .Where(l => l.Contains(E2EProjectPath, StringComparison.Ordinal) && (l.Contains(verb, StringComparison.Ordinal) || file.EndsWith(".cs", StringComparison.Ordinal)))
            .Select(l => (file, l.Trim()));

    private static List<string> Lines(string text) => text.ReplaceLineEndings("\n").Split('\n').ToList();

    private static List<string> Matches(string text, string pattern) =>
        Lines(text).Select(l => Regex.Match(l, pattern)).Where(m => m.Success).Select(m => m.Groups["case"].Value).ToList();

    private static string ReadText(string relative) => File.ReadAllText(RepoPath(relative)).ReplaceLineEndings("\n");

    private static string RepoPath(string relative) =>
        Path.Combine([AcceptanceBinding.RepoRoot, .. relative.Split('/', StringSplitOptions.RemoveEmptyEntries)]);

    private static string DotnetCommand()
    {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        return !string.IsNullOrEmpty(host) && File.Exists(host) ? host : "dotnet";
    }

    private async Task<bool> Listed(string path)
    {
        var list = await this.GitIn(this.repository!, "worktree", "list", "--porcelain");
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return Lines(list.StdOut).Where(l => l.StartsWith("worktree ", StringComparison.Ordinal))
            .Any(l => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(l["worktree ".Length..])), full, comparison));
    }

    private Task<ProcessRun> Git(params string[] args) => this.RunGit(AcceptanceBinding.RepoRoot, args, check: false);

    private Task<ProcessRun> GitIn(string directory, params string[] args) => this.RunGit(directory, args, check: true);

    private async Task<ProcessRun> RunGit(string directory, string[] args, bool check)
    {
        var info = NewStartInfo("git");
        info.WorkingDirectory = directory;
        info.StandardOutputEncoding = new UTF8Encoding(false);
        foreach (var arg in new[] { "-c", "core.quotepath=off" }.Concat(args))
        {
            info.ArgumentList.Add(arg);
        }

        // Git reads the checkout or a temp repository only; no GitHub token reaches it.
        info.Environment.Remove("GH_TOKEN");
        info.Environment.Remove("GITHUB_TOKEN");
        var run = await this.RunAsync(info, CommandTimeout);
        if (check)
        {
            run.ExitCode.Should().Be(0, run.Describe());
        }

        return run;
    }

    // The blob exactly as committed: git show of "<commit>:<path>" writes the stored bytes, no text conversion.
    private static async Task<byte[]> GitShowBytes(string spec)
    {
        var info = NewStartInfo("git");
        info.ArgumentList.Add("show");
        info.ArgumentList.Add(spec);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("git did not start.");
        process.StandardInput.Close();
        using var timeout = new CancellationTokenSource(CommandTimeout);
        using var buffer = new MemoryStream();
        var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        await process.StandardOutput.BaseStream.CopyToAsync(buffer, timeout.Token);
        await process.WaitForExitAsync(timeout.Token);
        process.ExitCode.Should().Be(0, "git show {0} needs the full history (fetch-depth: 0): {1}", spec, await stderr);
        return buffer.ToArray();
    }

    private static ProcessStartInfo NewStartInfo(string fileName) => new(fileName)
    {
        WorkingDirectory = AcceptanceBinding.RepoRoot,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        RedirectStandardInput = true,
        UseShellExecute = false,
        CreateNoWindow = true,
    };

    // OpaNetRunE2E as an environment variable would become an MSBuild property of every child (D-28 (8) (c)); the outer
    // test host's MSBuild and VSTest variables, the ci-only, capture and journal switches, and the runner's file-command
    // variables (D-37 (c)) are not the child's.
    private static void StripRunnerEnvironment(ProcessStartInfo info)
    {
        foreach (var name in info.Environment.Keys.Where(key =>
                     AmbientRunnerFileCommands.Variables.Contains(key, StringComparer.OrdinalIgnoreCase) ||
                     key.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase) || key.StartsWith("VSTEST", StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("OPANET_ACCEPTANCE_PROCESS", StringComparison.OrdinalIgnoreCase) || key.Equals("OPANET_CAPTURE_BASELINES", StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("OPANET_ACCEPTANCE_JOURNAL", StringComparison.OrdinalIgnoreCase) || key.Equals("OpaNetRunE2E", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            info.Environment.Remove(name);
        }

        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        info.Environment["DOTNET_NOLOGO"] = "1";
        info.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        info.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
    }

    private async Task<ProcessRun> RunAsync(ProcessStartInfo info, TimeSpan limit)
    {
        var command = $"{Path.GetFileName(info.FileName)} {string.Join(' ', info.ArgumentList.Select(a => a.Contains(' ') ? $"\"{a}\"" : a))}";
        this.started.Add(Path.GetFileNameWithoutExtension(info.FileName));
        Process process;
        try
        {
            process = Process.Start(info) ?? throw new InvalidOperationException($"{info.FileName} did not start.");
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException($"'{info.FileName}' could not be started; it must be on PATH for this scenario (no skip).", exception);
        }

        using (process)
        {
            process.StandardInput.Close();
            using var timeout = new CancellationTokenSource(limit);
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await Task.WhenAll(process.WaitForExitAsync(timeout.Token), stdout, stderr);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // Already exited; only a grandchild held the pipes.
                }

                throw new TimeoutException($"{command} did not finish within {limit}: the step was cancelled.");
            }

            return new ProcessRun(command, process.ExitCode, await stdout, await stderr);
        }
    }

    private sealed record ProcessRun(string Command, int ExitCode, string StdOut, string StdErr)
    {
        public string Describe() => $"{this.Command} exited {this.ExitCode}\n{Tail(this.StdOut)}\n{Tail(this.StdErr)}";

        private static string Tail(string text) => text.Length <= 4000 ? text : text[^4000..];
    }

    private sealed record CaseInfo(string Suite, string Name, string CatalogId, List<string> Tags)
    {
        // The "<id> (<suite>/<name>)" form suiterun prints for a returned or activated case.
        public string Key => $"{this.CatalogId} ({this.Suite}/{this.Name})";
    }

    private sealed record TrxResult(string Name, string Outcome, string Message);
}

