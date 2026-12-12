// -----------------------------------------------------------------------
// <copyright file="h2-gate-recoverySteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.corpus_and_golden_actions_h2;

using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>h2-gate-recovery.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "Corpus and Golden
/// Actions H2", Stage 3.6 H2 Gate Recovery). The ledger scenarios run the built <c>suiterun</c> as a child process with
/// <c>--repo</c> over <see cref="TempDirFixture"/> repositories: a synthetic ledger shaped like the
/// <c>LedgerActivationTests</c> fixture, or the ledger of #167's merge read with <c>git show</c>. The local gate replay
/// (D-37 (b)) clones the checked-out head into a <see cref="TempDirFixture"/> and replays build.yml's
/// <c>build-and-test</c> steps and the <c>e2e</c> job's E2E step (narrowed to the PG-13 scenario) there, restoring offline
/// from the global packages folder with NuGet audit off, with no GitHub token and a logging <c>gh</c> first on PATH. The
/// push-record scenario (D-37 (d)) finds Stage 3.7's merge commit in the history and replays the committed record of its
/// build.yml <c>push</c> run with <c>scripts/verify-gate-legs.ps1 -Event push -FromRecord</c>, offline, and copies of it
/// changed in one place. The verifier's own checks run in <c>scripts/tests/verify-gate-legs.Tests.ps1</c> under Pester. No
/// step reads a hosted run or reaches the network. Nothing skips.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class H2GateRecoverySteps
{
    private const string FeatureTitle = "corpus_and_golden_actions_h2_h2_gate_recovery";
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private const string BuildWorkflow = ".github/workflows/build.yml";
    private const string GateJob = "build-and-test";
    private const string E2EJob = "e2e";
    private const string E2EStep = "Test E2E suite";
    private const string H2ClosingMerge = "f7f1c426c03b6f77e1edf5a7fb140e8d5b629bda";
    private const string VerifierScript = "scripts/verify-gate-legs.ps1";
    private const string VerifierPrefix = "verify-gate-legs: ";
    private const string RecordDirectory = "tests/e2e/corpus-and-golden-actions-h2/evidence/h2-gate-recovery";
    private const string PesterFile = "scripts/tests/verify-gate-legs.Tests.ps1";

    // The two e2e scenarios each leg of the recorded push run must pass, comma-joined as -RequiredE2ETest takes them.
    private const string PushRequired = "The environment read check waits in PG-13,The PG-13 owed count in the H3 feature matches the ledger again";
    // The synthetic ledger of LedgerReopenTests (itself the LedgerActivationTests shape, stage-h1 closed in pr-9).
    private const string RepoStages = """
        # synthetic ledger
        stages:
          - id: stage-h0
            kind: harness
            status: open
            closedIn: null
            needs: []
            owes: 0
            provides: [core.*, wait, case.begin, case.end]
          - id: stage-h1
            kind: harness
            status: closed
            closedIn: pr-9 # set by apply --activate
            needs: []
            owes: 2
            provides: [fixture.workspace, engine.build, engine.eval]
          - id: stage-h2
            kind: harness
            status: open
            closedIn: null
            needs: [stage-h1]
            owes: 1
            provides: [conformance.run]
          - id: stage-h4
            kind: harness
            status: open
            closedIn: null
            needs: []
            owes: 1
            provides: [host.start]

        """;

    private const string RepoSuiteA = """
        # first suite
        suite: a
        tests:
          - name: sto-001-first
            tags: [STO-001, p0, in-process, gate, existing, cover, active, stage-h1]
            steps:
              - action: engine.eval
          - name: sto-002-second
            tags: [STO-002, p1, in-process, gate, existing,
              cover, active, stage-h1]   # wrapped
            steps:
              - action: engine.eval
          - name: sto-003-third
            tags: [STO-003, p0, golden, gate, existing, cover, pending, stage-h2]
            steps:
              - action: conformance.run
          - name: sto-004-fourth
            tags: [STO-004, p2, in-process, gate, existing, out, pending]
            steps:
              - action: host.start

        """;

    private const string RepoSuiteB = """
        suite: b
        tests:
          - name: sto-005-host
            tags: [STO-005, p0, loopback-http, gate, existing, cover, pending, stage-h4]
            steps:
              - action: host.start
              - action: engine.eval

        """;

    private static readonly string[] GateSteps = ["Restore dependencies", "Build", "Test", "Verify acceptance run identity", "Check the acceptance TRX files"];
    private static readonly TimeSpan ReplayTimeout = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan VerifierTimeout = TimeSpan.FromMinutes(10);

    private static readonly string[] FileCommandVariables = ["GITHUB_ENV", "GITHUB_OUTPUT", "GITHUB_PATH", "GITHUB_STATE", "GITHUB_STEP_SUMMARY"];
    private static readonly string[] TokenVariables = ["GH_TOKEN", "GITHUB_TOKEN", "GH_ENTERPRISE_TOKEN", "GITHUB_ENTERPRISE_TOKEN"];

    // Each copy of the committed push record, changed in one place.
    private static readonly Dictionary<string, Action<string>> RecordMutations = new(StringComparer.Ordinal)
    {
        ["a record file missing"] = dir => File.Delete(Path.Combine(dir, "e2e-results-ubuntu-latest-Debug.trx.gz")),
        ["a recorded e2e TRX altered"] = dir =>
        {
            var path = Path.Combine(dir, "e2e-results-windows-latest-Debug.trx.gz");
            Gzip(path, [.. Gunzip(path), (byte)'\n']);
        },
        ["the recorded run view altered"] = dir => File.AppendAllText(Path.Combine(dir, "run-view.json"), "\n"),
        ["a record of another commit"] = dir => EditManifest(dir, "headSha", H2ClosingMerge),
        ["a record of a pull_request run"] = dir => EditManifest(dir, "event", "pull_request"),
    };

    private readonly IReqnrollOutputHelper output;
    private readonly List<TempRepo> repos = [];
    private readonly Dictionary<string, ProcessRun> replayed = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> stepTokens = new(StringComparer.Ordinal);
    private readonly List<(DataTableRow Row, ProcessRun Run)> copyReplays = [];

    private List<string> returned = [];
    private HashSet<string> seededActive = [];
    private TempDirFixture? replayRoot;
    private string? checkout;
    private string? e2eResults;
    private string? pg13Title;
    private string? globalPackages;
    private string? offlineConfig;
    private TempDirFixture? shimRoot;
    private (string Bin, string Log)? ghShim;
    private string? pushHead;
    private string[] required = [];
    private ProcessRun? recordCheck;
    private string? pesterResults;
    private ProcessRun? pesterRun;

    public H2GateRecoverySteps(IReqnrollOutputHelper output) => this.output = output;

    private static string StagesKey => Path.Combine("tests", "bdd", "stages.yaml");

    private static string SuitesKey => Path.Combine("tests", "bdd", "suites");

    private static string BuildConfiguration { get; } =
        typeof(H2GateRecoverySteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
        ?? throw new InvalidOperationException("The test assembly records no build configuration.");

    private static string TargetFramework => new DirectoryInfo(AppContext.BaseDirectory).Name;

    private TempRepo Repo => this.repos.Should().ContainSingle("the scenario has one temp repository").Subject;

    [AfterScenario]
    public void Cleanup()
    {
        foreach (var repo in this.repos)
        {
            repo.Fixture.Dispose();
        }

        // git writes its object files read-only, which a recursive delete refuses on Windows.
        if (this.checkout is not null && Directory.Exists(this.checkout))
        {
            foreach (var file in Directory.EnumerateFiles(this.checkout, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }
        }

        this.replayRoot?.Dispose();
        this.shimRoot?.Dispose();
    }

    // ---------------- synthetic ledgers ----------------

    [Given("a temp repository where {string} is closed with closedIn {string} and owes the {int} active cases {string}, and no other stage is closed")]
    public void GivenAClosedStage(string stage, string closedIn, int owes, string cases)
    {
        var repo = this.NewRepo(RepoStages, RepoSuiteA, RepoSuiteB);
        var entry = repo.Stage(stage);
        entry.Should().Match<StageInfo>(s => s.IsClosed && s.ClosedIn == closedIn && s.Owes == owes);
        repo.Cases().Where(c => c.Tags.Contains(stage) && c.Tags.Contains("active")).Select(c => c.CatalogId)
            .Should().Equal(SplitList(cases)).And.HaveCount(owes);
        repo.Stages().Where(s => s.IsClosed).Select(s => s.Id).Should().Equal([stage], "no other stage is closed");
    }

    [Given("a temp repository where {string} and {string} are closed and {string} needs {string}")]
    public void GivenANeedsEdge(string first, string second, string dependent, string needed)
    {
        var repo = this.NewRepo(
            Close(RepoStages, "stage-h2", "pr-11"),
            RepoSuiteA.Replace("pending, stage-h2", "active, stage-h2", StringComparison.Ordinal),
            RepoSuiteB);
        repo.Stages().Where(s => s.IsClosed).Select(s => s.Id).Should().BeEquivalentTo([first, second]);
        repo.Stage(dependent).Needs.Should().Contain(needed);
        var neededProvides = repo.Stage(needed);
        repo.Cases().Where(c => c.Tags.Contains(dependent) && c.Tags.Contains("active")).SelectMany(c => c.Actions)
            .Should().NotContain(a => neededProvides.Provides(a), "the first repository has a needs edge only");
    }

    [Given("a second temp repository where {string} and {string} are closed and {string}'s active case {string} uses {string}, which {string} provides")]
    public void GivenAProviderEdge(string first, string second, string dependent, string catalogId, string action, string provider)
    {
        this.repos.Should().HaveCount(1, "the first repository was created first");
        var repo = this.NewRepo(
            Close(RepoStages, "stage-h4", "pr-12"),
            RepoSuiteA,
            RepoSuiteB.Replace("pending, stage-h4", "active, stage-h4", StringComparison.Ordinal));
        repo.Stages().Where(s => s.IsClosed).Select(s => s.Id).Should().BeEquivalentTo([first, second]);
        repo.Stage(dependent).Needs.Should().NotContain(provider, "the second repository has a provider edge only");
        var testCase = repo.Cases().Should().ContainSingle(c => c.CatalogId == catalogId).Subject;
        testCase.Tags.Should().Contain([dependent, "active"]);
        testCase.Actions.Should().Contain(action);
        repo.Stage(provider).Provides(action).Should().BeTrue("{0} provides {1}", provider, action);
    }

    // ---------------- the ledger of #167's merge ----------------

    [Given("a temp repository seeded with {string} and {string} by git show from {string}")]
    public async Task GivenASeededRepository(string stagesFile, string suitesGlob, string commit)
    {
        commit.Should().Be(H2ClosingMerge);
        stagesFile.Should().Be("tests/bdd/stages.yaml");
        suitesGlob.Should().Be("tests/bdd/suites/*.yml");
        var repo = new TempRepo(NewFixture());
        this.repos.Add(repo);
        var listing = await Git("ls-tree", "--name-only", commit, "tests/bdd/suites/");
        listing.ExitCode.Should().Be(0, "the checkout has the full history (fetch-depth: 0): {0}", listing.Describe());
        var files = listing.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(f => f.EndsWith(".yml", StringComparison.Ordinal))
            .Prepend(stagesFile)
            .ToList();
        files.Should().HaveCountGreaterThan(1);
        foreach (var file in files)
        {
            var full = repo.Fixture.Combine(Path.Combine(file.Split('/')));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            await File.WriteAllBytesAsync(full, await GitShowBytes($"{commit}:{file}"));
        }

        repo.Snapshot();
        this.output.WriteLine($"seeded {files.Count} file(s) from {commit} into {repo.Fixture.Path}");
    }

    [Given("its {string} is {string} with closedIn {string} and owes {int}, the number of cases carrying {string} and {string}")]
    public void GivenTheSeededStage(string stage, string status, string closedIn, int owes, string stageTag, string switchTag)
    {
        var entry = this.Repo.Stage(stage);
        entry.Should().Match<StageInfo>(s => s.IsClosed == (status == "closed") && s.ClosedIn == closedIn && s.Owes == owes);
        var active = this.Repo.Cases().Where(c => c.Tags.Contains(stageTag) && c.Tags.Contains(switchTag)).ToList();
        active.Should().HaveCount(owes);
        this.seededActive = active.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
    }

    // ---------------- suiterun ----------------

    [When("the built {string} runs in the temp repository")]
    public async Task WhenSuiterunRuns(string command)
    {
        var repo = this.Repo;
        repo.Last = await Suiterun(command, repo);
        this.output.WriteLine(repo.Last.Describe());
        if (command.Contains("--reopen", StringComparison.Ordinal))
        {
            this.returned = Matches(repo.Last.StdOut, @"^returned (?<case>.+) to pending$");
        }
    }

    [When("the built {string} runs in each temp repository")]
    public async Task WhenSuiterunRunsInEach(string command)
    {
        this.repos.Should().HaveCountGreaterThan(1);
        foreach (var repo in this.repos)
        {
            repo.Last = await Suiterun(command, repo);
            this.output.WriteLine(repo.Last.Describe());
        }
    }

    [Given("the built {string} exits {int} in each temp repository")]
    public async Task GivenSuiterunExitsInEach(string command, int exitCode)
    {
        foreach (var repo in this.repos)
        {
            var run = await Suiterun(command, repo);
            run.ExitCode.Should().Be(exitCode, run.Describe());
        }
    }

    [Then("the built {string} exits {int} in the temp repository")]
    public async Task ThenSuiterunExits(string command, int exitCode)
    {
        var run = await Suiterun(command, this.Repo);
        run.ExitCode.Should().Be(exitCode, run.Describe());
        this.output.WriteLine(run.Describe());
    }

    [Then("it exits {int} and prints {string}")]
    public void ThenItExitsAndPrints(int exitCode, string text)
    {
        var last = this.Repo.Last.Should().NotBeNull().And.Subject.As<ProcessRun>();
        last.ExitCode.Should().Be(exitCode, last.Describe());
        Lines(last.StdOut).Should().Contain(text, last.Describe());
    }

    [Then("it exits {int} in each and prints {string}")]
    public void ThenItExitsInEach(int exitCode, string text)
    {
        foreach (var repo in this.repos)
        {
            repo.Last!.ExitCode.Should().Be(exitCode, repo.Last.Describe());
            Lines(repo.Last.StdErr).Should().Contain(text, repo.Last.Describe());
        }
    }

    [Then("the first names {string} and no provider edge")]
    public void ThenTheFirstNames(string edge)
    {
        var run = this.repos[0].Last!;
        Lines(run.StdErr).Should().Contain($"  {edge}");
        run.StdErr.Should().NotContain("provider edge");
    }

    [Then("the second names {string} and no needs edge")]
    public void ThenTheSecondNames(string edge)
    {
        var run = this.repos[1].Last!;
        Lines(run.StdErr).Should().Contain($"  {edge}");
        run.StdErr.Should().NotContain("needs edge");
    }

    [Then("no file of either temp repository changed")]
    public void ThenNothingChanged()
    {
        this.repos.Should().HaveCount(2);
        foreach (var repo in this.repos)
        {
            var now = repo.ReadAll();
            now.Keys.Should().BeEquivalentTo(repo.Start.Keys);
            foreach (var (key, bytes) in repo.Start)
            {
                now[key].Should().Equal(bytes, "{0} is unchanged", key);
            }
        }
    }

    [Then("its output names no {string} and no {string}")]
    public void ThenItsOutputNamesNo(string first, string second)
    {
        var last = this.Repo.Last!;
        (last.StdOut + last.StdErr).Should().NotContain(first).And.NotContain(second);
    }

    [Then("the cases {string} are {string} and {string} is {string} with closedIn {string}")]
    public void ThenTheCasesAre(string cases, string switchTag, string stage, string status, string closedIn)
    {
        var tagged = this.Repo.Cases().Where(c => c.Tags.Contains(stage)).ToList();
        foreach (var id in SplitList(cases))
        {
            tagged.Should().ContainSingle(c => c.CatalogId == id).Which.Tags.Should().Contain(switchTag);
        }

        this.AssertStage(stage, status, closedIn);
    }

    [Then("it returned exactly the {int} seeded {string} cases to {string} and {string} is {string} with closedIn {string}")]
    public void ThenItReturnedExactly(int count, string stage, string switchTag, string stage2, string status, string closedIn)
    {
        this.returned.Should().HaveCount(count).And.OnlyHaveUniqueItems();
        this.returned.Should().BeEquivalentTo(this.seededActive);
        var now = this.Repo.Cases().Where(c => c.Tags.Contains(stage)).ToList();
        now.Where(c => this.seededActive.Contains(c.Key)).Should().HaveCount(count).And.OnlyContain(c => c.Tags.Contains(switchTag));
        now.Should().NotContain(c => c.Tags.Contains("active"), "no {0} case is left active", stage);
        this.AssertStage(stage2, status, closedIn);
    }

    [Then("it activated exactly the cases the reopen returned")]
    public void ThenItActivatedTheReturned()
    {
        Matches(this.Repo.Last!.StdOut, @"^activated (?<case>.+)$").Should().BeEquivalentTo(this.returned);
    }

    [Then("the cases carrying {string} and {string} are the {int} seeded ones and {string} is {string} with closedIn {string}")]
    public void ThenTheActiveSetIsUnchanged(string stageTag, string switchTag, int count, string stage, string status, string closedIn)
    {
        this.Repo.Cases().Where(c => c.Tags.Contains(stageTag) && c.Tags.Contains(switchTag)).Select(c => c.Key)
            .Should().HaveCount(count).And.BeEquivalentTo(this.seededActive);
        this.AssertStage(stage, status, closedIn);
    }

    [Then("the temp repository's files equal its starting files except one line, {string} now {string}")]
    public void ThenOnlyTheClosedInLineChanged(string before, string after)
    {
        var repo = this.Repo;
        var now = repo.ReadAll();
        now.Keys.Should().BeEquivalentTo(repo.Start.Keys, "no file was added or removed");
        foreach (var (key, bytes) in repo.Start.Where(e => e.Key != StagesKey))
        {
            now[key].Should().Equal(bytes, "{0} is byte for byte the starting file", key);
        }

        var start = Encoding.UTF8.GetString(repo.Start[StagesKey]);
        var end = Encoding.UTF8.GetString(now[StagesKey]);
        var a = start.Split('\n');
        var b = end.Split('\n');
        b.Should().HaveSameCount(a);
        a.Zip(b).Where(p => p.First != p.Second).Select(p => (p.First.TrimEnd('\r'), p.Second.TrimEnd('\r')))
            .Should().Equal([(before, after)], "the net ledger diff is the closedIn line");
        Encoding.UTF8.GetBytes(end.Replace(after, before, StringComparison.Ordinal)).Should().Equal(repo.Start[StagesKey], "the rest of stages.yaml is byte for byte the start");
    }

    // ---------------- the local gate replay ----------------

    [Given("a fresh clone of the checked-out head under the OS temp dir, with no gh token and {string} first on PATH as a shim that only logs")]
    public async Task GivenAFreshClone(string tool)
    {
        tool.Should().Be("gh");
        var rev = await Git("rev-parse", "HEAD");
        rev.ExitCode.Should().Be(0, rev.Describe());
        var head = rev.StdOut.Trim();
        var dirty = await Git("status", "--porcelain", "--untracked-files=no");
        this.output.WriteLine($"checked-out head {head}" + (dirty.StdOut.Trim().Length > 0 ? $"; uncommitted changes are not part of the replay:\n{dirty.StdOut}" : string.Empty));
        this.replayRoot = NewFixture();
        this.checkout = this.replayRoot.Combine("s");
        foreach (var args in new[]
                 {
                     new[] { "clone", "--quiet", "--no-checkout", AcceptanceBinding.RepoRoot, this.checkout },
                     // actions/checkout with fetch-depth: 0 has every origin branch; so does the clone.
                     ["-C", this.checkout, "fetch", "--quiet", AcceptanceBinding.RepoRoot, "+refs/remotes/origin/*:refs/remotes/origin/*"],
                     ["-C", this.checkout, "-c", "core.longpaths=true", "checkout", "--quiet", "--detach", head],
                 })
        {
            var run = await Git(args);
            run.ExitCode.Should().Be(0, run.Describe());
        }

        (await Git("-C", this.checkout, "rev-parse", "HEAD")).StdOut.Trim().Should().Be(head, "the clone checks out the checked-out head");
        this.ghShim = this.WriteGhShim("replay");
    }

    [Given("a cached-only NuGet configuration whose one enabled source is this host's global packages folder, with no audit source")]
    public async Task GivenACachedOnlyConfiguration()
    {
        var locals = await RunAsync(DotnetInfo("nuget", "locals", "global-packages", "--list"), CommandTimeout);
        locals.ExitCode.Should().Be(0, locals.Describe());
        var folder = Regex.Match(locals.StdOut, @"global-packages: (?<path>.+?)\s*$", RegexOptions.Multiline).Groups["path"].Value;
        Directory.Exists(folder).Should().BeTrue("the global packages folder '{0}' holds this solution's restored packages", folder);
        this.globalPackages = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        this.offlineConfig = this.replayRoot!.Combine("nuget.offline.config");
        File.WriteAllText(this.offlineConfig, $"""
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <packageSources>
                <clear />
                <add key="global-packages" value="{System.Security.SecurityElement.Escape(this.globalPackages)}" />
              </packageSources>
              <auditSources>
                <clear />
              </auditSources>
              <fallbackPackageFolders>
                <clear />
              </fallbackPackageFolders>
            </configuration>
            """);
        var list = await RunAsync(DotnetInfo("nuget", "list", "source", "--configfile", this.offlineConfig, "--format", "Short"), CommandTimeout);
        list.ExitCode.Should().Be(0, list.Describe());
        Lines(list.StdOut).Select(l => l.Trim()).Where(l => l.Length > 0).Should().Equal([$"E {this.globalPackages}"], "the one enabled source is local: {0}", list.Describe());
    }

    [When("the {string} job of {string} replays its {string}, {string}, {string}, {string} and {string} steps on this leg, restoring and building with {string} set to that configuration, {string} and {string}")]
    public async Task WhenTheGateJobReplays(string job, string workflow, string restore, string build, string test, string verify, string check, string configProperty, string noAudit, string noLibraryPacks)
    {
        job.Should().Be(GateJob);
        workflow.Should().Be(BuildWorkflow);
        configProperty.Should().Be("-p:RestoreConfigFile");
        noAudit.Should().Be("-p:NuGetAudit=false");
        noLibraryPacks.Should().Be("-p:DisableImplicitLibraryPacksFolder=true");
        new[] { restore, build, test, verify, check }.Should().Equal(GateSteps, "the replay runs these build.yml steps, in this order");
        this.checkout.Should().NotBeNull("the clone was made first");
        this.offlineConfig.Should().NotBeNull("the cached-only NuGet configuration was written first");

        var gateJob = WorkflowJob(File.ReadAllText(Path.Combine(this.checkout!, ".github", "workflows", "build.yml")), GateJob);
        WorkflowStep(gateJob, restore).Run.Should().StartWith("dotnet restore ", "the replay adds its offline options to a dotnet restore");
        WorkflowStep(gateJob, build).Run.Should().StartWith("dotnet build ", "the build's inner restore of the product bridge gets the same options");
        var results = this.replayRoot!.Combine("TestResults");
        foreach (var name in GateSteps)
        {
            // Test time has no network (architecture 9.0): every restore, the bridge's inner one in the build included,
            // reads the global packages folder only (global properties reach the inner restore), with NuGet audit off.
            string[] offline = name == restore || name == build ? [$"{configProperty}={this.offlineConfig}", noAudit, noLibraryPacks] : [];
            this.replayed[name] = await this.RunStep(gateJob, name, results, offline);
        }
    }

    [When("the {string} job replays its {string} step on this leg for the scenario {string} of {string}")]
    public async Task WhenTheE2EJobReplays(string job, string step, string scenario, string feature)
    {
        job.Should().Be(E2EJob);
        step.Should().Be(E2EStep);
        this.checkout.Should().NotBeNull("the build-and-test job replayed first");
        var workflow = File.ReadAllText(Path.Combine(this.checkout!, ".github", "workflows", "build.yml"));
        var gateJob = WorkflowJob(workflow, GateJob);
        var e2eJob = WorkflowJob(workflow, E2EJob);

        // The e2e job restores and builds with the same commands as build-and-test, whose replay built this clone.
        foreach (var shared in new[] { "Restore dependencies", "Build" })
        {
            WorkflowStep(e2eJob, shared).Run.Should().Be(WorkflowStep(gateJob, shared).Run, "the {0} job's {1} step is build-and-test's", E2EJob, shared);
        }

        WorkflowStep(e2eJob, step).Run.Should().Contain("-p:OpaNetRunE2E=true").And.Contain("tests/OpaNet.E2E.Tests/OpaNet.E2E.Tests.csproj");

        // Narrow the step to the one scenario by its feature's stage tag and the scenario's own last tag (its ES id).
        var featureFile = Directory.GetFiles(Path.Combine(this.checkout!, "tests", "Features"), feature, SearchOption.AllDirectories)
            .Should().ContainSingle("{0} is one feature file", feature).Subject;
        var lines = File.ReadAllLines(featureFile);
        var stageTag = Regex.Match(lines[0], @"@(?<tag>stage-\S+)").Groups["tag"].Value;
        stageTag.Should().NotBeEmpty("{0} carries a stage tag", feature);
        var at = Array.FindIndex(lines, l => l.Trim() == $"Scenario: {scenario}");
        at.Should().BePositive("{0} declares the scenario '{1}'", feature, scenario);
        var scenarioTag = lines[at - 1].Trim().Split(' ').Last().TrimStart('@');
        var filter = $"TestCategory={stageTag}&TestCategory={scenarioTag}";
        this.output.WriteLine($"{E2EJob} / {step}: --filter {filter}");

        this.pg13Title = scenario;
        this.e2eResults = this.replayRoot!.Combine("e2e-TestResults");
        this.replayed[step] = await this.RunStep(e2eJob, step, this.e2eResults, ["--filter", filter]);
    }

    [Then("every replayed step concluded {string}, none cancelled")]
    public void ThenEveryStepSucceeded(string conclusion)
    {
        conclusion.Should().Be("success");
        this.replayed.Keys.Should().Equal([.. GateSteps, E2EStep]);
        foreach (var (name, run) in this.replayed)
        {
            this.output.WriteLine($"{name}: {run.Command} -> exit {run.ExitCode}");
            run.ExitCode.Should().Be(0, "{0} concluded success: {1}", name, run.Describe());
        }
    }

    [Then("the {string} step printed {string}")]
    public void ThenTheStepPrinted(string step, string text) =>
        Lines(this.replayed[step].StdOut).Should().Contain(text, this.replayed[step].Describe());

    [Then("the {string} TRX of the {string} step has {string} {string}, no other result and notExecuted {int}")]
    public void ThenTheE2ETrxHas(string project, string job, string scenario, string outcome, int notExecuted)
    {
        job.Should().Be(E2EJob);
        scenario.Should().Be(this.pg13Title);
        XNamespace ns = TrxNamespace;
        var found = Directory.GetFiles(this.e2eResults!, "*.trx", SearchOption.AllDirectories).Select(XDocument.Load)
            .Where(trx => trx.Descendants(ns + "UnitTest").Any(t => ((string?)t.Attribute("storage") ?? string.Empty).EndsWith($"{project}.dll", StringComparison.OrdinalIgnoreCase)))
            .ToList();
        var trx = found.Should().ContainSingle("one {0} TRX in {1}", project, this.e2eResults).Subject;
        var results = trx.Descendants(ns + "UnitTestResult")
            .Select(r => ((string)r.Attribute("testName")!, (string)r.Attribute("outcome")!))
            .ToList();
        this.output.WriteLine(string.Join(Environment.NewLine, results.Select(r => $"{r.Item1}: {r.Item2}")));
        results.Should().Equal([(scenario, outcome)]);
        ((int?)trx.Descendants(ns + "Counters").Single().Attribute("notExecuted")).Should().Be(notExecuted);
    }

    [Then("every project.assets.json of the replay, the product bridge's included, lists the global packages folder as its only source, read from that configuration alone, with enableAudit {string}")]
    public void ThenTheRestoreWasOffline(string enableAudit)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        static string Normal(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var solution = File.ReadAllText(Path.Combine(this.checkout!, "OpaNet.sln"));
        var projects = Regex.Matches(solution, @"^Project\([^)]*\) = ""[^""]*"", ""(?<path>[^""]+\.csproj)""", RegexOptions.Multiline)
            .Select(m => Path.GetDirectoryName(m.Groups["path"].Value.Replace('\\', Path.DirectorySeparatorChar))!).ToList();
        projects.Should().NotBeEmpty();
        foreach (var project in projects.Append(Path.Combine("tests", "bdd", "bindings", "dotnet", "OpaNet.Acceptance.ProductBridge")))
        {
            File.Exists(Path.Combine(this.checkout!, project, "obj", "project.assets.json")).Should().BeTrue("the replay restored {0}", project);
        }

        var assets = Directory.EnumerateFiles(this.checkout!, "project.assets.json", SearchOption.AllDirectories)
            .Where(p => Path.GetFileName(Path.GetDirectoryName(p)) == "obj").ToList();
        foreach (var file in assets)
        {
            var restore = JsonNode.Parse(File.ReadAllText(file))!["project"]!["restore"]!;
            restore["sources"]!.AsObject().Select(p => Normal(p.Key)).Should()
                .Equal([this.globalPackages!], (a, b) => comparer.Equals(a, b), "{0} restored from the cache only", file);
            restore["configFilePaths"]!.AsArray().Select(p => Normal((string)p!)).Should()
                .Equal([Normal(this.offlineConfig!)], (a, b) => comparer.Equals(a, b), "{0} read only the cached-only configuration", file);
            ((string?)restore["restoreAuditProperties"]?["enableAudit"]).Should().Be(enableAudit, "{0} restored without NuGet audit", file);
        }

        this.output.WriteLine($"{assets.Count} project.assets.json ({projects.Count} solution projects and the product bridge) restored from {this.globalPackages} only, NuGet audit off");
    }

    [Then("no replayed step had a gh token or a NuGet source credential, and the {string} shim logged no call")]
    public void ThenNoReplayedStepReachedGitHub(string tool)
    {
        tool.Should().Be("gh");
        this.stepTokens.Keys.Should().Equal([.. GateSteps, E2EStep]);
        foreach (var (name, tokens) in this.stepTokens)
        {
            tokens.Should().BeEmpty("{0} ran with no GitHub token", name);
        }

        this.AssertNoGhCall();
    }

    // ---------------- the recorded push run ----------------

    [Given("the {string} and {string} jobs of {string} run on {string} in {string} and neither sets continue-on-error")]
    public void GivenTheJobsRunOnAllLegs(string gateJob, string e2eJob, string workflow, string oses, string configurations)
    {
        workflow.Should().Be(BuildWorkflow);
        var text = ReadText(workflow);
        foreach (var job in new[] { gateJob, e2eJob })
        {
            var block = WorkflowJob(text, job);
            MatrixList(block, "os").Should().BeEquivalentTo(SplitList(oses), "{0} runs on every OS", job);
            MatrixList(block, "configuration").Should().BeEquivalentTo(SplitList(configurations), "{0} runs in every configuration", job);
            block.Should().NotContain("continue-on-error", "a failing {0} leg fails the workflow", job);
        }
    }

    [Given("Stage 3.7's merge commit, the newest first-parent commit of the checked-out HEAD that removes {string} from {string}")]
    public async Task GivenTheStage37Merge(string line, string file)
    {
        var log = await Git("log", "--first-parent", "-G", line, "-1", "--format=%H", "HEAD", "--", file);
        log.ExitCode.Should().Be(0, log.Describe());
        var commit = log.StdOut.Trim();
        commit.Should().MatchRegex("^[0-9a-f]{40}$", "the full history (fetch-depth: 0) has a first-parent commit changing '{0}'", line);
        var adds = Encoding.UTF8.GetString(await GitShowBytes($"{commit}:{file}")).Contains(line, StringComparison.Ordinal);
        var removes = !adds && Encoding.UTF8.GetString(await GitShowBytes($"{commit}^:{file}")).Contains(line, StringComparison.Ordinal);
        removes.Should().BeTrue(
            "Stage 3.7 (stage-h2-e2e-leg-repair, this stage's cross-stage dependency) closes stage-h2 again and so removes '{0}' from {1}; the newest first-parent commit changing it, {2}, {3}",
            line, file, commit, adds ? "adds it, so Stage 3.7 has not merged into the checked-out HEAD" : "does not remove it");
        this.pushHead = commit;
        this.output.WriteLine($"Stage 3.7's merge commit: {commit}");
    }

    [Given("the record {string} of the build.yml push run on that commit, with {string} first on PATH as a shim that only logs")]
    public void GivenThePushRecord(string directory, string tool)
    {
        directory.Should().Be(RecordDirectory);
        tool.Should().Be("gh");
        File.Exists(RepoPath($"{directory}/manifest.json")).Should().BeTrue(
            "the stage owner records the completed build.yml push run on {0} with '{1} -HeadSha {0} -Event push -RunId <run> -RequiredE2ETest \"{2}\" -RecordDirectory {3}' and commits it",
            this.pushHead, VerifierScript, PushRequired, directory);
        this.ghShim = this.WriteGhShim("record");
    }

    [When("{string} replays it with {string} that commit, {string} and {string}, requiring {string} and {string}")]
    public async Task WhenTheRecordIsReplayed(string script, string headOption, string eventOption, string recordOption, string first, string second)
    {
        script.Should().Be(VerifierScript);
        (headOption, eventOption, recordOption).Should().Be(("-HeadSha", "-Event push", "-FromRecord"));
        string.Join(',', first, second).Should().Be(PushRequired);
        this.required = [first, second];
        this.recordCheck = await this.ReplayRecord(RepoPath(RecordDirectory));
        this.output.WriteLine($"HOSTED GATE EVIDENCE: {this.recordCheck.Command} -> exit {this.recordCheck.ExitCode}\n{this.recordCheck.StdOut.TrimEnd()}");
    }

    [Then("it exits 0 {string} naming all four {string} legs and all four {string} legs {string}, none cancelled, and each e2e TRX with both scenarios {string}")]
    public void ThenTheRecordVerifies(string verified, string gateJob, string e2eJob, string conclusion, string passed)
    {
        var run = this.recordCheck!;
        run.ExitCode.Should().Be(0, run.Describe());
        var lines = VerifierLines(run);
        lines.Last().Should().Be(verified);
        var scenarios = string.Concat(this.required.Select(r => $", '{r}' {passed}"));
        foreach (var (os, cfg) in Legs())
        {
            foreach (var job in new[] { gateJob, e2eJob })
            {
                lines.Should().ContainSingle(l => l.StartsWith($"ok job '{job} ({os}, {cfg})' concluded '{conclusion}' ", StringComparison.Ordinal), run.Describe());
            }

            lines.Should().ContainSingle(l => Regex.IsMatch(l, $@"^ok e2e-results-{os}-{cfg}: .+ executed \d+, failed 0{Regex.Escape(scenarios)}$"), run.Describe());
        }
    }

    [Then("the record's manifest names event {string}, headBranch {string} and that commit")]
    public void ThenTheManifestNames(string eventName, string branch)
    {
        var manifest = JsonNode.Parse(File.ReadAllText(RepoPath($"{RecordDirectory}/manifest.json")))!;
        ((string?)manifest["event"]).Should().Be(eventName);
        ((string?)manifest["headBranch"]).Should().Be(branch);
        ((string?)manifest["headSha"]).Should().Be(this.pushHead);
        manifest["pullRequest"].Should().BeNull("a push record binds no pull request");
    }

    [Then("the gh shim logged no call")]
    public void ThenTheGhShimLoggedNoCall() => this.AssertNoGhCall();

    [When("each copy of the record below is replayed the same way")]
    public async Task WhenEachCopyIsReplayed(DataTable copies)
    {
        copies.Rows.Select(r => r["record"]).Should().BeEquivalentTo(RecordMutations.Keys, "the table lists every copy once");
        foreach (var row in copies.Rows)
        {
            var copy = this.shimRoot!.Combine($"copy-{this.copyReplays.Count + 1}");
            CopyDirectory(RepoPath(RecordDirectory), copy);
            RecordMutations[row["record"]](copy);
            this.copyReplays.Add((row, await this.ReplayRecord(copy)));
        }
    }

    [Then("each copy exits as listed, printing its line as its only finding, and no copy called gh")]
    public void ThenEachCopyExitsAsListed()
    {
        foreach (var (row, run) in this.copyReplays)
        {
            this.output.WriteLine($"{row["record"]}: exit {run.ExitCode}: {string.Join(" | ", VerifierLines(run))}");
            run.ExitCode.Should().Be(int.Parse(row["exit"], System.Globalization.CultureInfo.InvariantCulture), "{0}: {1}", row["record"], run.Describe());
            var lines = VerifierLines(run);
            lines.Should().HaveCount(2, "{0} has one finding and the verdict: {1}", row["record"], run.Describe());
            lines[0].Should().Contain(row["prints"], row["record"]);
            lines[1].Should().Be("violation");
        }

        this.AssertNoGhCall();
    }

    // ---------------- the verifier's Pester file ----------------

    [Given("{string} with {string} as a shim that replays canned run and pull-request JSON and TRX")]
    public void GivenThePesterFile(string file, string tool)
    {
        file.Should().Be(PesterFile);
        tool.Should().Be("gh");
        ReadText(file).Should().Contain("Write-Text (Join-Path $state 'bin/gh.ps1') $script:GhShim")
            .And.Contain("$env:PATH = (@(Join-Path $State 'bin') + $savedPath)", "the shim is first on PATH");
        ReadText(BuildWorkflow).Should().MatchRegex(@"Invoke-Pester [^\n]*\b" + Regex.Escape(file) + @"\b[^\n]* -CI\n", "build.yml's Pester step runs the file");
    }

    [When("Pester 5 runs it in a child pwsh")]
    public async Task WhenPesterRuns()
    {
        this.shimRoot ??= NewFixture();
        this.pesterResults = this.shimRoot.Combine("pester-results.json");
        var script = this.shimRoot.Combine("run-pester.ps1");
        File.WriteAllText(script, $$"""
            $ErrorActionPreference = 'Stop'
            Import-Module Pester -MinimumVersion 5.0
            $configuration = New-PesterConfiguration
            $configuration.Run.Path = '{{RepoPath(PesterFile)}}'
            $configuration.Run.PassThru = $true
            $configuration.Output.Verbosity = 'Detailed'
            $result = Invoke-Pester -Configuration $configuration
            $tests = @($result.Tests | ForEach-Object { [ordered]@{ name = "$($_.Block.ExpandedName) / $($_.ExpandedName)"; result = "$($_.Result)" } })
            ConvertTo-Json -Depth 3 -InputObject $tests | Set-Content -LiteralPath '{{this.pesterResults}}' -Encoding utf8
            exit $result.FailedCount
            """);
        this.pesterRun = await RunPwsh([script], []);
        this.output.WriteLine(this.pesterRun.StdOut.TrimEnd());
    }

    [Then("it exits 0 with exactly these tests, each {string}")]
    public void ThenPesterPassed(string passed, DataTable tests)
    {
        this.pesterRun!.ExitCode.Should().Be(0, this.pesterRun.Describe());
        var results = JsonNode.Parse(File.ReadAllText(this.pesterResults!))!.AsArray()
            .Select(t => ((string)t!["name"]!, (string)t["result"]!)).ToList();
        results.Should().BeEquivalentTo(tests.Rows.Select(r => (r["test"], passed)), this.pesterRun.Describe());
    }

    // ---------------- helpers ----------------

    private static IEnumerable<(string Os, string Cfg)> Legs() =>
        new[] { "ubuntu-latest", "windows-latest" }.SelectMany(os => new[] { "Debug", "Release" }.Select(cfg => (os, cfg)));

    // The verifier over a record of the push run on Stage 3.7's merge commit, offline, with the gh shim first on PATH.
    private Task<ProcessRun> ReplayRecord(string record) =>
        RunPwsh(
            [RepoPath(VerifierScript), "-HeadSha", this.pushHead!, "-Event", "push", "-RequiredE2ETest", string.Join(',', this.required), "-FromRecord", record],
            new() { ["PATH"] = ShimmedPath(this.ghShim!.Value.Bin) });

    // gh that only logs and fails, as gh (sh), gh.cmd and gh.ps1, so an absent log shows no gh ran.
    private (string Bin, string Log) WriteGhShim(string name)
    {
        this.shimRoot ??= NewFixture();
        var bin = this.shimRoot.Combine($"{name}-bin");
        Directory.CreateDirectory(bin);
        var log = Path.Combine(bin, "gh.log");
        File.WriteAllText(Path.Combine(bin, "gh.ps1"), $"Add-Content -LiteralPath '{log}' -Value (@($args) -join ' ')\nexit 9\n");
        if (OperatingSystem.IsWindows())
        {
            File.WriteAllText(Path.Combine(bin, "gh.cmd"), $"@echo %*>>\"{log}\"\r\n@exit /b 9\r\n");
        }
        else
        {
            var sh = Path.Combine(bin, "gh");
            File.WriteAllText(sh, $"#!/bin/sh\necho \"$*\" >> '{log}'\nexit 9\n");
            File.SetUnixFileMode(sh, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return (bin, log);
    }

    // PATH with the shim first; on Windows, where Process.Start resolves only gh.exe, without a folder holding one.
    private static string ShimmedPath(string bin) =>
        string.Join(Path.PathSeparator, (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(d => !OperatingSystem.IsWindows() || !File.Exists(Path.Combine(d, "gh.exe")))
            .Prepend(bin));

    private static bool IsGitHubToken(string key) =>
        TokenVariables.Contains(key, StringComparer.OrdinalIgnoreCase) || key.StartsWith("NuGetPackageSourceCredentials_", StringComparison.OrdinalIgnoreCase);

    private void AssertNoGhCall()
    {
        var log = this.ghShim!.Value.Log;
        File.Exists(log).Should().BeFalse("nothing called gh: {0}", File.Exists(log) ? File.ReadAllText(log) : string.Empty);
    }

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        }
    }

    private static byte[] Gunzip(string path)
    {
        using var source = File.OpenRead(path);
        using var gzip = new System.IO.Compression.GZipStream(source, System.IO.Compression.CompressionMode.Decompress);
        using var buffer = new MemoryStream();
        gzip.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static void Gzip(string path, byte[] bytes)
    {
        using var target = File.Create(path);
        using var gzip = new System.IO.Compression.GZipStream(target, System.IO.Compression.CompressionLevel.SmallestSize);
        gzip.Write(bytes);
    }

    private static void EditManifest(string dir, string key, string value)
    {
        var path = Path.Combine(dir, "manifest.json");
        var manifest = JsonNode.Parse(File.ReadAllText(path))!;
        manifest[key] = value;
        File.WriteAllText(path, manifest.ToJsonString());
    }

    private static List<string> VerifierLines(ProcessRun run) =>
        Lines(run.StdOut).Select(l => l.TrimEnd('\r')).Where(l => l.StartsWith(VerifierPrefix, StringComparison.Ordinal)).Select(l => l[VerifierPrefix.Length..]).ToList();

    private static Task<ProcessRun> RunPwsh(IEnumerable<string> arguments, Dictionary<string, string> environment)
    {
        var info = NewStartInfo("pwsh");
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-File" }.Concat(arguments))
        {
            info.ArgumentList.Add(arg);
        }

        foreach (var (key, value) in environment)
        {
            info.Environment[key] = value;
        }

        return RunAsync(info, VerifierTimeout);
    }

    private static ProcessStartInfo DotnetInfo(params string[] args)
    {
        var info = NewStartInfo(DotnetCommand());
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        StripRunnerEnvironment(info);
        return info;
    }

    private static TempDirFixture NewFixture()
    {
        var root = Environment.GetEnvironmentVariable(AcceptanceBinding.FsRootVariable);
        return string.IsNullOrEmpty(root) ? new TempDirFixture() : new TempDirFixture(root);
    }

    private TempRepo NewRepo(string stages, string suiteA, string suiteB)
    {
        var repo = new TempRepo(NewFixture());
        this.repos.Add(repo);
        repo.Fixture.WriteFile(StagesKey, stages.ReplaceLineEndings("\n"));
        repo.Fixture.WriteFile(Path.Combine(SuitesKey, "01-a.yml"), suiteA.ReplaceLineEndings("\n"));
        repo.Fixture.WriteFile(Path.Combine(SuitesKey, "02-b.yml"), suiteB.ReplaceLineEndings("\n"));
        repo.Snapshot();
        return repo;
    }

    // Closes an open stage of the synthetic ledger by text, so the fixture never depends on the command under test.
    private static string Close(string stages, string stageId, string closedIn)
    {
        var text = stages.ReplaceLineEndings("\n");
        var entry = text.IndexOf($"- id: {stageId}\n", StringComparison.Ordinal);
        const string open = "status: open\n    closedIn: null";
        var status = text.IndexOf(open, entry, StringComparison.Ordinal);
        return string.Concat(text[..status], $"status: closed\n    closedIn: {closedIn}", text[(status + open.Length)..]);
    }

    private void AssertStage(string stage, string status, string closedIn)
    {
        var entry = this.Repo.Stage(stage);
        entry.IsClosed.Should().Be(status == "closed", "{0} is {1}", stage, status);
        entry.ClosedIn.Should().Be(closedIn == "null" ? null : closedIn);
    }

    private static Task<ProcessRun> Suiterun(string command, TempRepo repo)
    {
        var args = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        args[0].Should().Be("suiterun");
        var dll = RepoPath($"tests/bdd/bindings/dotnet/OpaNet.Acceptance.Cli/bin/{BuildConfiguration}/{TargetFramework}/suiterun.dll");
        File.Exists(dll).Should().BeTrue("suiterun is built in {0} by this project's build-order reference", BuildConfiguration);
        var info = NewStartInfo(DotnetCommand());
        info.ArgumentList.Add(dll);
        foreach (var arg in args[1..].Concat(["--repo", repo.Fixture.Path]))
        {
            info.ArgumentList.Add(arg);
        }

        return RunAsync(info, CommandTimeout);
    }

    // One step of a build.yml job, read from the worktree's workflow, run from the worktree root with this leg's
    // configuration and the job's TestResults folder mapped into the replay fixture.
    private async Task<ProcessRun> RunStep(string job, string name, string results, IReadOnlyList<string> extraArgs)
    {
        results.Should().NotContainAny([" ", "\t", "'", "\""], "the replay substitutes the folder into the steps' command lines unquoted");
        var variables = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["env.SOLUTION_FILE"] = Regex.Match(job, @"^    env:\n(?:      .*\n)*?      SOLUTION_FILE: (?<v>\S+)$", RegexOptions.Multiline).Groups["v"].Value,
            ["matrix.configuration"] = BuildConfiguration,
        };
        variables["env.SOLUTION_FILE"].Should().NotBeEmpty("the job sets SOLUTION_FILE");
        string Expand(string text) => Regex.Replace(
            Regex.Replace(text, @"\$\{\{\s*(?<name>[\w.]+)\s*\}\}", m => variables.TryGetValue(m.Groups["name"].Value, out var v) ? v : throw new InvalidOperationException($"no value for {m.Value}")),
            @"(?<=^|[\s'""])TestResults(?=$|[\s/'""])",
            results.Replace("$", "$$", StringComparison.Ordinal),
            RegexOptions.Multiline);

        var step = WorkflowStep(job, name);
        ProcessStartInfo info;
        if (step.Run.Contains('\n'))
        {
            extraArgs.Should().BeEmpty();
            step.Shell.Should().Be("pwsh", "{0}: a multi-line step of the replay is a pwsh script", name);
            var script = this.replayRoot!.Combine($"step-{this.replayed.Count + 1}.ps1");
            File.WriteAllText(script, $"$ErrorActionPreference = 'stop'\n{Expand(step.Run)}\nif ((Test-Path -LiteralPath variable:\\LASTEXITCODE)) {{ exit $LASTEXITCODE }}\n");
            info = NewStartInfo("pwsh");
            foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-File", script })
            {
                info.ArgumentList.Add(arg);
            }
        }
        else
        {
            var words = Expand(step.Run).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            words.Should().NotContain(w => w.Contains('"') || w.Contains('\''), "{0}: a one-line step of the replay has no quoting", name);
            info = NewStartInfo(words[0] == "dotnet" ? DotnetCommand() : words[0]);
            foreach (var arg in words.Skip(1).Concat(extraArgs))
            {
                info.ArgumentList.Add(arg);
            }
        }

        info.WorkingDirectory = this.checkout!;
        StripRunnerEnvironment(info);
        info.Environment.Remove(AcceptanceBinding.FsRootVariable);

        // Each replayed step gets its own empty file-command files, as a runner step does: a nested write (NB.GV's
        // cloudBuild.setVersionVariables appends to GITHUB_ENV) lands in the replay fixture, never in the e2e job's own.
        var fileCommands = Directory.CreateDirectory(this.replayRoot!.Combine($"file-commands-{this.replayed.Count + 1}")).FullName;
        foreach (var variable in FileCommandVariables)
        {
            var file = Path.Combine(fileCommands, variable.ToLowerInvariant());
            File.WriteAllBytes(file, []);
            info.Environment[variable] = file;
        }
        foreach (var (key, value) in step.Env)
        {
            // A github.* or secrets.* value (the restore's NuGet credentials) is the runner's: the replay has no token.
            if (!Regex.IsMatch(value, @"\$\{\{\s*(github|secrets)\."))
            {
                info.Environment[key] = Expand(value);
            }
        }

        foreach (var key in info.Environment.Keys.Where(IsGitHubToken).ToList())
        {
            info.Environment.Remove(key);
        }

        info.Environment["PATH"] = ShimmedPath(this.ghShim!.Value.Bin);
        this.stepTokens[name] = [.. info.Environment.Keys.Where(IsGitHubToken)];
        var run = await RunAsync(info, ReplayTimeout);
        this.output.WriteLine($"{name}: {run.Command} -> exit {run.ExitCode}");
        return run;
    }

    // The block of a top-level job of a workflow, line endings normalized.
    private static string WorkflowJob(string workflow, string job)
    {
        var text = workflow.Replace("\r\n", "\n", StringComparison.Ordinal);
        var start = Regex.Match(text, $@"^  {Regex.Escape(job)}:\n", RegexOptions.Multiline);
        start.Success.Should().BeTrue("{0} declares the {1} job", BuildWorkflow, job);
        var end = Regex.Match(text[(start.Index + start.Length)..], @"^  \S", RegexOptions.Multiline);
        return end.Success ? text.Substring(start.Index, start.Length + end.Index) : text[start.Index..];
    }

    // The run text, shell and env of the job step with this name.
    private static (string Run, string? Shell, Dictionary<string, string> Env) WorkflowStep(string job, string name)
    {
        var start = Regex.Match(job, $@"^      - name: {Regex.Escape(name)}\n", RegexOptions.Multiline);
        start.Success.Should().BeTrue("the job has a '{0}' step", name);
        var body = job[(start.Index + start.Length)..];
        var end = Regex.Match(body, @"^ {0,6}\S", RegexOptions.Multiline);
        body = end.Success ? body[..end.Index] : body;
        var run = Regex.Match(body, @"^        run: (?<line>.+)$", RegexOptions.Multiline);
        run.Success.Should().BeTrue("the '{0}' step runs a command", name);
        var text = run.Groups["line"].Value.Trim();
        if (text == "|")
        {
            var lines = body[(run.Index + run.Length + 1)..].Split('\n').TakeWhile(l => l.Length == 0 || l.StartsWith("          ", StringComparison.Ordinal));
            text = string.Join('\n', lines.Select(l => l.Length == 0 ? l : l[10..])).TrimEnd();
        }

        var shell = Regex.Match(body, @"^        shell: (?<shell>\S+)$", RegexOptions.Multiline);
        var env = new Dictionary<string, string>(StringComparer.Ordinal);
        var envBlock = Regex.Match(body, @"^        env:\n(?<vars>(?:          .*\n)+)", RegexOptions.Multiline);
        foreach (Match variable in Regex.Matches(envBlock.Groups["vars"].Value, @"^          (?<key>\w+): (?<value>.+)$", RegexOptions.Multiline))
        {
            env[variable.Groups["key"].Value] = variable.Groups["value"].Value.Trim();
        }

        return (text, shell.Success ? shell.Groups["shell"].Value : null, env);
    }

    private static List<string> MatrixList(string workflow, string key)
    {
        var match = Regex.Match(workflow, $@"^\s*{key}:\s*\[(?<list>[^\]]*)\]", RegexOptions.Multiline);
        match.Success.Should().BeTrue("the workflow has a {0} matrix", key);
        return SplitList(match.Groups["list"].Value);
    }

    private static List<string> SplitList(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static List<string> Lines(string text) => text.ReplaceLineEndings("\n").Split('\n').ToList();

    private static List<string> Matches(string text, string pattern) =>
        Lines(text).Select(l => Regex.Match(l, pattern)).Where(m => m.Success).Select(m => m.Groups["case"].Value).ToList();

    private static string ReadText(string relative) => File.ReadAllText(RepoPath(relative)).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string RepoPath(string relative) =>
        Path.Combine([AcceptanceBinding.RepoRoot, .. relative.Split('/', StringSplitOptions.RemoveEmptyEntries)]);

    private static string DotnetCommand()
    {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        return !string.IsNullOrEmpty(host) && File.Exists(host) ? host : "dotnet";
    }

    private static Task<ProcessRun> Git(params string[] args)
    {
        var info = NewStartInfo("git");
        info.StandardOutputEncoding = new UTF8Encoding(false);
        info.ArgumentList.Add("-c");
        info.ArgumentList.Add("core.quotepath=off");
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        // Git reads the checkout only; no GitHub token reaches it.
        info.Environment.Remove("GH_TOKEN");
        info.Environment.Remove("GITHUB_TOKEN");
        return RunAsync(info, CommandTimeout);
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
    // test host's MSBuild and VSTest variables, and the ci-only, capture and journal switches, are not the job's. The
    // runner's file-command files (D-37 (c)) belong to the outer step: a child appending to them fails that step.
    private static void StripRunnerEnvironment(ProcessStartInfo info)
    {
        foreach (var name in info.Environment.Keys.Where(key =>
                     FileCommandVariables.Contains(key, StringComparer.OrdinalIgnoreCase) ||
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

    private static async Task<ProcessRun> RunAsync(ProcessStartInfo info, TimeSpan limit)
    {
        var command = $"{Path.GetFileName(info.FileName)} {string.Join(' ', info.ArgumentList.Select(a => a.Contains(' ') ? $"\"{a}\"" : a))}";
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

    private sealed record CaseInfo(string Suite, string Name, string CatalogId, List<string> Tags, List<string> Actions)
    {
        // The "<id> (<suite>/<name>)" form suiterun prints for a returned or activated case.
        public string Key => $"{this.CatalogId} ({this.Suite}/{this.Name})";
    }

    private sealed record StageInfo(string Id, bool IsClosed, string? ClosedIn, int Owes, List<string> Needs, object Entry)
    {
        public bool Provides(string action) => (bool)AcceptanceBinding.Call(this.Entry, "ProvidesAction", action)!;
    }

    private sealed record ProcessRun(string Command, int ExitCode, string StdOut, string StdErr)
    {
        public string Describe() => $"{this.Command} exited {this.ExitCode}\n{Tail(this.StdOut)}\n{Tail(this.StdErr)}";

        private static string Tail(string text) => text.Length <= 4000 ? text : text[^4000..];
    }

    private sealed class TempRepo(TempDirFixture fixture)
    {
        public TempDirFixture Fixture { get; } = fixture;

        public Dictionary<string, byte[]> Start { get; private set; } = [];

        public ProcessRun? Last { get; set; }

        public void Snapshot() => this.Start = this.ReadAll();

        public Dictionary<string, byte[]> ReadAll() =>
            Directory.GetFiles(this.Fixture.Path, "*", SearchOption.AllDirectories)
                .ToDictionary(f => Path.GetRelativePath(this.Fixture.Path, f), File.ReadAllBytes, StringComparer.Ordinal);

        // The cases of every suite, read by the ledger's own LedgerSuite (loaded from the acceptance host's output).
        public List<CaseInfo> Cases()
        {
            var cases = new List<CaseInfo>();
            foreach (var path in Directory.GetFiles(this.Fixture.Combine(SuitesKey), "*.yml").Order(StringComparer.Ordinal))
            {
                var suite = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Ledger.LedgerSuite", "Load", path)!;
                foreach (var c in (IEnumerable)AcceptanceBinding.Get(suite, "Cases")!)
                {
                    var tags = AcceptanceBinding.Get(c, "Tags")!;
                    cases.Add(new CaseInfo(
                        (string)AcceptanceBinding.Get(c, "Suite")!,
                        (string)AcceptanceBinding.Get(c, "Name")!,
                        (string)AcceptanceBinding.Get(tags, "CatalogId")!,
                        ((IEnumerable)AcceptanceBinding.Get(tags, "Tags")!).Cast<string>().ToList(),
                        ((IEnumerable)AcceptanceBinding.Get(c, "AllActions")!).Cast<string>().ToList()));
                }
            }

            return cases;
        }

        public List<StageInfo> Stages()
        {
            var ledger = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Ledger.StageLedger", "Load", this.Fixture.Combine(StagesKey))!;
            return ((IEnumerable)AcceptanceBinding.Get(ledger, "Stages")!).Cast<object>().Select(entry => new StageInfo(
                (string)AcceptanceBinding.Get(entry, "Id")!,
                (bool)AcceptanceBinding.Get(entry, "IsClosed")!,
                (string?)AcceptanceBinding.Get(entry, "ClosedIn"),
                (int)AcceptanceBinding.Get(entry, "Owes")!,
                ((IEnumerable)AcceptanceBinding.Get(entry, "Needs")!).Cast<string>().ToList(),
                entry)).ToList();
        }

        public StageInfo Stage(string id) => this.Stages().Should().ContainSingle(s => s.Id == id, "stages.yaml declares {0}", id).Subject;
    }
}
