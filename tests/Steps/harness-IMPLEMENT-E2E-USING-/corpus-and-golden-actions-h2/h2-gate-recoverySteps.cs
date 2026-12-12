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
/// detached worktree of HEAD inside a <see cref="TempDirFixture"/>. Nothing skips.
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

    private readonly IReqnrollOutputHelper output;
    private readonly List<TempRepo> repos = [];
    private readonly Dictionary<string, ProcessRun> replayed = new(StringComparer.Ordinal);

    private List<string> returned = [];
    private HashSet<string> seededActive = [];
    private string? head;
    private TempDirFixture? replayRoot;
    private string? checkout;
    private string? e2eResults;
    private string? pg13Title;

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

    [Given("this stage's PR head is the checkout's HEAD")]
    public async Task GivenThePrHead()
    {
        var rev = await Git("rev-parse", "HEAD");
        rev.ExitCode.Should().Be(0, rev.Describe());
        this.head = rev.StdOut.Trim();
        this.head.Should().MatchRegex("^[0-9a-f]{40}$");
        var dirty = await Git("status", "--porcelain", "--untracked-files=no");
        this.output.WriteLine($"HEAD {this.head}" + (dirty.StdOut.Trim().Length > 0 ? $"; uncommitted changes are not part of the replay:\n{dirty.StdOut}" : string.Empty));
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

    [When("the {string} job of {string} replays its {string}, {string}, {string}, {string} and {string} steps on this leg")]
    public async Task WhenTheGateJobReplays(string job, string workflow, string restore, string build, string test, string verify, string check)
    {
        job.Should().Be(GateJob);
        workflow.Should().Be(BuildWorkflow);
        new[] { restore, build, test, verify, check }.Should().Equal(GateSteps, "the replay runs these build.yml steps, in this order");
        this.head.Should().NotBeNull("the PR head was read first");
        this.replayRoot = NewFixture();
        this.checkout = this.replayRoot.Combine("s");
        var add = await Git("worktree", "add", "--detach", this.checkout, this.head!);
        add.ExitCode.Should().Be(0, add.Describe());

        var gateJob = WorkflowJob(File.ReadAllText(Path.Combine(this.checkout, ".github", "workflows", "build.yml")), GateJob);
        var results = this.replayRoot.Combine("TestResults");
        foreach (var name in GateSteps)
        {
            this.replayed[name] = await this.RunStep(gateJob, name, results, extraArgs: []);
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

    // ---------------- helpers ----------------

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
