// -----------------------------------------------------------------------
// <copyright file="closing-pr-number-correctionSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.story_close_out;

using System.Collections;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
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
/// Step definitions for <c>closing-pr-number-correction.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "Story
/// Close-Out", Stage 8.2 Closing PR Number Correction, D-51, D-54). The repo-tree scenarios read the recovery candidate,
/// its first parent and its pull request's first-parent commits with <c>git</c> and parse each commit's ledger and suites
/// with the built <c>OpaNet.Acceptance</c> ledger; the ownership scenario runs the built <c>suiterun</c> and the built
/// <c>OpaNet.Acceptance.UnitTest</c> (<c>--no-build</c>) over the checkout. The CI scenarios replay the committed records of
/// the recovery head's completed <c>pull_request</c> run offline with <c>verify-gate-legs.ps1 -FromRecord</c> and
/// <c>verify-acceptance-run.ps1 -Selection ci-only</c>. The D-54 scenario reads the stage worktree's <c>.forge</c> files.
/// Nothing is skipped; a hosted leg reports the D-54 scenario Inconclusive because it has no <c>.forge</c> folder.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class ClosingPrNumberCorrectionSteps
{
    private const string FeatureTitle = "story_close_out_closing_pr_number_correction";
    private const string StagesFile = "tests/bdd/stages.yaml";
    private const string SuitesFolder = "tests/bdd/suites";
    private const string BindingsDirectory = "tests/bdd/bindings/dotnet";
    private const string UnitTestProject = "OpaNet.Acceptance.UnitTest";
    private const string MsTestAssembly = "OpaNet.Acceptance.MsTest.dll";
    private const string E2EProjectName = "OpaNet.E2E.Tests";
    private const string JournalVariable = "OPANET_ACCEPTANCE_JOURNAL";
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private const string FullRunFolder = ".forge/e2e-full";
    private const string GateLegsSchema = "opanet.gate-legs-record/v1";
    private const string ProcessRecordSchema = "opanet.acceptance-process-record/v1";
    private const string UnboundReader = "No gate scenario of the E2E suite is left unbound";
    private const string ReplayReader = "No gating scenario replays a record of a run that contains it";

    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromMinutes(20);
    private static readonly Regex PullRequestSuffix = new(@"\(#(?<n>\d+)\)\s*$", RegexOptions.CultureInvariant);
    private static readonly Regex HarnessStage = new(@"^stage-h\d+$", RegexOptions.CultureInvariant);
    private static readonly Regex MoveRow = new(@"^\|\s*(?<id>[A-Z]+-\d{3})\s+\((?<suite>\d{2})\)\s*\|\s*(?<was>H\d)\s*\|\s*(?<now>PG-\d+)\s*\|", RegexOptions.CultureInvariant);
    private static readonly Lazy<Task<Candidate>> CandidateCommit = new(FindCandidateAsync, LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly ConcurrentDictionary<string, object> ParsedBlobs = new(StringComparer.Ordinal);

    // The D-54 commands (a) and (b), each as the draft must name it.
    private static readonly string FullRunCommand =
        $"dotnet test tests/{E2EProjectName}/{E2EProjectName}.csproj -p:OpaNetRunE2E=true --filter \"FullyQualifiedName!~NoGateScenarioOfTheE2ESuiteIsLeftUnbound&FullyQualifiedName!~NoGatingScenarioReplaysARecordOfARunThatContainsIt\" --logger \"trx;LogFileName=e2e-full.trx\" --results-directory .forge/e2e-full";

    private static readonly string PostRunCommand =
        $"dotnet test tests/{E2EProjectName}/{E2EProjectName}.csproj -p:OpaNetRunE2E=true --no-build --filter \"FullyQualifiedName~NoGateScenarioOfTheE2ESuiteIsLeftUnbound|FullyQualifiedName~NoGatingScenarioReplaysARecordOfARunThatContainsIt\" --logger \"trx;LogFileName=e2e-post.trx\" --results-directory .forge/trx/e2e-post";

    private readonly IReqnrollOutputHelper output;
    private readonly TestContext testContext;
    private readonly List<TempDirFixture> fixtures = [];

    // Scenario 1 and 3: the candidate and the snapshots read at commits.
    private Candidate? candidate;
    private List<string> diffLines = [];
    private List<string> diffFiles = [];
    private List<(string Commit, LedgerSnapshot Snapshot)> snapshots = [];
    private string? pullHead;

    // Scenario 2: the ledger tool, the guard tests and the tree before them.
    private Dictionary<string, string>? treeBefore;
    private ProcessRun? ledgerCheck;
    private List<(string Stage, ProcessRun Run)> reports = [];
    private ProcessRun? guardRun;
    private List<(string Name, string Outcome, string? Message)> guardResults = [];

    // Scenario 4: the D-54 files.
    private bool insideFullRun;
    private DateTime recordedStart;
    private string? fullTrx;
    private string? postTrx;
    private string? draft;

    // Scenario 5 and 6: the records.
    private string? recordDirectory;
    private JsonObject? gateManifest;
    private JsonObject? gateRunView;
    private ProcessRun? replay;
    private JsonObject? processManifest;
    private JsonObject? processRunView;
    private Dictionary<string, string> processResults = new(StringComparer.Ordinal);
    private Dictionary<string, (ProcessRun Run, JsonObject? Verification)> processVerifications = new(StringComparer.Ordinal);

    public ClosingPrNumberCorrectionSteps(IReqnrollOutputHelper output, TestContext testContext)
    {
        this.output = output;
        this.testContext = testContext;
    }

    private static string RepoRoot => AcceptanceBinding.RepoRoot;

    private static string BuildConfiguration { get; } =
        typeof(ClosingPrNumberCorrectionSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
        ?? throw new InvalidOperationException("The test assembly records no build configuration.");

    private static string TargetFramework => new DirectoryInfo(AppContext.BaseDirectory).Name;

    // GitHub Actions or Azure Pipelines, whose checkouts have no .forge folder.
    private static string? HostedLeg =>
        Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" ? "GitHub Actions"
        : string.Equals(Environment.GetEnvironmentVariable("TF_BUILD"), "True", StringComparison.OrdinalIgnoreCase) ? "Azure Pipelines"
        : null;

    [AfterScenario]
    public void Cleanup()
    {
        foreach (var fixture in this.fixtures)
        {
            fixture.Dispose();
        }
    }

    // ---------------- Corrected identities retain the original authorized closures ----------------

    [Given("the recovery candidate, the first-parent commit of this checkout that wrote {string} to {string}")]
    public async Task GivenTheRecoveryCandidate(string line, string file)
    {
        line.Should().Be("closedIn: pr-183");
        file.Should().Be(StagesFile);
        this.candidate = await CandidateCommit.Value;
        this.output.WriteLine($"recovery candidate {this.candidate.Sha} ({this.candidate.Subject}), first parent {this.candidate.FirstParent}, pull request #{this.candidate.PullRequest}");
    }

    [When(@"^its ledger is read and its ""([^""]*)"" and ""([^""]*)"" are diffed against its first parent, origin/main before it$")]
    public async Task WhenTheCandidateIsDiffed(string stages, string suites)
    {
        stages.Should().Be(StagesFile);
        suites.Should().Be(SuitesFolder);
        var c = this.candidate!;
        this.diffFiles = Lines(await Git("diff", "--name-only", c.FirstParent, c.Sha, "--", stages, suites));
        this.diffLines = Lines(await Git("diff", "--unified=0", "--no-color", c.FirstParent, c.Sha, "--", stages, suites))
            .Where(l => (l.StartsWith('+') || l.StartsWith('-')) && !l.StartsWith("+++", StringComparison.Ordinal) && !l.StartsWith("---", StringComparison.Ordinal))
            .ToList();
        this.output.WriteLine($"git diff {c.FirstParent[..7]} {c.Sha[..7]}: {string.Join(", ", this.diffFiles)}");
        foreach (var l in this.diffLines)
        {
            this.output.WriteLine("  " + l);
        }
    }

    [Then("the checkout's ledger has these stages closed under these closedIn values, each naming the pull request whose first-parent merge commit wrote the stage's closedIn line before the candidate")]
    public async Task ThenTheStagesAreClosedUnderTheirOriginalPullRequests(DataTable table)
    {
        var c = this.candidate!;
        var head = LedgerSnapshot.FromCheckout();
        var before = await LedgerSnapshot.AtCommitAsync(c.FirstParent);
        foreach (var row in table.Rows)
        {
            var id = row["stage"];
            var closedIn = row["closedIn"];
            var stage = head.Stage(id);
            stage.IsClosed.Should().BeTrue("{0} stays closed", id);
            stage.ClosedIn.Should().Be(closedIn, "{0} keeps its authorized closing identity", id);

            // The commit that wrote the stage's closedIn line as it stood before the candidate, on the first-parent chain.
            var original = before.Stage(id).ClosedIn;
            original.Should().NotBeNullOrEmpty("{0} was closed before the candidate", id);
            var writer = Lines(await Git("log", "--first-parent", "-G", $"closedIn: {original}", "-1", "--format=%H%x09%s", c.FirstParent, "--", StagesFile)).Single();
            var sha = writer.Split('\t')[0];
            var subject = writer[(sha.Length + 1)..];
            sha.Should().StartWith(row["writer"], "{0}'s {1} line was written by {2}", id, original, row["writer"]);
            var number = PullRequestSuffix.Match(subject);
            number.Success.Should().BeTrue("the first-parent merge commit {0} names its pull request: {1}", sha[..7], subject);
            ("pr-" + number.Groups["n"].Value).Should().Be(closedIn, "{0} is closed under the pull request whose merge commit {1} wrote its closedIn line", id, sha[..7]);
            this.output.WriteLine($"{id}: closedIn {stage.ClosedIn}; before the candidate {original}, written by {sha[..7]} ({subject})");
        }
    }

    [Then("the diff changes exactly two lines, {string} from {string} to {string} and {string} from {string} to {string}")]
    public async Task ThenTheDiffChangesExactlyTwoLines(string firstStage, string firstFrom, string firstTo, string secondStage, string secondFrom, string secondTo)
    {
        this.diffFiles.Should().Equal([StagesFile], "the correction changes only the ledger");
        this.diffLines.Select(l => l.TrimEnd()).Should().BeEquivalentTo(
            [$"-    {firstFrom}", $"+    {firstTo}", $"-    {secondFrom}", $"+    {secondTo}"],
            options => options.WithStrictOrdering(),
            "the candidate's only changes are the two corrected closedIn lines");

        // Each changed line belongs to the named stage: the closest "- id:" above it in each version.
        var c = this.candidate!;
        var before = (await Git("show", $"{c.FirstParent}:{StagesFile}")).ReplaceLineEndings("\n").Split('\n');
        var after = (await Git("show", $"{c.Sha}:{StagesFile}")).ReplaceLineEndings("\n").Split('\n');
        foreach (var (stage, from, to) in new[] { (firstStage, firstFrom, firstTo), (secondStage, secondFrom, secondTo) })
        {
            OwningStage(before, from).Should().Be(stage, "{0} is {1}'s line before the candidate", from, stage);
            OwningStage(after, to).Should().Be(stage, "{0} is {1}'s line in the candidate", to, stage);
        }
    }

    [Then("the diff changes no file under {string}")]
    public void ThenTheDiffChangesNoSuite(string folder)
    {
        folder.Should().Be(SuitesFolder);
        this.diffFiles.Where(f => f.StartsWith(folder + "/", StringComparison.Ordinal)).Should().BeEmpty("the correction changes no suite tag");
    }

    // ---------------- The correction preserves ownership and provider closure ----------------

    [Given("the candidate's {string} and {string}, and the acceptance assemblies built from this checkout")]
    public void GivenTheCandidateLedgerAndAssemblies(string stages, string suites)
    {
        File.Exists(RepoPath(stages)).Should().BeTrue("{0} is checked out", stages);
        Directory.Exists(RepoPath(suites)).Should().BeTrue("{0} is checked out", suites);
        File.Exists(SuiterunDll).Should().BeTrue("suiterun is built in {0} by this project's build-order reference", BuildConfiguration);
        File.Exists(Path.Combine(AcceptanceBinding.OutputDirectory, $"{UnitTestProject}.dll")).Should().BeTrue("{0} is built in {1}", UnitTestProject, BuildConfiguration);
        this.treeBefore = HashTree("tests/bdd", RepoPath(BindingsDirectory));
    }

    [When("the built {string} runs")]
    public async Task WhenLedgerCheckRuns(string command)
    {
        command.Should().Be("suiterun ledger check");
        this.ledgerCheck = await Suiterun("ledger", "check");
    }

    [When("the built {string} runs for each of {string}")]
    public async Task WhenLedgerReportRunsForEachStage(string command, string stages)
    {
        command.Should().Be("suiterun ledger report --stage <stage>");
        foreach (var stage in SplitList(stages))
        {
            this.reports.Add((stage, await Suiterun("ledger", "report", "--stage", stage)));
        }
    }

    [When("the built {string} runs filtered to {string}")]
    public async Task WhenTheGuardTestsRun(string project, string testClass)
    {
        project.Should().Be(UnitTestProject);
        var fixture = this.NewFixture();
        var results = Directory.CreateDirectory(fixture.Combine("results")).FullName;
        var fsRoot = Directory.CreateDirectory(fixture.Combine("fsroot")).FullName;

        // A FullyQualifiedName filter has no positive TestCategory predicate, so the project's default filter is ANDed with it.
        var info = TestStartInfo(RepoPath($"{BindingsDirectory}/{project}/{project}.csproj"), "guard", results);
        info.ArgumentList.Add("--filter");
        info.ArgumentList.Add($"FullyQualifiedName~{testClass}");
        info.Environment[JournalVariable] = Path.Combine(results, "acceptance-executed.jsonl");
        info.Environment[AcceptanceBinding.FsRootVariable] = fsRoot;
        this.guardRun = await RunAsync(info, ProcessTimeout);
        this.output.WriteLine(this.guardRun.Describe());
        this.guardResults = ResultsWithClass(FindTrx(results, $"{project}.dll"))
            .Where(r => r.Class.EndsWith("." + testClass, StringComparison.Ordinal))
            .Select(r => (r.Name, r.Outcome, r.Message))
            .ToList();
    }

    [Then("ledger check exits {int} and reports {string}")]
    public void ThenLedgerCheckReports(int exitCode, string errors)
    {
        this.ledgerCheck!.ExitCode.Should().Be(exitCode, this.ledgerCheck.Describe());
        this.ledgerCheck.StdOut.Should().MatchRegex($@"ledger check: \d+ case\(s\) in \d+ suite\(s\), {Regex.Escape(errors)}", this.ledgerCheck.Describe());
    }

    [Then("every {string} result is {string}, {string} among them")]
    public void ThenEveryGuardTestPasses(string testClass, string outcome, string required)
    {
        this.guardRun!.ExitCode.Should().Be(0, this.guardRun.Describe());
        this.guardResults.Should().NotBeEmpty("the run executes {0}", testClass);
        this.guardResults.Where(r => r.Outcome != outcome).Select(r => $"{r.Name}: {r.Outcome}: {r.Message}").Should().BeEmpty("every {0} test is {1}", testClass, outcome);
        this.guardResults.Should().ContainSingle(r => r.Name == required, "{0} runs once", required);
        this.output.WriteLine($"{testClass}: {this.guardResults.Count} test(s) {outcome}, {required} among them");
    }

    [Then("the {int} cases tagged with a harness stage are all {string}: {int} carry {string} and exactly {string} carry {string}")]
    public void ThenTheOwedCasesAreActive(int owed, string active, int gateCount, string gate, string ciOnlyIds, string ciOnly)
    {
        var snapshot = LedgerSnapshot.FromCheckout();
        var cases = snapshot.HarnessCases();
        cases.Should().HaveCount(owed, "the harness stages owe {0} cases", owed);
        cases.Where(c => !c.Tags.Contains(active)).Select(c => c.Key).Should().BeEmpty("every owed case is {0}", active);
        cases.Count(c => c.Tags.Contains(gate)).Should().Be(gateCount, "{0} owed cases run on the gate", gateCount);
        cases.Where(c => c.Tags.Contains(ciOnly)).Select(c => c.CatalogId).Should().BeEquivalentTo(SplitList(ciOnlyIds), "exactly these owed cases are {0}", ciOnly);
        this.output.WriteLine($"{cases.Count} owed case(s): {cases.Count(c => c.Tags.Contains(gate))} {gate}, {string.Join(", ", cases.Where(c => c.Tags.Contains(ciOnly)).Select(c => c.CatalogId))} {ciOnly}");
    }

    [Then("each of the {int} cases of the HC-23 move table in {string} is {string} in its product stage, which is not closed, and no case of it is {string} in its old harness stage")]
    public void ThenTheMovedCasesStayPending(int count, string document, string pending, string active)
    {
        var rows = File.ReadLines(RepoPath(document)).Select(l => MoveRow.Match(l)).Where(m => m.Success).ToList();
        rows.Should().HaveCount(count, "{0} lists the {1} moves of HC-23", document, count);
        var snapshot = LedgerSnapshot.FromCheckout();
        foreach (var row in rows)
        {
            var id = row.Groups["id"].Value;
            var product = "stage-" + row.Groups["now"].Value.ToLowerInvariant();
            var harness = "stage-" + row.Groups["was"].Value.ToLowerInvariant();
            var cases = snapshot.Cases.Where(c => c.CatalogId == id && c.File.StartsWith(row.Groups["suite"].Value + "-", StringComparison.Ordinal)).ToList();
            cases.Should().NotBeEmpty("suite {0} declares {1}", row.Groups["suite"].Value, id);
            cases.Should().Contain(c => c.Tags.Contains(pending) && c.Tags.Contains(product) && !c.Tags.Contains(active), "{0} is {1} in {2}", id, pending, product);
            cases.Where(c => c.Tags.Contains(harness)).Select(c => c.Key).Should().BeEmpty("{0} left {1}", id, harness);
            cases.Where(c => c.Tags.Contains(active)).Select(c => c.Key).Should().BeEmpty("no case of {0} is {1}", id, active);
            snapshot.Stage(product).IsClosed.Should().BeFalse("{0} still owes {1}", product, id);
            this.output.WriteLine($"{id}: {pending} in {product} (was {harness})");
        }
    }

    [Then("the harness stages still owe, each the number of cases tagged with it")]
    public void ThenTheHarnessStagesOwe(DataTable table)
    {
        var snapshot = LedgerSnapshot.FromCheckout();
        foreach (var row in table.Rows)
        {
            var id = row["stage"];
            var owes = int.Parse(row["owes"], CultureInfo.InvariantCulture);
            snapshot.Stage(id).Owes.Should().Be(owes, "stages.yaml: {0} owes {1}", id, owes);
            snapshot.Cases.Count(c => c.Tags.Contains(id)).Should().Be(owes, "{0} owes the number of cases tagged with it", id);
        }
    }

    [Then("each ledger report prints {string}, and GuardRules.ActiveProvidersClosed over the checkout reports none")]
    public void ThenNoProviderViolations(string clean)
    {
        this.reports.Should().NotBeEmpty();
        foreach (var (stage, run) in this.reports)
        {
            run.ExitCode.Should().Be(0, run.Describe());
            run.StdOut.Should().Contain($"HC-26 preflight of {stage} (", run.Describe());
            run.StdOut.ReplaceLineEndings("\n").Split('\n').Should().Contain($"  {clean}", "the HC-26 preflight of {0} reports {1}", stage, clean);
        }

        var paths = Directory.GetFiles(RepoPath(SuitesFolder), "*.yml").Order(StringComparer.Ordinal).ToList();
        var suites = Array.CreateInstance(AcceptanceBinding.Type("OpaNet.Acceptance.Ledger.LedgerSuite"), paths.Count);
        for (var i = 0; i < paths.Count; i++)
        {
            suites.SetValue(AcceptanceBinding.CallStatic("OpaNet.Acceptance.Ledger.LedgerSuite", "Load", paths[i]), i);
        }

        var ledger = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Ledger.StageLedger", "Load", RepoPath(StagesFile))!;
        var errors = ((IEnumerable)AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.GuardRules", "ActiveProvidersClosed", suites, ledger)!)
            .Cast<object?>().Select(e => (string)e!).ToList();
        errors.Should().BeEmpty("HC-26: every action an active case uses is provided by a closed stage");
        this.output.WriteLine($"HC-26: {this.reports.Count} report(s) with no violations; GuardRules.ActiveProvidersClosed over {paths.Count} suite(s): 0 error(s)");
    }

    [Then("no run changed a file under {string}")]
    public void ThenNoRunChangedTheTree(string folder)
    {
        folder.Should().Be("tests/bdd");
        HashTree(folder, RepoPath(BindingsDirectory)).Should().Equal(this.treeBefore!, "the ledger tool and the guard tests only read the checkout");
    }

    // ---------------- No correction iteration publishes a reversal-only state ----------------

    [Given(@"^the correction candidate's first-parent commits not already in origin/main: those of its pull request's head not reachable from the candidate's first parent, and the candidate itself$")]
    public async Task GivenTheCorrectionCommits()
    {
        this.candidate = await CandidateCommit.Value;
        var c = this.candidate;
        this.pullHead = await PullRequestHead(c.PullRequest);
        var commits = Lines(await Git("rev-list", "--first-parent", this.pullHead, "^" + c.FirstParent));
        commits.Should().NotBeEmpty("the pull request's head has commits not in its base");
        commits.Should().Contain(this.pullHead);
        commits.Add(c.Sha);
        this.snapshots = commits.Select(sha => (sha, (LedgerSnapshot)null!)).ToList();
        foreach (var sha in commits)
        {
            this.output.WriteLine($"  {(await Git("log", "-1", "--format=%h %s", sha)).Trim()}");
        }
    }

    [When("{string} and every {string} at each of those commits are parsed with the built ledger")]
    public async Task WhenEachCommitIsParsed(string stages, string suites)
    {
        stages.Should().Be(StagesFile);
        suites.Should().Be(SuitesFolder + "/*.yml");
        for (var i = 0; i < this.snapshots.Count; i++)
        {
            this.snapshots[i] = (this.snapshots[i].Commit, await LedgerSnapshot.AtCommitAsync(this.snapshots[i].Commit));
        }
    }

    [Then("every one keeps {string} to {string} closed, each with a {string} closedIn")]
    public void ThenEveryCommitKeepsTheHarnessClosed(string first, string last, string pattern)
    {
        pattern.Should().Be("pr-<n>");
        var from = int.Parse(first["stage-h".Length..], CultureInfo.InvariantCulture);
        var to = int.Parse(last["stage-h".Length..], CultureInfo.InvariantCulture);
        foreach (var (commit, snapshot) in this.snapshots)
        {
            for (var n = from; n <= to; n++)
            {
                var stage = snapshot.Stage($"stage-h{n}");
                stage.IsClosed.Should().BeTrue("stage-h{0} is closed at {1}", n, commit[..7]);
                stage.ClosedIn.Should().MatchRegex(@"^pr-\d+$", "stage-h{0} has a closing identity at {1}", n, commit[..7]);
            }

            this.output.WriteLine($"{commit[..7]}: {string.Join(", ", Enumerable.Range(from, to - from + 1).Select(n => $"stage-h{n} {snapshot.Stage($"stage-h{n}").ClosedIn}"))}");
        }
    }

    [Then("every one has all {int} owed cases {string}, and no case tagged with a harness stage {string}")]
    public void ThenEveryCommitKeepsTheCasesActive(int owed, string active, string pending)
    {
        foreach (var (commit, snapshot) in this.snapshots)
        {
            var cases = snapshot.HarnessCases();
            cases.Should().HaveCount(owed, "the harness stages owe {0} cases at {1}", owed, commit[..7]);
            cases.Where(c => !c.Tags.Contains(active)).Select(c => c.Key).Should().BeEmpty("every owed case is {0} at {1}", active, commit[..7]);
            cases.Where(c => c.Tags.Contains(pending)).Select(c => c.Key).Should().BeEmpty("no harness case is {0} at {1}", pending, commit[..7]);
            snapshot.HarnessStages().Sum(s => s.Owes).Should().Be(owed, "the harness stages' owes sum to {0} at {1}", owed, commit[..7]);
            this.output.WriteLine($"{commit[..7]}: {cases.Count} owed case(s), all {active}");
        }
    }

    [Then("the pull request head's tree is the candidate's tree")]
    public async Task ThenThePullHeadTreeIsTheCandidateTree()
    {
        var c = this.candidate!;
        (await Git("rev-parse", this.pullHead + "^{tree}")).Trim().Should().Be((await Git("rev-parse", c.Sha + "^{tree}")).Trim(), "the squash merge {0} is the pull request's head {1}", c.Sha[..7], this.pullHead![..7]);
    }

    [Then("the candidate's diff against its first parent has no {string} line and no {string} line")]
    public async Task ThenTheDiffHasNoReversal(string stage, string status)
    {
        var c = this.candidate!;
        var changed = Lines(await Git("diff", "--unified=0", "--no-color", c.FirstParent, c.Sha, "--", StagesFile, SuitesFolder))
            .Where(l => (l.StartsWith('+') || l.StartsWith('-')) && !l.StartsWith("+++", StringComparison.Ordinal) && !l.StartsWith("---", StringComparison.Ordinal))
            .ToList();
        changed.Should().NotBeEmpty("the candidate corrects two closedIn lines");
        changed.Where(l => l.Contains(stage, StringComparison.Ordinal) || l.Contains(status, StringComparison.Ordinal)).Should().BeEmpty("the superseded {0} reversal is not part of the candidate", stage);
        var before = (await Git("show", $"{c.FirstParent}:{StagesFile}")).ReplaceLineEndings("\n").Split('\n');
        changed.Where(l => l.StartsWith('-')).Select(l => OwningStage(before, l[1..].Trim())).Should().NotContain(stage);
    }

    // ---------------- The full local E2E run is one run, then the two readers alone ----------------

    [Given("{string}, {string}, {string} and {string} in the stage worktree")]
    public void GivenTheD54Files(string recorded, string full, string post, string draftFile)
    {
        recorded.Should().Be(FullRunFolder + "/recorded-start.txt");
        full.Should().Be(FullRunFolder + "/e2e-full.trx");
        post.Should().Be(".forge/trx/e2e-post/e2e-post.trx");
        draftFile.Should().Be(".forge/pr-description.md");

        // D-54 (d): a hosted leg has no .forge folder, so it reports this scenario Inconclusive, never Passed.
        if (HostedLeg is { } host)
        {
            Assert.Inconclusive($"{host} leg: {full} and {post} are the stage worktree's D-54 records, so this leg's outcomes are checked by verify-gate-legs.ps1 after the run (D-13, D-45 (b), D-54 (d))");
        }

        this.insideFullRun = this.InsideTheFullRun();
        foreach (var file in this.insideFullRun ? new[] { recorded, draftFile } : [recorded, full, post, draftFile])
        {
            File.Exists(RepoPath(file)).Should().BeTrue(
                "D-54: the stage agent writes the UTC time to {0}, runs (a) `{1}`, then (b) `{2}`, and records both in {3}",
                recorded,
                FullRunCommand,
                PostRunCommand,
                draftFile);
        }

        this.fullTrx = RepoPath(full);
        this.postTrx = RepoPath(post);
        this.draft = File.ReadAllText(RepoPath(draftFile));
        this.recordedStart = DateTimeOffset.Parse(File.ReadAllText(RepoPath(recorded)).Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal).UtcDateTime;
    }

    [When("they are read after the stage agent's D-54 runs")]
    public void WhenTheD54FilesAreRead()
    {
        var processStart = Process.GetCurrentProcess().StartTime.ToUniversalTime();
        if (this.insideFullRun)
        {
            // Inside run (a), vstest writes e2e-full.trx only when the run ends; the post-run read checks it.
            this.recordedStart.Should().BeBefore(processStart, "the time is recorded just before run (a) starts this test host");
            if (File.Exists(this.fullTrx))
            {
                Times(this.fullTrx!).Start.Should().BeBefore(this.recordedStart, "inside run (a), {0} is still the previous run's", this.fullTrx);
            }

            this.output.WriteLine($"inside D-54 run (a): recorded {this.recordedStart:o}, this test host started {processStart:o}; the TRX reads are left to the post-run read");
            return;
        }

        foreach (var trx in new[] { this.fullTrx!, this.postTrx! })
        {
            var (start, finish) = Times(trx);
            start.Should().BeBefore(processStart, "vstest writes {0} when a run ends, so the file is a completed run's", trx);
            this.output.WriteLine($"{Path.GetRelativePath(RepoRoot, trx)}: start {start:o}, finish {finish:o}, {TrxResults(trx).Count} result(s)");
        }

        this.output.WriteLine($"recorded start {this.recordedStart:o}");
    }

    [Then("the full-run TRX's {string} is at or after the recorded time")]
    public void ThenTheFullRunStartedAfterTheRecordedTime(string attribute)
    {
        attribute.Should().Be("TestRun/Times/@start");
        if (this.InsideRunA())
        {
            return;
        }

        Times(this.fullTrx!).Start.Should().BeOnOrAfter(this.recordedStart, "D-54 (a): {0} is the TRX of the run recorded just after the time", this.fullTrx);
    }

    [Then("the full-run TRX has no result named {string} or {string}, and every other result is {string}")]
    public void ThenTheFullRunLeavesOutTheReaders(string first, string second, string passed)
    {
        first.Should().Be(UnboundReader);
        second.Should().Be(ReplayReader);
        if (this.InsideRunA())
        {
            return;
        }

        var results = TrxResults(this.fullTrx!);
        results.Should().NotBeEmpty("{0} holds run (a)'s results", this.fullTrx);
        results.Where(r => r.Name == first || r.Name == second).Select(r => r.Name).Should().BeEmpty("D-54 (a) leaves out both readers");
        results.Where(r => r.Outcome != passed).Select(r => $"{r.Name}: {r.Outcome}: {FirstLine(r.Message ?? string.Empty)}")
            .Should().BeEmpty("D-41 (c): every UnitTestResult of run (a) is {0}, counted per result", passed);
        this.output.WriteLine($"run (a): {results.Count} result(s), all {passed}, neither reader among them");
    }

    [Then("the post TRX's {string} is at or after the full-run TRX's {string}")]
    public void ThenThePostRunFollowsTheFullRun(string start, string finish)
    {
        start.Should().Be("TestRun/Times/@start");
        finish.Should().Be("TestRun/Times/@finish");
        if (this.InsideRunA())
        {
            return;
        }

        var full = Times(this.fullTrx!);
        var post = Times(this.postTrx!);
        full.Finish.Should().NotBe(DateTime.MinValue, "{0} records its finish", this.fullTrx);
        post.Start.Should().BeOnOrAfter(full.Finish, "D-54 (b) runs after (a) ends");
    }

    [Then("the post TRX holds exactly the two results {string} and {string}, both {string}")]
    public void ThenThePostRunHoldsTheTwoReaders(string first, string second, string passed)
    {
        if (this.InsideRunA())
        {
            return;
        }

        var results = TrxResults(this.postTrx!);
        results.Select(r => r.Name).Should().BeEquivalentTo([first, second], "D-54 (b) runs only the two readers");
        results.Where(r => r.Outcome != passed).Select(r => $"{r.Name}: {r.Outcome}: {FirstLine(r.Message ?? string.Empty)}").Should().BeEmpty("both readers are {0}", passed);
    }

    [Then("the draft names both D-54 commands and no seed run")]
    public void ThenTheDraftNamesBothCommands()
    {
        var text = Normalize(this.draft!);
        text.Should().Contain(Normalize(FullRunCommand), "D-54 (e): the draft records run (a)'s command");
        text.Should().Contain(Normalize(PostRunCommand), "D-54 (e): the draft records run (b)'s command");
        Regex.IsMatch(this.draft!, @"\bseed(ed)?[\s-]+runs?\b", RegexOptions.IgnoreCase).Should().BeFalse("D-54 (c), (e): no seed run and no sentence citing one");
        if (!this.insideFullRun)
        {
            var recorded = File.ReadAllText(RepoPath(FullRunFolder + "/recorded-start.txt")).Trim();
            text.Should().Contain(recorded, "D-54 (e): the draft records the recorded start time");
        }

        this.output.WriteLine("draft: both D-54 commands named, no seed run");
    }

    // ---------------- All recovery E2E legs pass without cancellation ----------------

    [Given("the record {string} of the recovery head's completed {string} run of {string}")]
    public void GivenTheGateLegsRecord(string folder, string eventName, string workflow)
    {
        this.recordDirectory = RepoPath(folder);
        this.gateManifest = ReadJson(Path.Combine(this.recordDirectory, "manifest.json"));
        ((string?)this.gateManifest["schema"]).Should().Be(GateLegsSchema);
        ((string?)this.gateManifest["event"]).Should().Be(eventName);
        ((string?)this.gateManifest["workflow"]).Should().Be(workflow);
        this.gateRunView = ReadJson(Path.Combine(this.recordDirectory, "run-view.json"));
        ((string?)this.gateRunView["status"]).Should().Be("completed", "the record is of a completed run");
        this.output.WriteLine($"record of run {this.gateManifest["runId"]} ({this.gateManifest["runUrl"]}) on {this.gateManifest["headSha"]}, pull request #{this.gateManifest["pullRequest"]}");
    }

    [Given("the recorded head's tree is the recovery candidate's tree")]
    public async Task GivenTheRecordedHeadIsTheCandidate()
    {
        var c = await CandidateCommit.Value;
        ((int?)this.gateManifest!["pullRequest"]).Should().Be(c.PullRequest, "the record is of the candidate's pull request");
        var head = (string)this.gateManifest["headSha"]!;
        (await PullRequestHead(c.PullRequest)).Should().Be(head, "the record binds the pull request's final head");
        (await Git("rev-parse", head + "^{tree}")).Trim().Should().Be((await Git("rev-parse", c.Sha + "^{tree}")).Trim(), "the recorded head {0} is the candidate {1}'s tree", head[..7], c.Sha[..7]);
    }

    [When("{string} replays it with {string}, requiring {string}")]
    public async Task WhenTheGateLegsVerifierReplays(string script, string option, string required)
    {
        script.Should().Be("scripts/verify-gate-legs.ps1");
        option.Should().Be("-FromRecord");
        this.replay = await RunAsync(
            StartInfo("pwsh", RepoRoot,
            [
                "-NoProfile", "-NonInteractive", "-File", RepoPath(script), option, this.recordDirectory!,
                "-HeadSha", (string)this.gateManifest!["headSha"]!, "-RequiredE2ETest", required,
            ]),
            ProcessTimeout);
        this.output.WriteLine(this.replay.Describe());
    }

    [Then("it exits {int} and reports {string}")]
    public void ThenTheReplayIsVerified(int exitCode, string verdict)
    {
        this.replay!.ExitCode.Should().Be(exitCode, this.replay.Describe());
        Lines(this.replay.StdOut).Should().Contain($"verify-gate-legs: {verdict}", this.replay.Describe());
    }

    [Then("the recorded run lists each of the four {string} jobs once, {string} and {string}, and no {string} or {string} job {string}")]
    public void ThenTheE2EJobsSucceeded(string prefix, string completed, string success, string e2e, string build, string cancelled)
    {
        var jobs = Jobs(this.gateRunView!);
        foreach (var os in new[] { "ubuntu-latest", "windows-latest" })
        {
            foreach (var configuration in new[] { "Debug", "Release" })
            {
                var name = $"{prefix} ({os}, {configuration})";
                var job = jobs.Where(j => j.Name == name).Should().ContainSingle("{0} runs once", name).Subject;
                job.Status.Should().Be(completed, name);
                job.Conclusion.Should().Be(success, name);
            }
        }

        jobs.Where(j => (j.Name.StartsWith(e2e + " (", StringComparison.Ordinal) || j.Name.StartsWith(build + " (", StringComparison.Ordinal)) && j.Conclusion == cancelled)
            .Select(j => j.Name).Should().BeEmpty("no {0} or {1} leg is {2}", e2e, build, cancelled);
    }

    [Then("each of the four {string} TRX of {string} has no red result and these scenarios {string}")]
    public void ThenEachE2ETrxIsGreen(string prefix, string assembly, string passed, DataTable table)
    {
        var required = table.Rows.Select(r => r["scenario"]).ToList();
        var files = this.gateManifest!["files"]!.AsArray().Select(f => (string)f!["path"]!).Where(p => p.StartsWith(prefix + "-", StringComparison.Ordinal)).ToList();
        files.Should().HaveCount(4, "the record holds the four {0} artifacts' TRX", prefix);
        foreach (var file in files)
        {
            using var stream = new MemoryStream(Gunzip(Path.Combine(this.recordDirectory!, file)));
            var trx = XDocument.Load(stream);
            Storages(trx).Should().Contain(s => s.EndsWith(assembly, StringComparison.OrdinalIgnoreCase), "{0} is the TRX of {1}", file, assembly);
            var results = ResultsWithClass(trx);
            results.Should().NotBeEmpty("{0} holds results", file);
            results.Where(r => r.Outcome is "Failed" or "Error" or "Timeout" or "Aborted").Select(r => $"{r.Name}: {r.Outcome}").Should().BeEmpty("{0} has no red result", file);
            foreach (var name in required)
            {
                results.Where(r => r.Name == name).Should().ContainSingle("{0} runs {1} once", file, name).Which.Outcome.Should().Be(passed, "{0}: {1}", file, name);
            }

            this.output.WriteLine($"{file}: {results.Count} result(s), none red; {string.Join(", ", required.Select(r => $"'{r}'"))} {passed}");
        }
    }

    // ---------------- Both process legs verify the real ci-only cases on the recovery head ----------------

    [Given("the record {string} of the same completed run, whose files match its manifest's SHA-256")]
    public void GivenTheAcceptanceProcessRecord(string folder)
    {
        this.recordDirectory = RepoPath(folder);
        this.processManifest = ReadJson(Path.Combine(this.recordDirectory, "manifest.json"));
        ((string?)this.processManifest["schema"]).Should().Be(ProcessRecordSchema);
        var recorded = this.processManifest["files"]!.AsArray().ToDictionary(f => (string)f!["path"]!, f => (string)f!["sha256"]!, StringComparer.Ordinal);
        var present = Directory.GetFiles(this.recordDirectory, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(this.recordDirectory, f).Replace('\\', '/'))
            .Where(f => f != "manifest.json")
            .ToList();
        present.Should().BeEquivalentTo(recorded.Keys, "the record holds exactly the files its manifest names");
        foreach (var (path, sha) in recorded)
        {
            var full = Path.Combine([this.recordDirectory, .. path.Split('/')]);
            var bytes = path.EndsWith(".gz", StringComparison.Ordinal) ? Gunzip(full) : File.ReadAllBytes(full);
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant().Should().Be(sha, "{0} is the file the record was written with", path);
        }

        this.output.WriteLine($"record of run {this.processManifest["runId"]} on {this.processManifest["headSha"]}: {recorded.Count} file(s) match the manifest");
    }

    [When("its {string} jobs and each OS's {string} files are read")]
    public void WhenTheProcessRecordIsRead(string prefix, string folder)
    {
        folder.Should().Be("TestResults/ci-only");
        this.processRunView = JsonNode.Parse(File.ReadAllText(Path.Combine(this.recordDirectory!, "run-view.json")))!.AsObject();
        Jobs(this.processRunView).Should().OnlyContain(j => j.Name.StartsWith(prefix, StringComparison.Ordinal), "the check lists only the {0} jobs", prefix);
        var fixture = this.NewFixture();
        foreach (var os in new[] { "ubuntu-latest", "windows-latest" })
        {
            var target = Directory.CreateDirectory(fixture.Combine(os)).FullName;
            var source = Path.Combine(this.recordDirectory!, os);
            Directory.Exists(source).Should().BeTrue("the record holds {0}'s {1}", os, folder);
            foreach (var file in Directory.GetFiles(source))
            {
                var name = Path.GetFileName(file);
                var bytes = name.EndsWith(".gz", StringComparison.Ordinal) ? Gunzip(file) : File.ReadAllBytes(file);
                File.WriteAllBytes(Path.Combine(target, name.EndsWith(".gz", StringComparison.Ordinal) ? name[..^3] : name), bytes);
            }

            this.processResults[os] = target;
        }
    }

    [When("{string} runs over each OS's files with the recorded head SHA")]
    public async Task WhenTheSelectionVerifierRuns(string command)
    {
        command.Should().Be("scripts/verify-acceptance-run.ps1 -Selection ci-only");
        foreach (var (os, results) in this.processResults)
        {
            var info = StartInfo("pwsh", RepoRoot,
            [
                "-NoProfile", "-NonInteractive", "-File", RepoPath("scripts/verify-acceptance-run.ps1"), "-ResultsDirectory", results,
                "-Selection", "ci-only", "-HeadSha", (string)this.processManifest!["headSha"]!,
            ]);
            info.Environment.Remove("GITHUB_EVENT_PATH");
            info.Environment.Remove("GITHUB_SHA");
            var run = await RunAsync(info, ProcessTimeout);
            this.output.WriteLine($"{os}: {run.Describe()}");
            this.processVerifications[os] = (run, ParseLastJsonObject(run.StdOut)?.AsObject());
        }
    }

    [Then("the record names the gate-legs record's run id and head SHA, with event {string}")]
    public void ThenTheRecordIsTheSameRun(string eventName)
    {
        var gate = ReadJson(Path.Combine(Path.GetDirectoryName(this.recordDirectory!)!, "gate-legs", "manifest.json"));
        var view = this.processRunView!;
        ((long?)view["runId"]).Should().Be((long?)gate["runId"], "the check is of the gate-legs record's run");
        ((string?)view["headSha"]).Should().Be((string?)gate["headSha"]);
        ((string?)view["event"]).Should().Be(eventName);
        ((long?)this.processManifest!["runId"]).Should().Be((long?)gate["runId"]);
        ((string?)this.processManifest["headSha"]).Should().Be((string?)gate["headSha"]);
    }

    [Then("it lists exactly {string}, each {string} and {string}")]
    public void ThenItListsBothProcessJobs(string names, string completed, string success)
    {
        var jobs = Jobs(this.processRunView!);
        jobs.Select(j => j.Name).Should().BeEquivalentTo(SplitList(names), "the check lists exactly both process jobs");
        foreach (var job in jobs)
        {
            job.Status.Should().Be(completed, job.Name);
            job.Conclusion.Should().Be(success, "{0} succeeds without cancellation ({1})", job.Name, job.Url);
        }
    }

    [Then("on each OS the verifier exits {int} with {string} {int} and {string} empty")]
    public void ThenEachVerifierPasses(int exitCode, string notExecuted, int count, string failed)
    {
        this.processVerifications.Should().HaveCount(2);
        foreach (var (os, (run, verification)) in this.processVerifications)
        {
            run.ExitCode.Should().Be(exitCode, "{0}: {1}", os, run.Describe());
            verification.Should().NotBeNull("{0}: the verifier prints its RunVerification", os);
            ((int?)verification![notExecuted]).Should().Be(count, "{0}: {1}", os, notExecuted);
            verification[failed].Should().BeOfType<JsonArray>().Which.Should().BeEmpty("{0}: {1}", os, failed);
            ((string?)verification["selection"]).Should().Be("ci-only", os);
        }
    }

    [Then("on each OS {string} and {string} each have a result in the {string} TRX, every one {string}")]
    public void ThenTheCiOnlyCasesPassed(string first, string second, string project, string passed)
    {
        foreach (var (os, results) in this.processResults)
        {
            var trx = FindTrx(results, $"{project}.dll");
            var all = ResultsWithClass(trx);
            foreach (var id in new[] { first, second })
            {
                var prefix = id.ToLowerInvariant() + "-";
                var mine = all.Where(r => r.Name.StartsWith(prefix, StringComparison.Ordinal)).ToList();
                mine.Should().NotBeEmpty("{0}: the {1} TRX has a result of {2}", os, project, id);
                mine.Where(r => r.Outcome != passed).Select(r => $"{r.Name}: {r.Outcome}").Should().BeEmpty("{0}: every {1} result is {2}", os, id, passed);
                this.output.WriteLine($"{os}: {id}: {string.Join(", ", mine.Select(r => $"{r.Name} {r.Outcome}"))}");
            }
        }
    }

    // ---------------- helpers ----------------

    private static string SuiterunDll => RepoPath($"{BindingsDirectory}/OpaNet.Acceptance.Cli/bin/{BuildConfiguration}/{TargetFramework}/suiterun.dll");

    private static async Task<Candidate> FindCandidateAsync()
    {
        var found = Lines(await Git("log", "--first-parent", "-G", "closedIn: pr-183", "-1", "--format=%H%x09%P%x09%s", "HEAD", "--", StagesFile));
        found.Should().ContainSingle("a first-parent commit of this checkout wrote 'closedIn: pr-183' (fetch-depth: 0)");
        var parts = found[0].Split('\t', 3);
        var number = PullRequestSuffix.Match(parts[2]);
        number.Success.Should().BeTrue("the candidate's squash subject names its pull request: {0}", parts[2]);
        return new Candidate(parts[0], parts[1].Split(' ')[0], parts[2], int.Parse(number.Groups["n"].Value, CultureInfo.InvariantCulture));
    }

    // The pull request's head: the ref the workflows fetch, else fetched read-only into FETCH_HEAD.
    private static async Task<string> PullRequestHead(int number)
    {
        var local = await RunAsync(StartInfo("git", RepoRoot, ["rev-parse", "--verify", "-q", $"refs/remotes/origin/pull/{number}/head^{{commit}}"]), ProcessTimeout);
        if (local.ExitCode == 0)
        {
            return local.StdOut.Trim();
        }

        await Git("fetch", "--no-tags", "--quiet", "origin", $"refs/pull/{number}/head");
        return (await Git("rev-parse", "--verify", "FETCH_HEAD^{commit}")).Trim();
    }

    private static string? OwningStage(string[] lines, string line)
    {
        var index = Array.FindIndex(lines, l => l.Trim() == line.Trim());
        index.Should().BeGreaterThanOrEqualTo(0, "the ledger holds '{0}'", line);
        for (var i = index; i >= 0; i--)
        {
            var m = Regex.Match(lines[i], @"^\s*-\s+id:\s*(\S+)\s*$");
            if (m.Success)
            {
                return m.Groups[1].Value;
            }
        }

        return null;
    }

    private async Task<ProcessRun> Suiterun(params string[] args)
    {
        var run = await RunAsync(StartInfo(DotnetCommand(), RepoRoot, [SuiterunDll, .. args]), ProcessTimeout);
        this.output.WriteLine(run.Describe());
        return run;
    }

    // This process writes its results under .forge/e2e-full, so it is D-54 run (a), which writes the TRX when it ends.
    private bool InsideTheFullRun()
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(RepoPath(FullRunFolder)));
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return new[] { this.testContext.TestRunResultsDirectory, this.testContext.TestRunDirectory, this.testContext.ResultsDirectory }
            .Where(d => !string.IsNullOrEmpty(d))
            .Select(d => Path.GetFullPath(d!))
            .Any(d => d.Equals(folder, comparison) || d.StartsWith(folder + Path.DirectorySeparatorChar, comparison));
    }

    private bool InsideRunA()
    {
        if (this.insideFullRun)
        {
            this.output.WriteLine("inside D-54 run (a): read by the post-run read of this scenario");
        }

        return this.insideFullRun;
    }

    private TempDirFixture NewFixture()
    {
        var root = Environment.GetEnvironmentVariable("OPANET_E2E_FS_ROOT");
        var fixture = string.IsNullOrEmpty(root) ? new TempDirFixture() : new TempDirFixture(root);
        this.fixtures.Add(fixture);
        return fixture;
    }

    private static string Normalize(string text) => Regex.Replace(text, @"\s+", " ");

    private static string FirstLine(string text) => text.ReplaceLineEndings("\n").Split('\n')[0];

    private static List<string> Lines(string text) =>
        text.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();

    private static List<string> SplitList(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static List<string> Strings(object? list) => ((IEnumerable)list!).Cast<object?>().Select(item => (string)item!).ToList();

    private static List<Job> Jobs(JsonObject view) =>
        view["jobs"]!.AsArray().Select(j => new Job((string)j!["name"]!, (string?)j["status"] ?? string.Empty, (string?)j["conclusion"] ?? string.Empty, (string?)j["url"] ?? string.Empty)).ToList();

    private static byte[] Gunzip(string path)
    {
        using var source = File.OpenRead(path);
        using var gzip = new GZipStream(source, CompressionMode.Decompress);
        using var buffer = new MemoryStream();
        gzip.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static Dictionary<string, string> HashTree(string relative, string? excluded = null)
    {
        var root = RepoPath(relative);
        var skip = excluded is null ? null : excluded + Path.DirectorySeparatorChar;
        return Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Where(path => skip is null || !path.StartsWith(skip, StringComparison.OrdinalIgnoreCase))
            .ToDictionary(path => Path.GetRelativePath(root, path), path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), StringComparer.Ordinal);
    }

    private static JsonObject ReadJson(string path)
    {
        File.Exists(path).Should().BeTrue("{0} is committed", path);
        return JsonNode.Parse(File.ReadAllText(path))!.AsObject();
    }

    private static (DateTime Start, DateTime Finish) Times(string trx)
    {
        XNamespace ns = TrxNamespace;
        var times = XDocument.Load(trx).Root?.Element(ns + "Times");
        static DateTime Parse(string? value) => value is null ? DateTime.MinValue : DateTimeOffset.Parse(value, CultureInfo.InvariantCulture).UtcDateTime;
        return (Parse((string?)times?.Attribute("start")), Parse((string?)times?.Attribute("finish")));
    }

    private static List<(string Name, string Outcome, string? Message)> TrxResults(string trx) =>
        ResultsWithClass(XDocument.Load(trx)).Select(r => (r.Name, r.Outcome, r.Message)).ToList();

    private static List<string> Storages(XDocument trx)
    {
        XNamespace ns = TrxNamespace;
        return trx.Descendants(ns + "UnitTest").Select(t => (string?)t.Attribute("storage") ?? string.Empty).ToList();
    }

    private static List<(string Class, string Name, string Outcome, string? Message)> ResultsWithClass(XDocument trx)
    {
        XNamespace ns = TrxNamespace;
        var classes = trx.Descendants(ns + "UnitTest").ToDictionary(
            test => (string)test.Attribute("id")!,
            test => (string?)test.Element(ns + "TestMethod")?.Attribute("className") ?? string.Empty);
        return trx.Descendants(ns + "UnitTestResult")
            .Select(result => (
                classes.GetValueOrDefault((string)result.Attribute("testId")!, string.Empty),
                (string)result.Attribute("testName")!,
                (string)result.Attribute("outcome")!,
                (string?)result.Element(ns + "Output")?.Element(ns + "ErrorInfo")?.Element(ns + "Message")))
            .ToList();
    }

    private static XDocument FindTrx(string results, string dll)
    {
        Directory.Exists(results).Should().BeTrue("{0} holds the run's results", results);
        var found = Directory.GetFiles(results, "*.trx", SearchOption.AllDirectories)
            .Select(XDocument.Load)
            .Where(trx => Storages(trx).Any(s => s.EndsWith(dll, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        found.Should().ContainSingle("the run writes one TRX for {0} in {1}", dll, results);
        return found[0];
    }

    // The JSON object printed last: the shortest run of lines from the last line starting with "{" that parses.
    private static JsonNode? ParseLastJsonObject(string stdout)
    {
        var lines = stdout.ReplaceLineEndings("\n").Split('\n');
        for (var i = lines.Length - 1; i >= 0; i--)
        {
            if (!lines[i].StartsWith('{'))
            {
                continue;
            }

            for (var end = i; end < lines.Length; end++)
            {
                if (!lines[end].TrimEnd().EndsWith('}'))
                {
                    continue;
                }

                try
                {
                    return JsonNode.Parse(string.Join('\n', lines[i..(end + 1)]));
                }
                catch (System.Text.Json.JsonException)
                {
                }
            }
        }

        return null;
    }

    private static string RepoPath(string relative) =>
        Path.Combine([RepoRoot, .. relative.Split('/', StringSplitOptions.RemoveEmptyEntries)]);

    private static async Task<string> Git(params string[] args)
    {
        var result = await RunAsync(StartInfo("git", RepoRoot, args), ProcessTimeout);
        result.ExitCode.Should().Be(0, result.Describe());
        return result.StdOut;
    }

    private static string DotnetCommand()
    {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        return !string.IsNullOrEmpty(host) && File.Exists(host) ? host : "dotnet";
    }

    private static ProcessStartInfo StartInfo(string fileName, string directory, IEnumerable<string> args)
    {
        var info = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        return info;
    }

    // --no-build: built in this configuration by this project's build-order references. OpaNetRunE2E as an environment
    // variable would become an MSBuild property of every child (D-28 (8) (c)), so it and the other build switches are stripped.
    private static ProcessStartInfo TestStartInfo(string projectFile, string trxName, string results)
    {
        File.Exists(projectFile).Should().BeTrue("{0} exists", projectFile);
        var info = StartInfo(DotnetCommand(), RepoRoot,
        [
            "test", projectFile, "--configuration", BuildConfiguration, "--no-build",
            "--logger", $"trx;LogFileName={trxName}.trx", "--results-directory", results, "-nodeReuse:false",
        ]);
        foreach (var name in info.Environment.Keys.Where(key =>
                     key.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase) || key.StartsWith("VSTEST", StringComparison.OrdinalIgnoreCase) ||
                     key.Equals(WorkflowGuard.AcceptanceProcessVariable, StringComparison.OrdinalIgnoreCase) || key.Equals(WorkflowGuard.E2EProperty, StringComparison.OrdinalIgnoreCase) ||
                     key.Equals(WorkflowGuard.CaptureBaselinesVariable, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            info.Environment.Remove(name);
        }

        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        info.Environment["DOTNET_NOLOGO"] = "1";
        info.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        info.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        var dotnet = DotnetCommand();
        if (Path.IsPathRooted(dotnet))
        {
            info.Environment["PATH"] = Path.GetDirectoryName(dotnet) + Path.PathSeparator + info.Environment["PATH"];
        }

        return info;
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

                throw new TimeoutException($"{command} did not finish within {limit}.");
            }

            return new ProcessRun(command, process.ExitCode, await stdout, await stderr);
        }
    }

    private sealed record Candidate(string Sha, string FirstParent, string Subject, int PullRequest);

    private sealed record Job(string Name, string Status, string Conclusion, string Url);

    private sealed record LedgerCaseInfo(string File, string Name, string? CatalogId, List<string> Tags)
    {
        public string Key => $"{this.File}#{this.Name}";
    }

    private sealed record StageInfo(string Id, string Kind, bool IsClosed, string? ClosedIn, int Owes)
    {
        public bool IsHarness => this.Kind == "harness" && HarnessStage.IsMatch(this.Id);
    }

    /// <summary>The ledger and the suite tags of the checkout or of one commit, parsed with the built ledger.</summary>
    private sealed class LedgerSnapshot(List<StageInfo> stages, List<LedgerCaseInfo> cases)
    {
        public List<LedgerCaseInfo> Cases => cases;

        public static LedgerSnapshot FromCheckout()
        {
            var ledger = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Ledger.StageLedger", "Load", RepoPath(StagesFile))!;
            var suites = Directory.GetFiles(RepoPath(SuitesFolder), "*.yml").Order(StringComparer.Ordinal)
                .Select(path => (Path.GetFileName(path), AcceptanceBinding.CallStatic("OpaNet.Acceptance.Ledger.LedgerSuite", "Load", path)!))
                .ToList();
            return From(ledger, suites);
        }

        // git ls-tree names each blob; a blob parsed once is reused at every commit that carries it.
        public static async Task<LedgerSnapshot> AtCommitAsync(string commit)
        {
            var entries = Lines(await Git("ls-tree", "-r", commit, "--", StagesFile, SuitesFolder + "/"))
                .Select(l => l.Split('\t', 2))
                .Select(p => (Blob: p[0].Split(' ')[2], Path: p[1]))
                .ToList();
            var stagesEntry = entries.Should().ContainSingle(e => e.Path == StagesFile, "{0} has a ledger", commit).Subject;
            var ledger = await Parsed(stagesEntry.Blob, text => AcceptanceBinding.CallStatic("OpaNet.Acceptance.Ledger.StageLedger", "Parse", text)!);
            var suites = new List<(string, object)>();
            foreach (var entry in entries.Where(e => e.Path.StartsWith(SuitesFolder + "/", StringComparison.Ordinal) && e.Path.EndsWith(".yml", StringComparison.Ordinal)).OrderBy(e => e.Path, StringComparer.Ordinal))
            {
                var name = Path.GetFileNameWithoutExtension(entry.Path);
                suites.Add((Path.GetFileName(entry.Path), await Parsed(entry.Blob, text => AcceptanceBinding.CallStatic("OpaNet.Acceptance.Ledger.LedgerSuite", "Parse", name, text)!)));
            }

            suites.Should().NotBeEmpty("{0} has suites", commit);
            return From(ledger, suites);
        }

        public StageInfo Stage(string id) =>
            stages.Where(s => s.Id == id).Should().ContainSingle("stages.yaml declares {0}", id).Subject;

        public List<StageInfo> HarnessStages() => stages.Where(s => s.IsHarness).ToList();

        public List<LedgerCaseInfo> HarnessCases()
        {
            var ids = this.HarnessStages().Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
            return cases.Where(c => c.Tags.Any(ids.Contains)).ToList();
        }

        private static async Task<object> Parsed(string blob, Func<string, object> parse)
        {
            if (ParsedBlobs.TryGetValue(blob, out var parsed))
            {
                return parsed;
            }

            var text = await Git("cat-file", "blob", blob);
            return ParsedBlobs.GetOrAdd(blob, parse(text));
        }

        private static LedgerSnapshot From(object ledger, List<(string File, object Suite)> suites)
        {
            var stages = ((IEnumerable)AcceptanceBinding.Get(ledger, "Stages")!).Cast<object>().Select(s => new StageInfo(
                (string)AcceptanceBinding.Get(s, "Id")!,
                (string)AcceptanceBinding.Get(s, "Kind")!,
                (bool)AcceptanceBinding.Get(s, "IsClosed")!,
                (string?)AcceptanceBinding.Get(s, "ClosedIn"),
                (int)AcceptanceBinding.Get(s, "Owes")!)).ToList();
            var cases = new List<LedgerCaseInfo>();
            foreach (var (file, suite) in suites)
            {
                foreach (var c in (IEnumerable)AcceptanceBinding.Get(suite, "Cases")!)
                {
                    var tags = AcceptanceBinding.Get(c, "Tags")!;
                    cases.Add(new LedgerCaseInfo(file, (string)AcceptanceBinding.Get(c, "Name")!, (string?)AcceptanceBinding.Get(tags, "CatalogId"), Strings(AcceptanceBinding.Get(tags, "Tags"))));
                }
            }

            return new LedgerSnapshot(stages, cases);
        }
    }

    private sealed record ProcessRun(string Command, int ExitCode, string StdOut, string StdErr)
    {
        public string Describe() => $"{this.Command} exited {this.ExitCode}\n{Tail(this.StdOut)}\n{Tail(this.StdErr)}";

        private static string Tail(string text) => text.Length <= 4000 ? text : text[^4000..];
    }
}
