// -----------------------------------------------------------------------
// <copyright file="story-completion-verificationSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.story_close_out;

using System.Collections;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Formats.Tar;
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
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>story-completion-verification.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "Story
/// Close-Out", Stage 8.1 Story Completion Verification, D-51, D-55). The repo-tree scenarios read the checkout, its
/// first-parent history and the ledger at the story main confirmation with <c>git</c> and the built
/// <c>OpaNet.Acceptance</c> ledger, and run the built <c>OpaNet.Acceptance.UnitTest</c> (<c>--no-build</c>). The CI
/// scenarios replay committed records of the story main confirmation's push run offline with
/// <c>verify-acceptance-run.ps1</c> and <c>verify-gate-legs.ps1 -FromRecord</c>. The draft scenario reads the closing
/// draft and the downloaded acceptance TRX files of its record. The stub scenario calls the handlers in-process. Every
/// step prints its trace line and outcome, and a passing scenario must have traced every feature step, each <c>-> done.</c>.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class StoryCompletionVerificationSteps
{
    private const string FeatureTitle = "story_close_out_story_completion_verification";
    private const string FeatureFile = "story-completion-verification.feature";
    private const string StagesFile = "tests/bdd/stages.yaml";
    private const string SuitesFolder = "tests/bdd/suites";
    private const string BindingsDirectory = "tests/bdd/bindings/dotnet";
    private const string JournalVariable = "OPANET_ACCEPTANCE_JOURNAL";
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private const string MainRecordSchema = "opanet.main-push-acceptance-record/v1";
    private const string DraftRecordSchema = "opanet.closing-draft-record/v1";
    private const string GateLegsSchema = "opanet.gate-legs-record/v1";
    private const string ConfirmationRemoved = "closedIn: pr-208";
    private const string ClosingIndex = "docs/test-scenarios/closing-evidence.md";
    private const double BudgetSeconds = 600;
    private const string RecordArchive = "evidence.tar.gz";

    private static readonly string[] Legs = ["ubuntu-latest/Debug", "ubuntu-latest/Release", "windows-latest/Debug", "windows-latest/Release"];
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromMinutes(20);
    private static readonly Regex DoneLine = new(@"^  -> done\. \(\d+\.\d{3}s\)$", RegexOptions.CultureInvariant);
    private static readonly Regex FeatureStep = new(@"^(?:Given|When|Then|And|But) .+$", RegexOptions.CultureInvariant);
    private static readonly Regex HarnessStage = new(@"^stage-h\d+$", RegexOptions.CultureInvariant);
    private static readonly Regex Sha = new(@"^[0-9a-f]{40}$", RegexOptions.CultureInvariant);
    private static readonly Regex FieldLine = new(@"^- (?<key>[^:]+): (?<value>.*)$", RegexOptions.CultureInvariant);
    private static readonly Regex MoveRow = new(@"^\|\s*(?<id>[A-Z]+-\d{3})\s+\((?<suite>\d{2})\)\s*\|\s*(?<was>H\d)\s*\|\s*(?<now>PG-\d+)\s*\|", RegexOptions.CultureInvariant);
    private static readonly Lazy<Task<string>> MainConfirmation = new(FindMainConfirmationAsync, LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly ConcurrentDictionary<string, object> ParsedBlobs = new(StringComparer.Ordinal);

    private readonly ScenarioContext scenarioContext;
    private readonly IReqnrollOutputHelper output;
    private readonly List<string> trace = [];
    private readonly Stopwatch stepWatch = new();
    private readonly List<TempDirFixture> fixtures = [];

    // Scenario 1: the guard tests.
    private ProcessRun? guardRun;
    private List<(string Name, string Outcome, string? Message)> guardResults = [];

    // Scenarios 2 to 5: the records and their replays.
    private string? recordDirectory;
    private JsonObject? manifest;
    private JsonObject? runView;
    private Dictionary<string, string> restored = new(StringComparer.Ordinal);
    private Dictionary<string, (ProcessRun Run, JsonObject? Verification)> verifications = new(StringComparer.Ordinal);
    private List<string> requiredScenarios = [];
    private ProcessRun? replay;
    private string? confirmation;
    private JsonObject? processCheck;

    // Scenarios 6 and 7: the index and the draft.
    private string[] indexLines = [];
    private List<Section> indexEntries = [];
    private Section? indexRecovery;
    private string? draft;
    private List<Section> records = [];
    private Section? recovery;
    private Dictionary<string, Dictionary<string, double>> measured = new(StringComparer.Ordinal);

    // Scenario 8: the handlers.
    private Dictionary<string, Delegate> handlers = new(StringComparer.Ordinal);
    private Dictionary<string, Exception?> thrown = new(StringComparer.Ordinal);

    public StoryCompletionVerificationSteps(ScenarioContext scenarioContext, IReqnrollOutputHelper output)
    {
        this.scenarioContext = scenarioContext;
        this.output = output;
    }

    private static string RepoRoot => AcceptanceBinding.RepoRoot;

    private static string BuildConfiguration { get; } =
        typeof(StoryCompletionVerificationSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
        ?? throw new InvalidOperationException("The test assembly records no build configuration.");

    // ---------------- step trace: printed as each step runs, then checked against the feature ----------------

    [BeforeScenario]
    public void TraceScenario() => this.Trace($"Scenario: {this.scenarioContext.ScenarioInfo.Title}");

    [BeforeStep]
    public void TraceStepStart()
    {
        var step = this.scenarioContext.StepContext.StepInfo;
        this.Trace($"  {step.StepInstance.Keyword.Trim()} {step.Text}");
        this.stepWatch.Restart();
    }

    [AfterStep]
    public void TraceStepEnd()
    {
        var seconds = this.stepWatch.Elapsed.TotalSeconds;
        var context = this.scenarioContext.StepContext;
        var error = context.StepError ?? this.scenarioContext.TestError;
        this.Trace(context.Status == ScenarioExecutionStatus.OK && error is null
            ? string.Create(CultureInfo.InvariantCulture, $"  -> done. ({seconds:0.000}s)")
            : string.Create(CultureInfo.InvariantCulture, $"  -> error: {FirstLine(error?.Message ?? context.Status.ToString())} ({seconds:0.000}s)"));
    }

    /// <summary>A passing scenario traced every step of its feature scenario, in order, each <c>-> done.</c>.</summary>
    [AfterScenario(Order = 0)]
    public void CheckTrace()
    {
        if (this.scenarioContext.TestError is not null)
        {
            return;
        }

        this.scenarioContext.ScenarioExecutionStatus.Should().Be(ScenarioExecutionStatus.OK);
        var title = this.scenarioContext.ScenarioInfo.Title;
        var expected = new List<string> { $"Scenario: {title}" };
        foreach (var step in FeatureSteps(title))
        {
            expected.Add($"  {step}");
            expected.Add("  -> done.");
        }

        this.trace.Select(l => DoneLine.IsMatch(l) ? "  -> done." : l).Should().Equal(
            expected,
            "the trace names every step of '{0}' in the feature's order, each '-> done. (<s.sss>s)':\n{1}",
            title,
            string.Join('\n', this.trace));
    }

    [AfterScenario]
    public void Cleanup()
    {
        foreach (var fixture in this.fixtures)
        {
            fixture.Dispose();
        }
    }

    // ---------------- Every harness stage is closed and fully active ----------------

    [Given("the checked-out {string} and {string}, and the acceptance assemblies built from this checkout")]
    public void GivenTheCheckout(string stages, string suites)
    {
        File.Exists(RepoPath(stages)).Should().BeTrue("{0} is checked out", stages);
        Directory.Exists(RepoPath(suites)).Should().BeTrue("{0} is checked out", suites);
        File.Exists(Path.Combine(AcceptanceBinding.OutputDirectory, "OpaNet.Acceptance.UnitTest.dll")).Should().BeTrue("the unit tests are built in {0}", BuildConfiguration);
    }

    [When("the built {string} runs filtered to {string}")]
    public async Task WhenTheGuardTestsRun(string project, string testClass)
    {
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

    [Then("every {string} result is {string}, {string} among them")]
    public void ThenEveryGuardTestPasses(string testClass, string outcome, string required)
    {
        this.guardRun!.ExitCode.Should().Be(0, this.guardRun.Describe());
        this.guardResults.Should().NotBeEmpty("the run executes {0}", testClass);
        this.guardResults.Where(r => r.Outcome != outcome).Select(r => $"{r.Name}: {r.Outcome}: {r.Message}").Should().BeEmpty("every {0} test is {1}", testClass, outcome);
        this.guardResults.Should().ContainSingle(r => r.Name == required, "{0} runs once", required);
        this.output.WriteLine($"{testClass}: {this.guardResults.Count} test(s) {outcome}, {required} among them");
    }

    [Then("the ledger has {string} closed, each with a closedIn {string}")]
    public void ThenTheHarnessStagesAreClosed(string stages, string pattern)
    {
        pattern.Should().Be("pr-<number>");
        var snapshot = LedgerSnapshot.FromCheckout();
        foreach (var id in SplitList(stages))
        {
            var stage = snapshot.Stage(id);
            stage.IsClosed.Should().BeTrue("{0} is closed before the story closes", id);
            stage.ClosedIn.Should().MatchRegex("^pr-[0-9]+$", "{0} names its closing pull request", id);
            this.output.WriteLine($"{id}: closed in {stage.ClosedIn}");
        }

        snapshot.HarnessStages().Select(s => s.Id).Should().Contain(SplitList(stages), "the ledger declares each of these harness stages");
    }

    [Then("no case tagged {string} to {string} is {string}")]
    public void ThenNoHarnessCaseIsPending(string first, string last, string pending)
    {
        var from = int.Parse(first["stage-h".Length..], CultureInfo.InvariantCulture);
        var to = int.Parse(last["stage-h".Length..], CultureInfo.InvariantCulture);
        var stages = Enumerable.Range(from, to - from + 1).Select(n => $"stage-h{n}").ToHashSet(StringComparer.Ordinal);
        var cases = LedgerSnapshot.FromCheckout().Cases.Where(c => c.Stages.Any(stages.Contains)).ToList();
        cases.Should().NotBeEmpty();
        cases.Where(c => c.Tags.Contains(pending)).Select(c => c.Key).Should().BeEmpty("no case of {0} to {1} is {2}", first, last, pending);
        this.output.WriteLine($"{cases.Count} case(s) tagged {first} to {last}, none {pending}");
    }

    [Then("every {string} case's stages are all closed")]
    public void ThenEveryActiveCaseStageIsClosed(string active)
    {
        var snapshot = LedgerSnapshot.FromCheckout();
        var cases = snapshot.Cases.Where(c => c.Tags.Contains(active)).ToList();
        cases.Should().NotBeEmpty();
        cases.SelectMany(c => c.Stages.Where(s => !snapshot.Stage(s).IsClosed).Select(s => $"{c.Key}: {s}"))
            .Should().BeEmpty("an {0} case's stage is closed", active);
        this.output.WriteLine($"{cases.Count} {active} case(s), each in closed stages only");
    }

    [Then("the harness stages owe {int} cases, the frozen {int} less the {int} HC-23 moves")]
    public void ThenTheHarnessStagesOwe(int owed, int frozen, int moves)
    {
        var rows = File.ReadLines(RepoPath("docs/test-scenarios/implementation.md")).Count(l => MoveRow.IsMatch(l));
        rows.Should().Be(moves, "the HC-23 move table lists {0} moves", moves);
        owed.Should().Be(frozen - moves);
        var snapshot = LedgerSnapshot.FromCheckout();
        snapshot.HarnessStages().Sum(s => s.Owes).Should().Be(owed, "stages.yaml: the harness stages owe {0}", owed);
        snapshot.HarnessCases().Should().HaveCount(owed, "{0} cases carry a harness stage", owed);
    }

    // ---------------- Main gate executes exactly the owed gate set / CI-only harness cases pass on main ----------------

    [Given("the record {string} of build.yml's push run on the story main confirmation, whose files match its manifest's SHA-256")]
    public void GivenTheMainPushRecord(string folder)
    {
        this.recordDirectory = this.MaterializeRecord(folder, "closing-draft");
        this.manifest = ReadJson(Path.Combine(this.recordDirectory, "manifest.json"));
        ((string?)this.manifest["schema"]).Should().Be(MainRecordSchema);
        var count = VerifyRecordFiles(this.recordDirectory, this.manifest, null);
        this.runView = ReadJson(Path.Combine(this.recordDirectory, "run-view.json"));
        this.output.WriteLine($"record of run {this.manifest["runId"]} on {this.manifest["headSha"]}: {count} file(s) match the manifest");
    }

    [When("each {string} leg's {string} files are restored and {string} runs over them with the recorded head SHA")]
    public Task WhenTheGateLegsAreVerified(string job, string folder, string command)
    {
        folder.Should().Be("TestResults");
        command.Should().Be("scripts/verify-acceptance-run.ps1 -Selection gate");
        return this.RestoreAndVerify(job, "gate");
    }

    [When("each {string} OS's {string} files are restored and {string} runs over them with the recorded head SHA")]
    public Task WhenTheProcessLegsAreVerified(string job, string folder, string command)
    {
        folder.Should().Be("TestResults/ci-only");
        command.Should().Be("scripts/verify-acceptance-run.ps1 -Selection ci-only");
        return this.RestoreAndVerify(job, "ci-only");
    }

    [Then("the record names the story main confirmation, event {string} and branch {string}")]
    public async Task ThenTheRecordNamesTheConfirmation(string eventName, string branch)
    {
        var sha = await MainConfirmation.Value;
        foreach (var record in new[] { this.manifest!, this.runView! })
        {
            ((string?)record["headSha"]).Should().Be(sha, "the record is of the story main confirmation");
            ((string?)record["event"]).Should().Be(eventName);
            ((string?)record["headBranch"]).Should().Be(branch);
            ((long?)record["runId"]).Should().Be((long?)this.manifest!["runId"]);
        }

        ((string?)this.runView!["status"]).Should().Be("completed");
        this.output.WriteLine($"run {this.manifest!["runId"]}: {eventName} on {branch} at {sha}");
    }

    [Then("the run view lists the four {string} jobs, each {string} and {string}")]
    public void ThenTheBuildJobsSucceeded(string prefix, string completed, string success)
    {
        var jobs = Jobs(this.runView!).Where(j => j.Name.StartsWith(prefix + " (", StringComparison.Ordinal)).ToList();
        jobs.Select(j => j.Name).Should().BeEquivalentTo(Legs.Select(l => $"{prefix} ({l.Replace("/", ", ", StringComparison.Ordinal)})"));
        jobs.Should().OnlyContain(j => j.Status == completed && j.Conclusion == success, "every {0} leg is {1}/{2}", prefix, completed, success);
    }

    [Then("at that commit every {string} {string} case is a harness case, and this checkout has the same {string} harness cases")]
    public async Task ThenTheGateSetIsTheHarnessGateSet(string active, string gate, string gateAgain)
    {
        gateAgain.Should().Be(gate);
        var atCommit = await LedgerSnapshot.AtCommitAsync(await MainConfirmation.Value);
        var harness = atCommit.HarnessCases().Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        var gateSet = atCommit.Cases.Where(c => c.Tags.Contains(active) && c.Tags.Contains(gate)).ToList();
        gateSet.Where(c => !harness.Contains(c.Key)).Select(c => c.Key).Should().BeEmpty("every {0} {1} case is a harness case at the confirmation", active, gate);
        var checkout = LedgerSnapshot.FromCheckout().HarnessCases().Where(c => c.Tags.Contains(gate)).Select(c => c.Key);
        checkout.Should().BeEquivalentTo(gateSet.Select(c => c.Key), "the harness gate set has not changed since the confirmation");
        this.scenarioContext["gateCases"] = gateSet.Count;
        this.output.WriteLine($"{gateSet.Count} {active} {gate} case(s), all harness");
    }

    [Then("on each of the four legs the verifier exits {int} with {string} equal to those cases, {string}, {string}, {string} and {string} empty and {string} {int}")]
    public void ThenEachGateLegVerifies(int exitCode, string ledgerCases, string missing, string unexpected, string duplicates, string failed, string notExecuted, int count)
    {
        var expected = (int)this.scenarioContext["gateCases"];
        this.verifications.Should().HaveCount(4, "the record holds the four build-and-test legs");
        foreach (var (leg, (run, verification)) in this.verifications)
        {
            run.ExitCode.Should().Be(exitCode, "{0}: {1}", leg, run.Describe());
            verification.Should().NotBeNull("{0}: the verifier prints its RunVerification", leg);
            ((int?)verification![ledgerCases]).Should().Be(expected, "{0}: the gate runs the owed gate set", leg);
            foreach (var set in new[] { "caseRows", "trxTests" })
            {
                foreach (var name in new[] { missing, unexpected, duplicates })
                {
                    verification[set]![name].Should().BeOfType<JsonArray>().Which.Should().BeEmpty("{0}: {1}.{2}", leg, set, name);
                }
            }

            verification[failed].Should().BeOfType<JsonArray>().Which.Should().BeEmpty("{0}: {1}", leg, failed);
            ((int?)verification[notExecuted]).Should().Be(count, "{0}: {1}", leg, notExecuted);
            ((bool?)verification["passed"]).Should().BeTrue(leg);
            this.output.WriteLine($"{leg}: {ledgerCases} {expected}, journal {verification["journalCases"]}, TRX {verification["trxResults"]}, {notExecuted} {count}");
        }
    }

    [Then("the run view lists exactly {string} of {string}, each {string} and {string}")]
    public void ThenTheProcessJobsSucceeded(string names, string prefix, string completed, string success)
    {
        var jobs = Jobs(this.runView!).Where(j => j.Name.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        jobs.Select(j => j.Name).Should().BeEquivalentTo(SplitList(names), "the run has exactly both process jobs");
        jobs.Should().OnlyContain(j => j.Status == completed && j.Conclusion == success, "both {0} jobs are {1}/{2}", prefix, completed, success);
    }

    [Then("on each OS the verifier exits {int} with {string} {int} and {string} empty")]
    public void ThenEachProcessLegVerifies(int exitCode, string notExecuted, int count, string failed)
    {
        this.verifications.Should().HaveCount(2, "the record holds both OSes");
        foreach (var (os, (run, verification)) in this.verifications)
        {
            run.ExitCode.Should().Be(exitCode, "{0}: {1}", os, run.Describe());
            verification.Should().NotBeNull("{0}: the verifier prints its RunVerification", os);
            ((string?)verification!["selection"]).Should().Be("ci-only", os);
            ((int?)verification[notExecuted]).Should().Be(count, "{0}: {1}", os, notExecuted);
            verification[failed].Should().BeOfType<JsonArray>().Which.Should().BeEmpty("{0}: {1}", os, failed);
            ((bool?)verification["passed"]).Should().BeTrue(os);
        }
    }

    [Then("on each OS every {string} {string} harness case has a result in the {string} TRX, every one {string}")]
    public async Task ThenTheCiOnlyCasesPassed(string active, string ciOnly, string project, string passed)
    {
        static List<string> CiOnlyIds(LedgerSnapshot snapshot, string active, string ciOnly) => snapshot.HarnessCases()
            .Where(c => c.Tags.Contains(active) && c.Tags.Contains(ciOnly))
            .Select(c => c.CatalogId!).Distinct(StringComparer.Ordinal).ToList();

        var ids = CiOnlyIds(await LedgerSnapshot.AtCommitAsync(await MainConfirmation.Value), active, ciOnly);
        ids.Should().NotBeEmpty("the harness has {0} {1} cases at the confirmation", active, ciOnly);
        CiOnlyIds(LedgerSnapshot.FromCheckout(), active, ciOnly).Should().BeEquivalentTo(ids, "the harness {0} {1} set has not changed since the confirmation", active, ciOnly);
        foreach (var (os, results) in this.restored)
        {
            var all = ResultsWithClass(FindTrx(results, $"{project}.dll"));
            foreach (var id in ids)
            {
                var mine = all.Where(r => r.Name.StartsWith(id.ToLowerInvariant() + "-", StringComparison.Ordinal)).ToList();
                mine.Should().NotBeEmpty("{0}: the {1} TRX has a result of {2}", os, project, id);
                mine.Where(r => r.Outcome != passed).Select(r => $"{r.Name}: {r.Outcome}").Should().BeEmpty("{0}: every {1} result is {2}", os, id, passed);
                this.output.WriteLine($"{os}: {id}: {string.Join(", ", mine.Select(r => $"{r.Name} {r.Outcome}"))}");
            }
        }
    }

    // ---------------- The story main confirmation has every gate leg green ----------------

    [Given("the story main confirmation, the first-parent commit of this checkout that changed {string} to {string} in {string}")]
    public async Task GivenTheStoryMainConfirmation(string before, string after, string file)
    {
        before.Should().Be(ConfirmationRemoved);
        file.Should().Be(StagesFile);
        this.confirmation = await MainConfirmation.Value;
        var patch = Lines(await Git("show", "--format=", "-U0", this.confirmation, "--", file));
        patch.Should().Contain(l => Regex.IsMatch(l, $@"^-\s*{Regex.Escape(before)}\s*$"), "the confirmation removes '{0}'", before);
        patch.Should().Contain(l => Regex.IsMatch(l, $@"^\+\s*{Regex.Escape(after)}\s*$"), "the confirmation writes '{0}'", after);
        this.output.WriteLine($"story main confirmation: {this.confirmation}");
    }

    [Given("the committed verifier record {string}")]
    public void GivenTheVerifierRecord(string folder)
    {
        this.recordDirectory = RepoPath(folder);
        this.manifest = ReadJson(Path.Combine(this.recordDirectory, "manifest.json"));
        ((string?)this.manifest["schema"]).Should().Be(GateLegsSchema);
        this.runView = ReadJson(Path.Combine(this.recordDirectory, "run-view.json"));
    }

    [When("{string} replays it with {string}, requiring these scenarios")]
    public async Task WhenTheGateLegsVerifierReplays(string script, string options, DataTable table)
    {
        script.Should().Be("scripts/verify-gate-legs.ps1");
        options.Should().Be("-HeadSha <that SHA> -Event push -FromRecord <record>");
        this.requiredScenarios = table.Rows.Select(r => r["scenario"]).ToList();
        this.replay = await RunAsync(
            StartInfo("pwsh", RepoRoot,
            [
                "-NoProfile", "-NonInteractive", "-File", RepoPath(script), "-HeadSha", this.confirmation!, "-Event", "push",
                "-FromRecord", this.recordDirectory!, "-RequiredE2ETest", string.Join(',', this.requiredScenarios),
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

    [Then("the recorded run lists each of the four {string} and four {string} jobs once, each {string} and {string}")]
    public void ThenEveryGateLegSucceeded(string build, string e2e, string completed, string success)
    {
        var jobs = Jobs(this.runView!);
        foreach (var prefix in new[] { build, e2e })
        {
            foreach (var leg in Legs)
            {
                var name = $"{prefix} ({leg.Replace("/", ", ", StringComparison.Ordinal)})";
                var job = jobs.Where(j => j.Name == name).Should().ContainSingle("{0} runs once", name).Subject;
                job.Status.Should().Be(completed, name);
                job.Conclusion.Should().Be(success, name);
            }
        }
    }

    [Then("each of the four {string} TRX of {string} has each required scenario {string}")]
    public void ThenEachE2ETrxPassesTheRequiredScenarios(string prefix, string assembly, string passed)
    {
        var files = this.manifest!["files"]!.AsArray().Select(f => (string)f!["path"]!).Where(p => p.StartsWith(prefix + "-results-", StringComparison.Ordinal)).ToList();
        files.Should().HaveCount(4, "the record holds the four {0} TRX", prefix);
        foreach (var file in files)
        {
            using var stream = new MemoryStream(Gunzip(Path.Combine(this.recordDirectory!, file)));
            var trx = XDocument.Load(stream);
            Storages(trx).Should().Contain(s => s.EndsWith(assembly, StringComparison.OrdinalIgnoreCase), "{0} is the TRX of {1}", file, assembly);
            var results = ResultsWithClass(trx);
            results.Where(r => r.Outcome is "Failed" or "Error" or "Timeout" or "Aborted").Select(r => $"{r.Name}: {r.Outcome}").Should().BeEmpty("{0} has no red result", file);
            foreach (var name in this.requiredScenarios)
            {
                results.Where(r => r.Name == name).Should().ContainSingle("{0} runs '{1}' once", file, name).Which.Outcome.Should().Be(passed, "{0}: {1}", file, name);
            }

            this.output.WriteLine($"{file}: {results.Count} result(s), the {this.requiredScenarios.Count} required scenario(s) {passed}");
        }
    }

    [Then("the record's manifest names that SHA, event {string} and branch {string}")]
    public void ThenTheManifestNamesTheConfirmation(string eventName, string branch)
    {
        ((string?)this.manifest!["headSha"]).Should().Be(this.confirmation);
        ((string?)this.manifest["event"]).Should().Be(eventName);
        ((string?)this.manifest["headBranch"]).Should().Be(branch);
        Strings(this.manifest["requiredE2ETest"]!.AsArray()).Should().Equal(this.requiredScenarios, "the record was written requiring the same scenarios");
        ((string?)this.runView!["headSha"]).Should().Be(this.confirmation);
    }

    [Then("no acceptance suite under {string} and no {string} step reads {string}")]
    public void ThenNoGatingScenarioReadsTheRecord(string suites, string feature, string evidence)
    {
        Directory.GetFiles(RepoPath(suites), "*.yml").Where(f => File.ReadAllText(f).Contains(evidence, StringComparison.Ordinal))
            .Select(Path.GetFileName).Should().BeEmpty("no acceptance suite reads {0}", evidence);
        var path = Directory.GetFiles(RepoPath("tests/Features"), feature, SearchOption.AllDirectories).Should().ContainSingle().Subject;
        File.ReadLines(path).Select(l => l.Trim()).Where(l => FeatureStep.IsMatch(l) && l.Contains(evidence, StringComparison.Ordinal))
            .Should().BeEmpty("no step of {0} reads {1}", feature, evidence);
    }

    // ---------------- Both process legs confirm the same recovery run ----------------

    [Given("the committed {string} and the verifier record {string}")]
    public async Task GivenTheProcessCheckAndRecord(string check, string folder)
    {
        this.processCheck = ReadJson(RepoPath(check));
        this.GivenTheVerifierRecord(folder);
        this.confirmation = await MainConfirmation.Value;
    }

    [When("their identities and jobs are read")]
    public void WhenTheIdentitiesAreRead()
    {
        this.runView = this.processCheck;
        Jobs(this.processCheck!).Should().NotBeEmpty("the check lists its jobs");
    }

    [Then("the JSON names the record's run id and the story main confirmation, with event {string} and branch {string}")]
    public void ThenTheCheckIsTheSameRun(string eventName, string branch)
    {
        ((long?)this.processCheck!["runId"]).Should().Be((long?)this.manifest!["runId"], "the check is of the verifier record's run");
        ((string?)this.processCheck["headSha"]).Should().MatchRegex(Sha.ToString()).And.Be(this.confirmation).And.Be((string?)this.manifest["headSha"]);
        ((string?)this.processCheck["event"]).Should().Be(eventName);
        ((string?)this.processCheck["headBranch"]).Should().Be(branch);
        ((string?)this.manifest["event"]).Should().Be(eventName);
        ((string?)this.manifest["headBranch"]).Should().Be(branch);
    }

    [Then("it lists exactly {string}, each {string} and {string}")]
    public void ThenItListsBothProcessJobs(string names, string completed, string success)
    {
        var jobs = Jobs(this.processCheck!);
        jobs.Select(j => j.Name).Should().BeEquivalentTo(SplitList(names), "the check lists exactly both process jobs");
        jobs.Should().OnlyContain(j => j.Status == completed && j.Conclusion == success, "both jobs are {0}/{1}", completed, success);
    }

    // ---------------- The index preserves the authorized closures and their failed history ----------------

    [Given("{string}, the checkout's ledger and its first-parent history")]
    public void GivenTheIndex(string document)
    {
        document.Should().Be(ClosingIndex);
        File.Exists(RepoPath(document)).Should().BeTrue("{0} is committed", document);
        this.indexLines = File.ReadAllText(RepoPath(document)).ReplaceLineEndings("\n").Split('\n');
    }

    [When("its entries are parsed")]
    public void WhenTheIndexIsParsed()
    {
        (this.indexEntries, var tail) = ParseSections(this.indexLines, "### ");
        this.indexRecovery = tail.SingleOrDefault(s => s.Heading == "## Recovery: #221");
        this.output.WriteLine($"{this.indexEntries.Count} entries: {string.Join(", ", this.indexEntries.Select(e => e.Heading))}");
    }

    [Then("its first line declares a supplemental index whose records are {string} and {string}")]
    public void ThenTheFirstLineDeclaresTheIndex(string description, string comment)
    {
        var first = this.indexLines[0];
        first.Should().Contain("is a supplemental index, not the evidence record").And.Contain(description).And.Contain(comment);
    }

    [Then("it lists exactly these closures, in this order, each closedIn the ledger's, its merge a first-parent commit of this checkout whose ledger gave the stage the written closedIn")]
    public async Task ThenTheIndexListsTheClosures(DataTable table)
    {
        this.indexEntries.Select(e => e.Heading).Should().Equal(table.Rows.Select(r => $"### {r["stage"]}, {r["pr"]}"));
        var snapshot = LedgerSnapshot.FromCheckout();
        var firstParents = Lines(await Git("rev-list", "--first-parent", "HEAD")).ToHashSet(StringComparer.Ordinal);
        foreach (var (entry, row) in this.indexEntries.Zip(table.Rows))
        {
            var stage = row["stage"];
            var closedIn = Unquote(entry.Field("closedIn"));
            closedIn.Should().Be(snapshot.Stage(stage).ClosedIn).And.Be("pr-" + row["pr"].TrimStart('#'));
            Unquote(entry.Field("stage")).Should().Be(stage);
            Unquote(entry.Field("closedIn written by the merge")).Should().Be(row["written"]);
            var merge = Unquote(entry.Field("merge"));
            merge.Should().MatchRegex(Sha.ToString());
            firstParents.Should().Contain(merge, "{0}'s merge is a first-parent commit of this checkout", stage);
            var ledger = AcceptanceBinding.CallStatic("OpaNet.Acceptance.Ledger.StageLedger", "Parse", await Git("show", $"{merge}:{StagesFile}"))!;
            var atMerge = AcceptanceBinding.Call(ledger, "Find", stage)!;
            ((string?)AcceptanceBinding.Get(atMerge, "ClosedIn")).Should().Be(row["written"], "{0}'s merge wrote closedIn {1}", stage, row["written"]);
            this.output.WriteLine($"{stage}: {closedIn}, merge {merge[..7]} wrote {row["written"]}");
        }
    }

    [Then("each entry has its own head, its PR run and push run with their conclusions, and four {string} legs each in seconds or {string} with a reason, none naming recovery head {string} or PR run {string}")]
    public void ThenEachEntryKeepsItsHistory(string durations, string unavailable, string recoveryHead, string recoveryRun)
    {
        foreach (var entry in this.indexEntries)
        {
            var head = Unquote(entry.Field("head"));
            head.Should().MatchRegex(Sha.ToString(), entry.Heading).And.NotStartWith(recoveryHead);
            entry.Field("PR run").Should().MatchRegex(@"^\d+ `(success|failure|cancelled)`", entry.Heading);
            entry.Field("push run").Should().MatchRegex(@"^\d+ `(success|failure|cancelled)`", entry.Heading);
            CheckLegs(entry.Heading, entry.Field(durations), unavailable);
            var text = string.Join('\n', entry.Lines);
            text.Should().NotContain(recoveryHead, entry.Heading).And.NotContain(recoveryRun, entry.Heading);
        }
    }

    [Then("each entry's mainGateRun is the shared confirmation {string}, push run {string}")]
    public void ThenEachEntrySharesTheConfirmation(string merge, string run)
    {
        foreach (var entry in this.indexEntries)
        {
            entry.Field("mainGateRun").Should().StartWith($"`{merge}`, push run {run} `success`", entry.Heading);
        }

        this.indexLines.Should().Contain(l => l.Contains("merge `" + merge, StringComparison.Ordinal) && l.Contains("(#221)", StringComparison.Ordinal), "the index names the shared confirmation in full");
    }

    [Then("the {string} section follows every entry and names {string}, {string}, {string} and {string}")]
    public void ThenTheRecoverySectionIsSeparate(string heading, string head, string prRun, string merge, string pushRun)
    {
        this.indexRecovery.Should().NotBeNull("the index has a '## {0}' section", heading);
        this.indexRecovery!.Start.Should().BeGreaterThan(this.indexEntries.Max(e => e.Start), "the recovery follows every entry");
        Unquote(this.indexRecovery.Field("recovery head")).Should().Be(head);
        Unquote(this.indexRecovery.Field("merge")).Should().Be(merge);
        this.indexRecovery.Field("PR run").Should().StartWith($"{prRun} `success`");
        this.indexRecovery.Field("push run").Should().StartWith($"{pushRun} `success`");
        CheckLegs(heading, this.indexRecovery.Field("recovery gateDurations"), "unavailable");
    }

    [Then("no line labels a closure {string} or {string}")]
    public void ThenNoClosureIsRelabelled(string fresh, string reversed)
    {
        var label = new Regex($@"\b({fresh}|{reversed})\s+closure|closure\b[^.]*\b(is|was)\s+({fresh}|{reversed})\b|\b{reversed}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        this.indexLines.Where(l => label.IsMatch(l)).Should().BeEmpty("no closure is labelled {0} or {1}", fresh, reversed);
    }

    // ---------------- The draft carries seven records, the recovery section and measured durations ----------------

    [Given("the closing draft, {string} when the worktree has one, else its copy in the record {string}, whose files match its manifest's SHA-256")]
    public void GivenTheClosingDraft(string local, string folder)
    {
        this.recordDirectory = this.MaterializeRecord(folder, null);
        this.manifest = ReadJson(Path.Combine(this.recordDirectory, "manifest.json"));
        ((string?)this.manifest["schema"]).Should().Be(DraftRecordSchema);
        var count = VerifyRecordFiles(this.recordDirectory, this.manifest, null);
        var committed = File.ReadAllText(Path.Combine(this.recordDirectory, "pr-description.md")).ReplaceLineEndings("\n");
        var worktree = RepoPath(local);
        if (File.Exists(worktree))
        {
            File.ReadAllText(worktree).ReplaceLineEndings("\n").Should().Be(committed, "{0} is the draft the record holds", local);
        }

        this.draft = committed;
        this.output.WriteLine($"draft from {(File.Exists(worktree) ? local : folder + "/pr-description.md")}; record: {count} file(s) match the manifest");
    }

    [When("its records, its recovery section and the downloaded {string} acceptance TRX files are read")]
    public void WhenTheDraftIsRead(string artifacts)
    {
        artifacts.Should().Be("test-results-*");
        (this.records, var tail) = ParseSections(this.draft!.Split('\n'), "### Record: ");
        this.recovery = tail.SingleOrDefault(s => s.Heading == "## Recovery: #221");
        foreach (var folder in Directory.GetDirectories(Path.Combine(this.recordDirectory!, "durations")))
        {
            var legs = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var file in Directory.GetFiles(folder, "*.trx.gz"))
            {
                var bytes = Gunzip(file);
                Encoding.UTF8.GetString(bytes).Should().Contain("OpaNet.Acceptance.MsTest", "{0} is an acceptance TRX", file);
                using var stream = new MemoryStream(bytes);
                var times = XDocument.Load(stream).Root!.Element(XName.Get("Times", TrxNamespace))!;
                var start = DateTimeOffset.Parse((string)times.Attribute("start")!, CultureInfo.InvariantCulture);
                var finish = DateTimeOffset.Parse((string)times.Attribute("finish")!, CultureInfo.InvariantCulture);
                var leg = Path.GetFileName(file)[..^".trx.gz".Length];
                var dash = leg.LastIndexOf('-');
                legs[$"{leg[..dash]}/{leg[(dash + 1)..]}"] = (finish - start).TotalSeconds;
            }

            this.measured[Path.GetFileName(folder)] = legs;
        }

        this.output.WriteLine($"{this.records.Count} record(s); TRX of {string.Join(", ", this.measured.Select(m => $"#{m.Key} ({m.Value.Count})"))}");
    }

    [Then("it has exactly one record for each of {string}, in that order")]
    public void ThenItHasSevenRecords(string prs)
    {
        this.records.Select(r => r.Heading[(r.Heading.LastIndexOf(' ') + 1)..]).Should().Equal(SplitList(prs));
    }

    [Then(@"^each record has every D-51 \(e\) field, each a value or ""([^""]*)"" with a reason$")]
    public void ThenEachRecordHasEveryField(string unavailable, DataTable table)
    {
        foreach (var record in this.records)
        {
            foreach (var field in table.Rows.Select(r => r["field"]))
            {
                var value = record.Field(field);
                value.Should().NotBeNullOrWhiteSpace("{0}: {1}", record.Heading, field);
                if (value.StartsWith(unavailable, StringComparison.Ordinal))
                {
                    value.Should().MatchRegex($@"^{unavailable} \(.+\)$", "{0}: {1} gives its reason", record.Heading, field);
                }
            }
        }
    }

    [Then("each record's stage, closedIn, headSha and mergeCommit match the ledger and {string}")]
    public void ThenEachRecordMatchesTheIndex(string document)
    {
        var snapshot = LedgerSnapshot.FromCheckout();
        var (entries, _) = ParseSections(File.ReadAllText(RepoPath(document)).ReplaceLineEndings("\n").Split('\n'), "### ");
        entries.Should().HaveSameCount(this.records);
        foreach (var (record, entry) in this.records.Zip(entries))
        {
            var stage = Unquote(record.Field("stage"));
            stage.Should().Be(Unquote(entry.Field("stage")));
            Unquote(record.Field("closedIn")).Should().Be(snapshot.Stage(stage).ClosedIn).And.Be(Unquote(entry.Field("closedIn")));
            Unquote(record.Field("headSha")).Should().Be(Unquote(entry.Field("head")), stage);
            Unquote(record.Field("mergeCommit")).Should().Be(Unquote(entry.Field("merge")), stage);
            record.Field("gateRuns[]").Should().StartWith($"run {entry.Field("PR run").Split(' ')[0]} (`pull_request`", stage);
            record.Field("pushRun").Should().StartWith($"run {entry.Field("push run").Split(' ')[0]} (`push`", stage);
        }
    }

    [Then("each {string} value equals that leg's {string} TRX {string} finish minus start, and each leg without that TRX is {string} with a reason")]
    public void ThenEachDurationIsMeasured(string field, string project, string times, string unavailable)
    {
        project.Should().Be("OpaNet.Acceptance.MsTest");
        times.Should().Be("TestRun/Times");
        foreach (var record in this.records)
        {
            var pr = PullRequestOf(record);
            this.CheckMeasured(record.Heading, pr, record.Field(field), unavailable);
        }
    }

    [Then("every record with a leg over {int} s has a {string} note naming its legs, slowest cases, cause, {string} remedy, owner and approving reviewer, and every other record's is {string}")]
    public void ThenOverrunsHaveNotes(int budget, string field, string remedy, string none)
    {
        foreach (var record in this.records)
        {
            var legs = this.measured.GetValueOrDefault(PullRequestOf(record)) ?? [];
            var over = legs.Where(l => l.Value > budget).Select(l => l.Key).ToList();
            var note = record.Field(field);
            if (over.Count == 0)
            {
                note.Should().StartWith(none, "{0} has no leg over {1} s", record.Heading, budget);
                continue;
            }

            foreach (var expected in over.Concat(["slowest", "cause", remedy, "owner", "reviewer"]))
            {
                note.Should().Contain(expected, "{0}: the overrun note names {1}", record.Heading, expected);
            }
        }
    }

    [Then("the recovery section names head {string}, PR run {string}, merge {string} and push run {string}, four durations under {int} s equal to #221's TRX, a {string} exit {int} and both {string} jobs {string}")]
    public void ThenTheRecoverySectionIsComplete(string head, string prRun, string merge, string pushRun, int budget, string script, int exitCode, string job, string success)
    {
        this.recovery.Should().NotBeNull("the draft has its recovery section");
        var r = this.recovery!;
        Unquote(r.Field("recovery head")).Should().Be(head);
        r.Field("PR run").Should().StartWith($"{prRun} (`pull_request`").And.EndWith($"`{success}`)");
        Unquote(r.Field("merge")).Should().Be(merge);
        r.Field("push run").Should().Be($"{pushRun} `{success}`");
        this.CheckMeasured(r.Heading, "221", r.Field("recovery gateDurations[]"), "unavailable");
        this.measured["221"].Should().HaveCount(4).And.OnlyContain(l => l.Value < budget, "every recovery leg is under {0} s", budget);
        var gateLegs = r.Field(script.Replace(".ps1", string.Empty, StringComparison.Ordinal));
        gateLegs.Should().Contain($"scripts/{script} -HeadSha {head} -PullRequest 221 -RunId {prRun}").And.Contain($"exit {exitCode}:").And.Contain("verify-gate-legs: verified");
        var process = r.Lines.Should().ContainSingle(l => l.StartsWith($"- {job} (", StringComparison.Ordinal)).Subject;
        process.Should().Contain($"{job} (ubuntu-latest) `completed`/`{success}`").And.Contain($"{job} (windows-latest) `completed`/`{success}`");

        var view = ReadJson(Path.Combine(this.recordDirectory!, "runs", $"{prRun}.json"));
        ((string?)view["headSha"]).Should().Be(head);
        Jobs(view).Where(j => j.Name.StartsWith(job + " (", StringComparison.Ordinal)).Should().HaveCount(2).And.OnlyContain(j => j.Conclusion == success);
    }

    [Then("the H2 record holds the {string} block and the draft has no crew verdict, approval or {string} text")]
    public void ThenTheDraftHoldsNoVerdict(string block, string comment)
    {
        var h2 = this.records.Should().ContainSingle(r => r.Heading.StartsWith("### Record: stage-h2,", StringComparison.Ordinal)).Subject;
        h2.Field("baselineCapture[]").Should().Contain(block);
        this.draft.Should().NotContain(comment);
        this.draft!.Split('\n').Where(l => Regex.IsMatch(l, @"\b(verdict|approved|approval|approves|LGTM)\b", RegexOptions.IgnoreCase))
            .Should().BeEmpty("the draft holds no crew verdict or approval");
        this.draft.Should().Contain("<!-- gate-evidence:begin -->").And.Contain("<!-- gate-evidence:end -->");
    }

    // ---------------- Out-of-scope actions stay stubs and unused ----------------

    [Given("the loaded {string} assembly and its {string} registrations")]
    public void GivenTheRegistrations(string assembly, string extension)
    {
        AcceptanceBinding.BindingAssembly.GetName().Name.Should().Be(assembly);
        var registrations = (IEnumerable)AcceptanceBinding.Get(AcceptanceBinding.New($"{assembly}.{extension}"), "Actions")!;
        this.handlers = registrations.Cast<object>().ToDictionary(
            r => (string)AcceptanceBinding.Get(r, "Name")!, r => (Delegate)AcceptanceBinding.Get(r, "Handler")!, StringComparer.Ordinal);
        this.output.WriteLine($"{this.handlers.Count} registered action(s)");
    }

    [When("each of {string} is invoked with a fake request")]
    public async Task WhenEachHandlerIsInvoked(string actions)
    {
        foreach (var action in SplitList(actions))
        {
            this.handlers.Should().ContainKey(action);
            Exception? caught = null;
            try
            {
                var result = this.handlers[action].DynamicInvoke(AcceptanceBinding.FakeRequest(action, string.Empty));
                switch (result)
                {
                    case Task task:
                        await task;
                        break;
                    case ValueTask valueTask:
                        await valueTask;
                        break;
                }
            }
            catch (TargetInvocationException e) when (e.InnerException is not null)
            {
                caught = e.InnerException;
            }
            catch (Exception e)
            {
                caught = e;
            }

            this.thrown[action] = caught;
            this.output.WriteLine($"{action}: {caught?.GetType().FullName ?? "returned"}");
        }
    }

    [Then("each throws {string}")]
    public void ThenEachThrows(string exception)
    {
        this.thrown.Should().NotBeEmpty();
        foreach (var (action, caught) in this.thrown)
        {
            caught.Should().NotBeNull("{0} is a stub", action);
            caught!.GetType().Name.Should().Be(exception, "{0} is out of scope: {1}", action, caught.Message);
        }
    }

    [Then("none is in {string}")]
    public void ThenNoneIsImplemented(string property)
    {
        var dot = property.LastIndexOf('.');
        var implemented = ((IEnumerable<string>)AcceptanceBinding.Type($"OpaNet.Acceptance.{property[..dot]}").GetProperty(property[(dot + 1)..])!.GetValue(null)!).ToList();
        implemented.Should().NotBeEmpty();
        implemented.Should().NotIntersectWith(this.thrown.Keys, "no out-of-scope action is implemented");
    }

    // ---------------- helpers ----------------

    private static async Task<string> FindMainConfirmationAsync()
    {
        var found = Lines(await Git("log", "--first-parent", "-G", ConfirmationRemoved, "-1", "--format=%H", "HEAD", "--", StagesFile));
        found.Should().ContainSingle("a first-parent commit of this checkout changed '{0}' (fetch-depth: 0)", ConfirmationRemoved);
        return found[0];
    }

    private static string PullRequestOf(Section record) => record.Heading[(record.Heading.LastIndexOf('#') + 1)..];

    // Four legs, each "<os>/<configuration> <seconds> s" or "<os>/<configuration> unavailable (<reason>)".
    private static Dictionary<string, double?> CheckLegs(string heading, string value, string unavailable)
    {
        var segments = Regex.Split(value, @"; (?=(?:ubuntu|windows)-latest/)").Select(s => s.Trim()).ToArray();
        var legs = new Dictionary<string, double?>(StringComparer.Ordinal);
        foreach (var leg in Legs)
        {
            var segment = segments.Where(s => s.StartsWith(leg + " ", StringComparison.Ordinal)).Should().ContainSingle("{0} names {1} once", heading, leg).Subject;
            var m = Regex.Match(segment[(leg.Length + 1)..], $@"^(?:(?<s>\d+(?:\.\d+)?) s(?:; .*)?|{unavailable} \((?<why>.+)\))$");
            m.Success.Should().BeTrue("{0}: '{1}' is in seconds or {2} with a reason", heading, segment, unavailable);
            legs[leg] = m.Groups["s"].Success ? double.Parse(m.Groups["s"].Value, CultureInfo.InvariantCulture) : null;
        }

        return legs;
    }

    private void CheckMeasured(string heading, string pr, string value, string unavailable)
    {
        var legs = CheckLegs(heading, value, unavailable);
        var trx = this.measured.GetValueOrDefault(pr) ?? [];
        foreach (var (leg, seconds) in legs)
        {
            if (trx.TryGetValue(leg, out var actual))
            {
                seconds.Should().NotBeNull("{0}: {1} has an acceptance TRX, so it is measured", heading, leg);
                seconds!.Value.Should().BeApproximately(Math.Round(actual, 3), 0.0005, "{0}: {1} is its TRX finish minus start", heading, leg);
            }
            else
            {
                seconds.Should().BeNull("{0}: {1} has no acceptance TRX, so it is {2}", heading, leg, unavailable);
            }

            this.output.WriteLine($"{heading}: {leg} {(seconds is null ? unavailable : seconds.Value.ToString("0.###", CultureInfo.InvariantCulture) + " s")}");
        }
    }

    private async Task RestoreAndVerify(string job, string selection)
    {
        var source = Path.Combine(this.recordDirectory!, job);
        var fixture = this.NewFixture();
        foreach (var leg in Directory.GetDirectories(source).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(leg);
            var target = Directory.CreateDirectory(fixture.Combine(name)).FullName;
            foreach (var file in Directory.GetFiles(leg, "*.gz"))
            {
                File.WriteAllBytes(Path.Combine(target, Path.GetFileName(file)[..^3]), Gunzip(file));
            }

            this.restored[name] = target;
            var info = StartInfo("pwsh", RepoRoot,
            [
                "-NoProfile", "-NonInteractive", "-File", RepoPath("scripts/verify-acceptance-run.ps1"), "-ResultsDirectory", target,
                "-Selection", selection, "-HeadSha", (string)this.manifest!["headSha"]!,
            ]);
            info.Environment.Remove("GITHUB_EVENT_PATH");
            info.Environment.Remove("GITHUB_SHA");
            var run = await RunAsync(info, ProcessTimeout);
            this.output.WriteLine($"{name}: {run.Describe()}");
            this.verifications[name] = (run, ParseLastJsonObject(run.StdOut)?.AsObject());
        }
    }

    // A record keeps its manifest and text files loose and its per-file evidence (the gzipped TRX, journals, manifests and
    // run views the manifest names) in one evidence.tar.gz. The record is checked and replayed from a copy with that
    // archive unpacked in place; an entry may not replace a loose file, and the excluded subfolder (a nested record) is left out.
    private string MaterializeRecord(string folder, string? excluded)
    {
        var source = RepoPath(folder);
        var archive = Path.Combine(source, RecordArchive);
        File.Exists(archive).Should().BeTrue("{0} holds the record's evidence", archive);
        var target = Directory.CreateDirectory(this.NewFixture().Combine("record")).FullName;
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file).Replace('\\', '/');
            if (relative == RecordArchive || (excluded is not null && relative.StartsWith(excluded + "/", StringComparison.Ordinal)))
            {
                continue;
            }

            var destination = Path.Combine([target, .. relative.Split('/')]);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
        }

        using (var stream = File.OpenRead(archive))
        using (var gzip = new GZipStream(stream, CompressionMode.Decompress))
        {
            TarFile.ExtractToDirectory(gzip, target, overwriteFiles: false);
        }

        return target;
    }

    // Every file under the record, except manifest.json and the excluded subfolder, is named once with the SHA-256 of its
    // (uncompressed) bytes.
    private static int VerifyRecordFiles(string directory, JsonObject manifest, string? excluded)
    {
        var recorded = manifest["files"]!.AsArray().ToDictionary(f => (string)f!["path"]!, f => (string)f!["sha256"]!, StringComparer.Ordinal);
        var present = Directory.GetFiles(directory, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(directory, f).Replace('\\', '/'))
            .Where(f => f != "manifest.json" && (excluded is null || !f.StartsWith(excluded + "/", StringComparison.Ordinal)))
            .ToList();
        present.Should().BeEquivalentTo(recorded.Keys, "the record holds exactly the files its manifest names");
        foreach (var (path, sha) in recorded)
        {
            var full = Path.Combine([directory, .. path.Split('/')]);
            var bytes = path.EndsWith(".gz", StringComparison.Ordinal) ? Gunzip(full) : File.ReadAllBytes(full);
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant().Should().Be(sha, "{0} is the file the record was written with", path);
        }

        return recorded.Count;
    }

    // Sections headed by lines starting with the prefix, each up to the next heading; the trailing "## " sections apart.
    private static (List<Section> Entries, List<Section> Tail) ParseSections(string[] lines, string prefix)
    {
        var entries = new List<Section>();
        var tail = new List<Section>();
        Section? current = null;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd();
            if (line.StartsWith(prefix, StringComparison.Ordinal) || line.StartsWith("## ", StringComparison.Ordinal))
            {
                current = new Section(line, i, []);
                (line.StartsWith(prefix, StringComparison.Ordinal) ? entries : tail).Add(current);
            }
            else if (line.StartsWith('#'))
            {
                current = null;
            }
            else
            {
                current?.Lines.Add(line);
            }
        }

        return (entries, tail);
    }

    private static string Unquote(string value) => value.Trim().Trim('`');

    /// <summary>"Keyword text" of every step of the scenario <paramref name="title"/>, read from the committed feature.</summary>
    private static List<string> FeatureSteps(string title)
    {
        var path = RepoPath($"tests/Features/harness-IMPLEMENT-E2E-USING-/story-close-out/{FeatureFile}");
        var lines = File.ReadAllLines(path).Select(l => l.Trim()).ToList();
        var start = lines.IndexOf($"Scenario: {title}");
        start.Should().BeGreaterThanOrEqualTo(0, "the feature has the scenario '{0}'", title);
        var steps = lines.Skip(start + 1)
            .TakeWhile(l => !l.StartsWith("Scenario", StringComparison.Ordinal) && !l.StartsWith('@'))
            .Where(l => FeatureStep.IsMatch(l))
            .ToList();
        steps.Should().NotBeEmpty("the scenario '{0}' has steps", title);
        return steps;
    }

    private void Trace(string line)
    {
        this.trace.Add(line);
        this.output.WriteLine(line);
    }

    private TempDirFixture NewFixture()
    {
        var root = Environment.GetEnvironmentVariable("OPANET_E2E_FS_ROOT");
        var fixture = string.IsNullOrEmpty(root) ? new TempDirFixture() : new TempDirFixture(root);
        this.fixtures.Add(fixture);
        return fixture;
    }

    private static string FirstLine(string text) => text.ReplaceLineEndings("\n").Split('\n')[0];

    private static List<string> Lines(string text) =>
        text.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();

    private static List<string> SplitList(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static List<string> Strings(object? list) => ((IEnumerable)list!).Cast<object?>().Select(item => item is JsonNode node ? (string)node! : (string)item!).ToList();

    private static List<Job> Jobs(JsonObject view) =>
        view["jobs"]!.AsArray().Select(j => new Job((string)j!["name"]!, (string?)j["status"] ?? string.Empty, (string?)j["conclusion"] ?? string.Empty)).ToList();

    private static byte[] Gunzip(string path)
    {
        using var source = File.OpenRead(path);
        using var gzip = new GZipStream(source, CompressionMode.Decompress);
        using var buffer = new MemoryStream();
        gzip.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static JsonObject ReadJson(string path)
    {
        File.Exists(path).Should().BeTrue("{0} is committed", path);
        return JsonNode.Parse(File.ReadAllText(path))!.AsObject();
    }

    private static List<string> Storages(XDocument trx) =>
        trx.Descendants(XName.Get("UnitTest", TrxNamespace)).Select(t => (string?)t.Attribute("storage") ?? string.Empty).ToList();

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

    private sealed record Job(string Name, string Status, string Conclusion);

    /// <summary>A markdown section: its heading, the line it starts on and its lines up to the next heading.</summary>
    private sealed record Section(string Heading, int Start, List<string> Lines)
    {
        /// <summary>The value of the section's single <c>- key: value</c> line.</summary>
        public string Field(string key) =>
            this.Lines.Select(l => FieldLine.Match(l)).Where(m => m.Success && m.Groups["key"].Value == key)
                .Should().ContainSingle("{0} has one '{1}' line", this.Heading, key).Subject.Groups["value"].Value;
    }

    private sealed record LedgerCaseInfo(string File, string Name, string? CatalogId, List<string> Tags, List<string> Stages)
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

        // git ls-tree names each blob; a blob parsed once is reused.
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
            return cases.Where(c => c.Stages.Any(ids.Contains)).ToList();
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
                    cases.Add(new LedgerCaseInfo(
                        file,
                        (string)AcceptanceBinding.Get(c, "Name")!,
                        (string?)AcceptanceBinding.Get(tags, "CatalogId"),
                        Strings(AcceptanceBinding.Get(tags, "Tags")),
                        Strings(AcceptanceBinding.Get(tags, "Stages"))));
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
