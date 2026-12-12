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
/// <c>LedgerActivationTests</c> fixture, or the ledger of #167's merge read with <c>git show</c>. The gate scenario
/// replays build.yml's <c>build-and-test</c> steps and the <c>e2e</c> job's E2E step (narrowed to the PG-13 scenario) in a
/// detached worktree of HEAD inside a <see cref="TempDirFixture"/>, restoring offline from the global packages folder
/// with NuGet audit off. It then runs <c>scripts/verify-gate-legs.ps1</c>, the post-run check of all eight legs and each
/// e2e TRX, over shimmed <c>gh</c> runs (green and each kind of red), records the green one and replays the record
/// offline, and replays this stage's committed record of its real build.yml run offline, bound to the PR head that
/// suiterun's <c>HeadSha</c> resolves. No step reaches the network. Nothing skips.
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
    private const string PhaseWorkflow = ".github/workflows/e2e-corpus-and-golden-actions-h2.yml";
    private const string VerifierScript = "scripts/verify-gate-legs.ps1";
    private const string VerifierPrefix = "verify-gate-legs: ";
    private const string ShimStateVariable = "GATE_LEGS_SHIM_STATE";

    // gh: logs each argv to gh.log and serves run-list.json, run-view.json and artifacts/<name>/ from the state folder;
    // several --name values download into <dir>/<name>, as gh does, and no matching name fails. Anything else exits 9.
    private const string GhShim = """
        Set-StrictMode -Off
        $argv = @($args | ForEach-Object { "$_" })
        $state = $env:GATE_LEGS_SHIM_STATE
        Add-Content -LiteralPath (Join-Path $state 'gh.log') -Value ($argv -join ' ')
        function Get-Option([string] $Name) {
            $index = [array]::IndexOf($argv, $Name)
            if ($index -ge 0 -and $index + 1 -lt $argv.Count) { return $argv[$index + 1] }
            return $null
        }

        switch ("$($argv[0]) $($argv[1])") {
            'run list' { Get-Content -LiteralPath (Join-Path $state 'run-list.json') -Raw; exit 0 }
            'run view' { Get-Content -LiteralPath (Join-Path $state 'run-view.json') -Raw; exit 0 }
            'pr view' { Get-Content -LiteralPath (Join-Path $state 'pr-view.json') -Raw; exit 0 }
            'run download' {
                $names = @(for ($i = 0; $i -lt $argv.Count - 1; $i++) { if ($argv[$i] -ceq '--name') { $argv[$i + 1] } })
                $found = @($names | Where-Object { Test-Path -LiteralPath (Join-Path $state "artifacts/$_") })
                if ($found.Count -eq 0) { [Console]::Error.WriteLine("no artifact matches $($names -join ', ')"); exit 1 }
                foreach ($name in $found) {
                    $destination = if ($names.Count -gt 1) { Join-Path (Get-Option '--dir') $name } else { Get-Option '--dir' }
                    [void] (New-Item -ItemType Directory -Path $destination -Force)
                    Copy-Item -Path (Join-Path $state "artifacts/$name/*") -Destination $destination -Recurse
                }

                exit 0
            }
        }

        [Console]::Error.WriteLine("unexpected gh call: $($argv -join ' ')")
        exit 9
        """;

    // gh for the offline replays: any call is logged and fails, so an empty log shows no gh ran.
    private const string NoGhShim = """
        Add-Content -LiteralPath (Join-Path $env:GATE_LEGS_SHIM_STATE 'gh.log') -Value (@($args) -join ' ')
        exit 9
        """;

    private const string RecordDirectory = "tests/e2e/corpus-and-golden-actions-h2/evidence/h2-gate-recovery";
    private const string HeadShaType = "OpaNet.Acceptance.Cli.Ledger.HeadSha";
    private const int ShimPullRequest = 900;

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

    // Each shimmed run of the verifier's table: the eight green legs of ShimRun.Green, changed in one place.
    private static readonly Dictionary<string, Action<ShimRun>> ShimRuns = new(StringComparer.Ordinal)
    {
        ["eight green legs"] = _ => { },
        ["e2e (windows-latest, Release) cancelled"] = r => r.Job("e2e (windows-latest, Release)")["conclusion"] = "cancelled",
        ["build-and-test (ubuntu-latest, Debug) failed"] = r => r.Job("build-and-test (ubuntu-latest, Debug)")["conclusion"] = "failure",
        ["e2e (ubuntu-latest, Release) missing"] = r => r.View["jobs"]!.AsArray().Remove(r.Job("e2e (ubuntu-latest, Release)")),
        ["another e2e scenario failed"] = r =>
        {
            var result = r.Artifacts["e2e-results-ubuntu-latest-Release"].Descendants(XName.Get("UnitTestResult", TrxNamespace)).First();
            var other = new XElement(result);
            other.SetAttributeValue("testName", "Another scenario");
            other.SetAttributeValue("outcome", "Failed");
            result.AddAfterSelf(other);
        },
        ["an e2e TRX counts a failure"] = r =>
            r.Artifacts["e2e-results-windows-latest-Release"].Descendants(XName.Get("Counters", TrxNamespace)).Single().SetAttributeValue("failed", 1),
        ["the PG-13 scenario missing"] = r =>
        {
            foreach (var result in r.Artifacts["e2e-results-ubuntu-latest-Debug"].Descendants(XName.Get("UnitTestResult", TrxNamespace)))
            {
                result.SetAttributeValue("testName", "Another scenario");
            }
        },
        ["an e2e artifact not uploaded"] = r => r.Artifacts.Remove("e2e-results-windows-latest-Debug"),
        ["a run on another head"] = r => r.View["headSha"] = H2ClosingMerge,
        ["a push run on this head"] = r => r.View["event"] = "push",
        ["a run in progress"] = r =>
        {
            r.View["status"] = "in_progress";
            r.View["conclusion"] = string.Empty;
        },
        ["no run yet"] = r => r.List.Clear(),
    };

    // Each record of the replay table: the verifier's own record of the green shimmed run, changed in one place.
    private static readonly Dictionary<string, Action<string>> RecordMutations = new(StringComparer.Ordinal)
    {
        ["as recorded"] = _ => { },
        ["a recorded e2e TRX altered"] = dir =>
        {
            var path = Path.Combine(dir, "e2e-results-windows-latest-Debug.trx.gz");
            Gzip(path, [.. Gunzip(path), (byte)'\n']);
        },
        ["the recorded run view altered"] = dir =>
        {
            var path = Path.Combine(dir, "run-view.json");
            File.WriteAllText(path, File.ReadAllText(path).Replace("\"conclusion\":\"success\"", "\"conclusion\":\"cancelled\"", StringComparison.Ordinal));
        },
        ["a record of another head"] = dir =>
        {
            var path = Path.Combine(dir, "manifest.json");
            var manifest = JsonNode.Parse(File.ReadAllText(path))!;
            manifest["headSha"] = H2ClosingMerge;
            File.WriteAllText(path, manifest.ToJsonString());
        },
        ["no record"] = dir => Directory.Delete(dir, recursive: true),
    };

    private readonly IReqnrollOutputHelper output;
    private readonly List<TempRepo> repos = [];
    private readonly Dictionary<string, ProcessRun> replayed = new(StringComparer.Ordinal);
    private readonly List<(DataTableRow Row, ProcessRun Run, List<string> GhCalls)> verifierRuns = [];
    private readonly List<(DataTableRow Row, ProcessRun Run, List<string> GhCalls)> recordReplays = [];

    private List<string> returned = [];
    private HashSet<string> seededActive = [];
    private string? head;
    private string? checkoutHead;
    private TempDirFixture? replayRoot;
    private string? checkout;
    private string? e2eResults;
    private string? pg13Title;
    private string? globalPackages;
    private string? offlineConfig;
    private TempDirFixture? shimRoot;
    private ProcessRun? recordCheck;
    private List<string> recordGhCalls = [];
    private string? recordHead;
    private bool producerRun;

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

        if (this.checkout is not null && Directory.Exists(this.checkout))
        {
            var remove = Git("worktree", "remove", "--force", this.checkout).GetAwaiter().GetResult();
            remove.ExitCode.Should().Be(0, remove.Describe());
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

    // ---------------- the gate replay ----------------

    [Given("this stage's PR head, resolved by suiterun's {string} (never a pull_request run's merge commit), and the checkout's HEAD the replay builds")]
    public async Task GivenThePrHead(string resolver)
    {
        resolver.Should().Be("HeadSha.FromProcess");
        var rev = await Git("rev-parse", "HEAD");
        rev.ExitCode.Should().Be(0, rev.Describe());
        this.checkoutHead = rev.StdOut.Trim();
        this.head = ResolvePrHead();
        this.head.Should().MatchRegex("^[0-9a-f]{40}$", "the D-12 resolver names the PR head");
        var dirty = await Git("status", "--porcelain", "--untracked-files=no");
        this.output.WriteLine($"PR head {this.head}, checkout HEAD {this.checkoutHead}" + (dirty.StdOut.Trim().Length > 0 ? $"; uncommitted changes are not part of the replay:\n{dirty.StdOut}" : string.Empty));
    }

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

    [Given("the e2e workflow {string} runs this scenario on {string} in {string}")]
    public void GivenTheE2EWorkflow(string workflow, string oses, string configurations)
    {
        var text = ReadText(workflow);
        MatrixList(text, "os").Should().BeEquivalentTo(SplitList(oses));
        MatrixList(text, "configuration").Should().BeEquivalentTo(SplitList(configurations));
        text.Should().Contain("Category=e2e&TestCategory=phase-corpus-and-golden-actions-h2", "the workflow runs this phase's scenarios, this one included");
        text.Should().Contain("-p:OpaNetRunE2E=true").And.NotContain("continue-on-error");
    }

    [Given("its {string} job runs {string} on the head of each completed pull_request run of build.yml, requiring {string}")]
    public void GivenTheGateLegsJob(string job, string script, string scenario)
    {
        script.Should().Be(VerifierScript);
        File.Exists(RepoPath(script)).Should().BeTrue();
        var text = ReadText(PhaseWorkflow);
        var buildName = Regex.Match(ReadText(BuildWorkflow), "^name: (?<name>.+)$", RegexOptions.Multiline).Groups["name"].Value;
        text.Should().Contain($"  workflow_run:\n    workflows: [\"{buildName}\"]\n    types: [completed]\n", "the workflow runs once each build.yml run completes, never inside it");
        WorkflowJob(text, E2EJob).Should().Contain("    if: github.event_name != 'workflow_run'\n", "the scenario matrix does not rerun after build.yml");
        WorkflowJob(text, job).Should()
            .Contain("    if: github.event_name == 'workflow_run' && github.event.workflow_run.event == 'pull_request'\n")
            .And.Contain("      actions: read\n")
            .And.Contain($"pwsh {script} -Repo ${{{{ github.repository }}}} -HeadSha ${{{{ github.event.workflow_run.head_sha }}}} -RunId ${{{{ github.event.workflow_run.id }}}} -RequiredE2ETest '{scenario}'\n")
            .And.NotContain("continue-on-error");
    }

    [Given("a cached-only NuGet configuration whose one enabled source is this host's global packages folder, with no audit source")]
    public async Task GivenACachedOnlyConfiguration()
    {
        var locals = await RunAsync(DotnetInfo("nuget", "locals", "global-packages", "--list"), CommandTimeout);
        locals.ExitCode.Should().Be(0, locals.Describe());
        var folder = Regex.Match(locals.StdOut, @"global-packages: (?<path>.+?)\s*$", RegexOptions.Multiline).Groups["path"].Value;
        Directory.Exists(folder).Should().BeTrue("the global packages folder '{0}' holds this solution's restored packages", folder);
        this.globalPackages = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        this.replayRoot = NewFixture();
        this.offlineConfig = this.replayRoot.Combine("nuget.offline.config");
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
        this.checkoutHead.Should().NotBeNull("the checkout's HEAD was read first");
        this.offlineConfig.Should().NotBeNull("the cached-only NuGet configuration was written first");
        this.checkout = this.replayRoot!.Combine("s");
        var add = await Git("worktree", "add", "--detach", this.checkout, this.checkoutHead!);
        add.ExitCode.Should().Be(0, add.Describe());

        var gateJob = WorkflowJob(File.ReadAllText(Path.Combine(this.checkout, ".github", "workflows", "build.yml")), GateJob);
        WorkflowStep(gateJob, restore).Run.Should().StartWith("dotnet restore ", "the replay adds its offline options to a dotnet restore");
        WorkflowStep(gateJob, build).Run.Should().StartWith("dotnet build ", "the build's inner restore of the product bridge gets the same options");
        var results = this.replayRoot.Combine("TestResults");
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

        // The e2e job restores and builds with the same commands as build-and-test, whose replay built this worktree.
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

    [Then("the {string} TRX of the {string} step has {string} {string} and no other result")]
    public void ThenTheE2ETrxHas(string project, string job, string scenario, string outcome)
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

    [When("the post-run verifier {string} requiring {string} reads each build.yml run below on this head through a {string} shim, every e2e TRX a copy of the replay's")]
    public async Task WhenTheVerifierReadsShimmedRuns(string script, string required, string tool, DataTable runs)
    {
        script.Should().Be(VerifierScript);
        required.Should().Be(this.pg13Title);
        tool.Should().Be("gh");
        runs.Rows.Select(r => r["run"]).Should().BeEquivalentTo(ShimRuns.Keys, "the table lists every shimmed run once");
        var trx = XDocument.Load(this.E2ETrx("OpaNet.E2E.Tests"));
        this.shimRoot = NewFixture();
        var bin = this.shimRoot.Combine("bin");
        Directory.CreateDirectory(bin);
        File.WriteAllText(Path.Combine(bin, "gh.ps1"), GhShim);
        var index = 0;
        foreach (var row in runs.Rows)
        {
            var state = this.shimRoot.Combine($"run-{++index}");
            var shimmed = ShimRun.Green(this.head!, trx);
            ShimRuns[row["run"]](shimmed);
            shimmed.Write(state);
            var run = await RunPwsh(
                [RepoPath(script), "-HeadSha", this.head!, "-RequiredE2ETest", required, .. row["arguments"].Split(' ', StringSplitOptions.RemoveEmptyEntries)],
                new() { ["PATH"] = bin + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"), [ShimStateVariable] = state });
            var log = Path.Combine(state, "gh.log");
            this.verifierRuns.Add((row, run, File.Exists(log) ? [.. File.ReadAllLines(log)] : []));
            this.output.WriteLine($"{row["run"]}: {run.Command} -> exit {run.ExitCode}\n{run.StdOut.TrimEnd()}");
        }
    }

    [Then("each run exits as listed, printing its line as its only finding, and the shim saw no {string} call")]
    public void ThenEachShimmedRunExitsAsListed(string forbidden)
    {
        this.verifierRuns.Should().HaveCount(ShimRuns.Count);
        foreach (var (row, run, calls) in this.verifierRuns)
        {
            var exit = int.Parse(row["exit"], System.Globalization.CultureInfo.InvariantCulture);
            run.ExitCode.Should().Be(exit, "{0}: {1}", row["run"], run.Describe());
            calls.Should().NotBeEmpty().And.NotContain(c => c.StartsWith(forbidden, StringComparison.Ordinal), "{0}: the verifier never waits for a run", row["run"]);
            var lines = VerifierLines(run);
            if (exit == 0)
            {
                Lines(run.StdOut).Select(l => l.TrimEnd('\r')).Should().Contain(row["prints"]);
                this.AssertVerified(lines);
                continue;
            }

            lines.Last().Should().Be(exit == 1 ? "violation" : "pending", run.Describe());
            lines.SkipLast(1).Where(l => !l.StartsWith("ok ", StringComparison.Ordinal) && !Regex.IsMatch(l, "^run \\S+ on [0-9a-f]{40}$"))
                .Should().ContainSingle("{0} has one finding: {1}", row["run"], run.Describe()).Which.Should().Contain(row["prints"]);
            if (exit == 2)
            {
                calls.Should().NotContain(c => c.StartsWith("run download", StringComparison.Ordinal), "a pending run is not read further");
            }
        }
    }

    [When("the verifier records the green shimmed run of its pull request with {string}, then replays each record below with {string} through a gh that only logs")]
    public async Task WhenTheVerifierRecordsAndReplays(string recordOption, string replayOption, DataTable records)
    {
        recordOption.Should().Be("-RecordDirectory");
        replayOption.Should().Be("-FromRecord");
        records.Rows.Select(r => r["record"]).Should().BeEquivalentTo(RecordMutations.Keys, "the table lists every record once");
        var state = this.shimRoot!.Combine("record-run");
        ShimRun.Green(this.head!, XDocument.Load(this.E2ETrx("OpaNet.E2E.Tests"))).Write(state);
        var recorded = this.shimRoot.Combine("recorded");
        var record = await RunPwsh(
            [RepoPath(VerifierScript), "-HeadSha", this.head!, "-PullRequest", $"{ShimPullRequest}", "-RequiredE2ETest", this.pg13Title!, recordOption, recorded],
            new() { ["PATH"] = this.shimRoot.Combine("bin") + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"), [ShimStateVariable] = state });
        record.ExitCode.Should().Be(0, record.Describe());
        VerifierLines(record).Should().Contain($"recorded run https://github.com/smartpcr/opa-net/actions/runs/1001 of pull request #{ShimPullRequest} into '{recorded}'");
        Directory.GetFiles(recorded).Select(Path.GetFileName).Should().BeEquivalentTo(
            ["manifest.json", "run-view.json", "pr-view.json", .. Legs().Select(l => $"e2e-results-{l}.trx.gz")]);
        File.ReadAllText(Path.Combine(recorded, "run-view.json")).Should().Be(File.ReadAllText(Path.Combine(state, "run-view.json")).TrimEnd('\n'), "the record keeps gh's run view as printed");

        var index = 0;
        foreach (var row in records.Rows)
        {
            var copy = this.shimRoot.Combine($"replay-{++index}");
            CopyDirectory(recorded, copy);
            RecordMutations[row["record"]](copy);
            var (run, calls) = await this.ReplayRecord(copy, this.head!, $"replay-{index}-gh");
            this.recordReplays.Add((row, run, calls));
            this.output.WriteLine($"{row["record"]}: {run.Command} -> exit {run.ExitCode}\n{run.StdOut.TrimEnd()}");
        }
    }

    [Then("each replay exits as listed, printing its line as its only finding, and no replay called gh")]
    public void ThenEachReplayExitsAsListed()
    {
        this.recordReplays.Should().HaveCount(RecordMutations.Count);
        foreach (var (row, run, calls) in this.recordReplays)
        {
            calls.Should().BeEmpty("{0}: a replay reads the record only", row["record"]);
            var exit = int.Parse(row["exit"], System.Globalization.CultureInfo.InvariantCulture);
            run.ExitCode.Should().Be(exit, "{0}: {1}", row["record"], run.Describe());
            var lines = VerifierLines(run);
            if (exit == 0)
            {
                lines.Should().Contain(row["prints"]);
                this.AssertVerified(lines);
                continue;
            }

            lines.Last().Should().Be("violation", run.Describe());
            lines.SkipLast(1).Should().ContainSingle("{0} has one finding: {1}", row["record"], run.Describe()).Which.Should().Contain(row["prints"]);
        }
    }

    [When("the verifier replays this stage's committed record {string} with {string} through a gh that only logs, on the head its manifest names")]
    public async Task WhenTheCommittedRecordIsReplayed(string directory, string option)
    {
        directory.Should().Be(RecordDirectory);
        option.Should().Be("-FromRecord");
        var manifest = RepoPath($"{directory}/manifest.json");
        if (!File.Exists(manifest))
        {
            this.output.WriteLine($"no committed record at {directory}");
            return;
        }

        this.recordHead = (string?)JsonNode.Parse(File.ReadAllText(manifest))?["headSha"];
        this.recordHead.Should().MatchRegex("^[0-9a-f]{40}$", "the manifest names the head it recorded");
        var (run, calls) = await this.ReplayRecord(RepoPath(directory), this.recordHead!, "committed-record-gh");
        (this.recordCheck, this.recordGhCalls) = (run, calls);
        this.output.WriteLine($"HEAD-BOUND GATE EVIDENCE: record of {this.recordHead} for PR head {this.head}: {run.Command} -> exit {run.ExitCode}\n{run.StdOut.TrimEnd()}");
    }

    [Then("the record's head is this PR head, or an ancestor of it whose later commits change only the record, or the record was last changed by the squash commit of the pull request it names; only build.yml's own run on a head with no such record, the run being recorded, has none")]
    public async Task ThenTheRecordIsBoundToThisHead()
    {
        var binding = this.recordHead is null ? null : await this.RecordBinding();
        if (binding is null && InOwnBuildRun())
        {
            this.producerRun = true;
            this.output.WriteLine($"build.yml run {Environment.GetEnvironmentVariable("GITHUB_RUN_ID")} on {this.head} is the run being recorded: this leg was checked above; the gate-legs job checks all eight after the run, and {VerifierScript} -RecordDirectory records them");
            return;
        }

        binding.Should().NotBeNull(
            "the gate scenario needs the verified build.yml run of this PR head, committed under {0} by '{1} -HeadSha <pr-head> -PullRequest <n> -RequiredE2ETest \"{2}\" -RecordDirectory {0}' once that run is green on all eight legs; {3}",
            RecordDirectory, VerifierScript, this.pg13Title, this.recordHead is null ? "there is no record" : $"the record names {this.recordHead}, which is not bound to {this.head}");
        this.output.WriteLine($"record of {this.recordHead} binds PR head {this.head}: {binding}");
    }

    [Then("the replay exits 0 {string} naming the eight legs and four e2e TRX with that scenario {string}, and called no gh")]
    public void ThenTheCommittedRecordVerifies(string verified, string passed)
    {
        if (this.producerRun)
        {
            return;
        }

        passed.Should().Be("Passed");
        this.recordCheck.Should().NotBeNull("the committed record was replayed");
        var run = this.recordCheck!;
        this.recordGhCalls.Should().BeEmpty("the replay is offline");
        run.ExitCode.Should().Be(0, run.Describe());
        VerifierLines(run).Last().Should().Be(verified);
        this.AssertVerified(VerifierLines(run));
    }

    // ---------------- helpers ----------------

    private static IEnumerable<string> Legs() =>
        new[] { "ubuntu-latest", "windows-latest" }.SelectMany(os => new[] { "Debug", "Release" }.Select(cfg => $"{os}-{cfg}"));

    // The verifier over a record, with a gh first on PATH that only logs; returns the run and the gh calls it logged.
    private async Task<(ProcessRun Run, List<string> Calls)> ReplayRecord(string record, string headSha, string name)
    {
        this.shimRoot ??= NewFixture();
        var bin = this.shimRoot.Combine($"{name}-bin");
        Directory.CreateDirectory(bin);
        File.WriteAllText(Path.Combine(bin, "gh.ps1"), NoGhShim);
        var run = await RunPwsh(
            [RepoPath(VerifierScript), "-HeadSha", headSha, "-RequiredE2ETest", this.pg13Title!, "-FromRecord", record],
            new() { ["PATH"] = bin + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"), [ShimStateVariable] = bin });
        var log = Path.Combine(bin, "gh.log");
        return (run, File.Exists(log) ? [.. File.ReadAllLines(log)] : []);
    }

    // How the committed record binds this PR head, or null when it does not.
    private async Task<string?> RecordBinding()
    {
        if (this.recordHead == this.head)
        {
            return "the record is of this PR head";
        }

        var ancestor = await Git("merge-base", "--is-ancestor", this.recordHead!, this.head!);
        if (ancestor.ExitCode == 0)
        {
            var diff = await Git("diff", "--name-only", this.recordHead!, this.head!);
            diff.ExitCode.Should().Be(0, diff.Describe());
            var changed = Lines(diff.StdOut).Where(l => l.Length > 0).ToList();
            if (changed.Count > 0 && changed.All(p => p.StartsWith(RecordDirectory + "/", StringComparison.Ordinal)))
            {
                return $"the record's head is an ancestor whose later commits change only {RecordDirectory}";
            }
        }

        var pullRequest = (int?)JsonNode.Parse(File.ReadAllText(RepoPath($"{RecordDirectory}/manifest.json")))?["pullRequest"];
        var last = await Git("log", "-1", "--format=%H %s", this.head!, "--", RecordDirectory);
        last.ExitCode.Should().Be(0, last.Describe());
        return pullRequest > 0 && last.StdOut.TrimEnd().EndsWith($" (#{pullRequest})", StringComparison.Ordinal)
            ? $"the record was last changed by {last.StdOut.Trim()}, the squash merge of pull request #{pullRequest}"
            : null;
    }

    private static bool InOwnBuildRun()
    {
        var name = Regex.Match(ReadText(BuildWorkflow), "^name: (?<name>.+)$", RegexOptions.Multiline).Groups["name"].Value.Trim();
        return Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true"
            && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GITHUB_RUN_ID"))
            && Environment.GetEnvironmentVariable("GITHUB_WORKFLOW") == name;
    }

    // suiterun's D-12 resolver, loaded from its build output: the pull_request head, else GITHUB_SHA, else git HEAD.
    private static string? ResolvePrHead()
    {
        var dll = RepoPath($"tests/bdd/bindings/dotnet/OpaNet.Acceptance.Cli/bin/{BuildConfiguration}/{TargetFramework}/suiterun.dll");
        File.Exists(dll).Should().BeTrue("suiterun is built in {0} by this project's build-order reference", BuildConfiguration);
        var context = new System.Runtime.Loader.AssemblyLoadContext("h2-gate-recovery-headsha", isCollectible: true);
        try
        {
            var method = context.LoadFromAssemblyPath(dll).GetType(HeadShaType, throwOnError: true)!.GetMethod("FromProcess", BindingFlags.Public | BindingFlags.Static)!;
            return (string?)method.Invoke(null, null);
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
        finally
        {
            context.Unload();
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

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        }
    }

    private void AssertVerified(List<string> lines)
    {
        lines.Last().Should().Be("verified");
        lines.Where(l => Regex.IsMatch(l, @"^ok job '(build-and-test|e2e) \((ubuntu|windows)-latest, (Debug|Release)\)' concluded 'success'")).Should().HaveCount(8);
        lines.Where(l => Regex.IsMatch(l, @"^ok e2e-results-(ubuntu|windows)-latest-(Debug|Release): .+ executed \d+, failed 0, '" + Regex.Escape(this.pg13Title!) + "' Passed$"))
            .Should().HaveCount(4);
    }

    private static List<string> VerifierLines(ProcessRun run) =>
        Lines(run.StdOut).Select(l => l.TrimEnd('\r')).Where(l => l.StartsWith(VerifierPrefix, StringComparison.Ordinal)).Select(l => l[VerifierPrefix.Length..]).ToList();

    private string E2ETrx(string project)
    {
        XNamespace ns = TrxNamespace;
        return Directory.GetFiles(this.e2eResults!, "*.trx", SearchOption.AllDirectories)
            .Where(f => XDocument.Load(f).Descendants(ns + "UnitTest").Any(t => ((string?)t.Attribute("storage") ?? string.Empty).EndsWith($"{project}.dll", StringComparison.OrdinalIgnoreCase)))
            .Should().ContainSingle("one {0} TRX in {1}", project, this.e2eResults).Subject;
    }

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
        foreach (var (key, value) in step.Env)
        {
            // A github.* or secrets.* value (the restore's NuGet credentials) is the runner's own: inherited.
            if (!Regex.IsMatch(value, @"\$\{\{\s*(github|secrets)\."))
            {
                info.Environment[key] = Expand(value);
            }
        }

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
    // test host's MSBuild and VSTest variables, and the ci-only, capture and journal switches, are not the job's.
    private static void StripRunnerEnvironment(ProcessStartInfo info)
    {
        foreach (var name in info.Environment.Keys.Where(key =>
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

    // One build.yml run served by the gh shim: the run list, the run view with its jobs, and the e2e-results artifacts.
    private sealed class ShimRun
    {
        private ShimRun(JsonObject view, JsonArray list, JsonObject pullRequest)
        {
            this.View = view;
            this.List = list;
            this.PullRequest = pullRequest;
        }

        public JsonObject View { get; }

        public JsonArray List { get; }

        public JsonObject PullRequest { get; }

        public Dictionary<string, XDocument> Artifacts { get; } = new(StringComparer.Ordinal);

        public static ShimRun Green(string head, XDocument trx)
        {
            const string url = "https://github.com/smartpcr/opa-net/actions/runs/1001";
            var jobs = new JsonArray();
            var number = 0;
            var legs = new[] { "ubuntu-latest", "windows-latest" }.SelectMany(os => new[] { "Debug", "Release" }.Select(cfg => (os, cfg))).ToList();
            foreach (var prefix in new[] { GateJob, E2EJob })
            {
                foreach (var (os, cfg) in legs)
                {
                    jobs.Add(new JsonObject { ["name"] = $"{prefix} ({os}, {cfg})", ["status"] = "completed", ["conclusion"] = "success", ["url"] = $"{url}/job/{++number}" });
                }
            }

            jobs.Add(new JsonObject { ["name"] = "playwright", ["status"] = "completed", ["conclusion"] = "success", ["url"] = $"{url}/job/{++number}" });
            var view = new JsonObject { ["databaseId"] = 1001, ["status"] = "completed", ["conclusion"] = "success", ["url"] = url, ["headSha"] = head, ["event"] = "pull_request", ["workflowName"] = "Build, Test, and Publish Package", ["jobs"] = jobs };
            var list = new JsonArray(new JsonObject { ["databaseId"] = 1001, ["status"] = "completed", ["conclusion"] = "success", ["url"] = url, ["headSha"] = head });
            var run = new ShimRun(view, list, new JsonObject { ["number"] = ShimPullRequest, ["headRefOid"] = head, ["url"] = $"https://github.com/smartpcr/opa-net/pull/{ShimPullRequest}" });
            foreach (var (os, cfg) in legs)
            {
                run.Artifacts[$"e2e-results-{os}-{cfg}"] = new XDocument(trx);
            }

            return run;
        }

        public JsonObject Job(string name) => this.View["jobs"]!.AsArray().Select(j => j!.AsObject()).Single(j => (string?)j["name"] == name);

        public void Write(string directory)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "run-view.json"), this.View.ToJsonString());
            File.WriteAllText(Path.Combine(directory, "run-list.json"), this.List.ToJsonString());
            File.WriteAllText(Path.Combine(directory, "pr-view.json"), this.PullRequest.ToJsonString());
            foreach (var (name, trx) in this.Artifacts)
            {
                var folder = Path.Combine(directory, "artifacts", name);
                Directory.CreateDirectory(folder);
                trx.Save(Path.Combine(folder, $"{name}.trx"));
            }
        }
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
