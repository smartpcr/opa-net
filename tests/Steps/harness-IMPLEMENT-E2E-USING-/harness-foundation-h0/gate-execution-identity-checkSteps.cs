// -----------------------------------------------------------------------
// <copyright file="gate-execution-identity-checkSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:IMPLEMENT-E2E-USING-" is not a legal C# identifier (':' and '-'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.harness_foundation_h0;

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>gate-execution-identity-check.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase
/// "Harness Foundation H0", Stage 1.6 Gate Execution Identity Check). The committed
/// <c>scripts/verify-acceptance-run.ps1</c> and its Pester file run under <c>pwsh</c> as child processes over files in a
/// <see cref="TempDirFixture"/>; <c>WorkflowGuardTests</c>' private gate identity rule is invoked by reflection from the
/// built <c>OpaNet.Syntax.Tests</c>, loaded in its own <see cref="AssemblyLoadContext"/>; the gate-run scenario runs
/// the real <c>dotnet test --no-build</c> of both acceptance projects with the journal pointed into a
/// <see cref="TempDirFixture"/> (service:vstest-trx). Nothing is skipped: a missing <c>pwsh</c> or Pester 5 fails.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class GateExecutionIdentityCheckSteps
{
    private const string FeatureTitle = "harness_foundation_h0_gate_execution_identity_check";
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private const string BindingsDirectory = "tests/bdd/bindings/dotnet";
    private const string ExpectedFile = "acceptance-expected.json";
    private const string JournalFile = "acceptance-executed.jsonl";
    private const string SampleTrxFile = "acceptance.trx";
    private const string SampleHeadSha = "e2e0000000000000000000000000000000000016";
    private const string JournalVariable = "OPANET_ACCEPTANCE_JOURNAL";
    private const string GateJob = "build-and-test";
    private const string VerifyStepName = "Verify acceptance run identity";
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromMinutes(10);

    private readonly IReqnrollOutputHelper output;
    private readonly List<IDisposable> disposables = [];
    private readonly Dictionary<string, SampleCase> sampleCases = new(StringComparer.Ordinal);
    private readonly List<ProcessRun> gateRuns = [];

    private string? resultsDirectory;
    private string sampleSuite = string.Empty;
    private string sampleClass = string.Empty;
    private ProcessRun? verifier;
    private JsonObject? verification;
    private PesterSummary? pester;
    private string? pesterTest;
    private string? mutatedWorkflow;
    private IReadOnlyList<string> findings = [];

    public GateExecutionIdentityCheckSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    private static string RepoRoot { get; } = FindRepoRoot();

    private static string BuildConfiguration { get; } =
        typeof(GateExecutionIdentityCheckSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
            ?? throw new InvalidOperationException("The test assembly records no build configuration.");

    private static string TargetFramework { get; } = new DirectoryInfo(AppContext.BaseDirectory).Name;

    // The committed build.yml, embedded in this assembly as "workflows/build.yml" (no file-system I/O).
    private static string CommittedWorkflow =>
        EmbeddedResources.ReadText(typeof(GateExecutionIdentityCheckSteps).Assembly, "workflows/build.yml")
            .Replace("\r\n", "\n", StringComparison.Ordinal);

    [AfterScenario]
    public void Cleanup()
    {
        foreach (var disposable in Enumerable.Reverse(this.disposables))
        {
            disposable.Dispose();
        }

        this.disposables.Clear();
    }

    // ---------------- Verifier over synthetic files (service:local-fs) ----------------
    // The optional "row" column marks an examples row: the case is then the runtime's expanded name ("<case> [n=<row>]"),
    // journaled as { suite, case, row } and identified as suite/case#row; the catalogId is the case's first word.
    [Given("a verification results directory with the sample cases of suite {string} and test class {string}:")]
    public void GivenAResultsDirectoryWithSampleCases(string suite, string testClass, DataTable table)
    {
        this.resultsDirectory = this.NewDirectory();
        this.sampleSuite = suite;
        this.sampleClass = testClass;
        foreach (var row in table.Rows)
        {
            int? examplesRow = row.TryGetValue("row", out var text) && !string.IsNullOrWhiteSpace(text)
                ? int.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture)
                : null;
            this.sampleCases.Add(row["label"], new SampleCase(row["case"], examplesRow));
        }

        this.sampleCases.Should().NotBeEmpty();
        this.output.WriteLine($"results directory: {this.resultsDirectory}");
    }

    [Given("an acceptance-expected.json for selection {string} expecting the cases {string} as {int} ledger cases")]
    [When("an acceptance-expected.json for selection {string} expecting the cases {string} as {int} ledger cases")]
    public void GivenAnExpectedManifest(string selection, string labels, int ledgerCases)
    {
        var cases = this.Cases(labels);
        var manifest = new JsonObject
        {
            ["schema"] = "opanet-acceptance-expected/v1",
            ["selection"] = selection,
            ["headSha"] = SampleHeadSha,
            ["ledgerCases"] = ledgerCases,
            ["expectedCaseRows"] = new JsonArray(cases.Select(c => (JsonNode)new JsonObject
            {
                ["catalogId"] = c.CatalogId,
                ["suite"] = this.sampleSuite,
                ["case"] = c.Name,
                ["row"] = c.Row,
                ["stage"] = "stage-h1",
            }).ToArray()),
            ["expectedTrxTests"] = new JsonArray(cases.Select(c => (JsonNode)new JsonObject
            {
                ["testClass"] = this.sampleClass,
                ["displayName"] = c.Name,
            }).ToArray()),
        };
        File.WriteAllText(this.ResultsPath(ExpectedFile), manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    [Given("the acceptance journal holds the cases {string}")]
    [When("the acceptance journal holds the cases {string}")]
    public void GivenTheJournalHolds(string labels)
    {
        var lines = this.Cases(labels).Select(c => new JsonObject
        {
            ["suite"] = this.sampleSuite,
            ["case"] = c.Name,
            ["row"] = c.Row,
        }.ToJsonString());
        File.WriteAllLines(this.ResultsPath(JournalFile), lines);
    }

    [Given("the {string} TRX holds Passed results for the cases {string} with notExecuted {int}")]
    [When("the {string} TRX holds Passed results for the cases {string} with notExecuted {int}")]
    public void GivenTheTrxHolds(string dll, string labels, int notExecuted)
    {
        this.WriteTrx(dll, labels, string.Empty, notExecuted);
    }

    [Given("the {string} TRX holds results for the cases {string} with case {string} Failed and notExecuted {int}")]
    [When("the {string} TRX holds results for the cases {string} with case {string} Failed and notExecuted {int}")]
    public void GivenTheTrxHoldsAFailedResult(string dll, string labels, string failedLabel, int notExecuted)
    {
        SplitList(labels).Should().Contain(failedLabel, "the failed case is one of the TRX results");
        this.WriteTrx(dll, labels, failedLabel, notExecuted);
    }

    [When("{string} verifies the results directory")]
    public async Task WhenTheScriptVerifies(string script)
    {
        this.resultsDirectory.Should().NotBeNull("a results directory precedes the verification");
        var scriptPath = RepoPath(script);
        File.Exists(scriptPath).Should().BeTrue("{0} is committed", script);

        // A synthetic manifest names SampleHeadSha, not this checkout's commit. A real gate run's manifest names the D-12
        // head of HeadSha.FromProcess() in the child, which inherits this process's GITHUB_* variables and working
        // directory, so the verifier's own D-12 default must agree with it.
        string[] arguments = this.gateRuns.Count == 0
            ? ["-File", scriptPath, "-ResultsDirectory", this.resultsDirectory!, "-HeadSha", SampleHeadSha]
            : ["-File", scriptPath, "-ResultsDirectory", this.resultsDirectory!];
        this.verifier = await RunPwshAsync(arguments);
        this.output.WriteLine($"{this.verifier.Command} -> exit {this.verifier.ExitCode}");
        this.verification = ParseLastJsonObject(this.verifier.Stdout)?.AsObject();
        this.verification.Should().NotBeNull("the script prints a RunVerification JSON object.\n{0}", this.verifier.Describe());
        this.output.WriteLine(this.verification!.ToJsonString());
    }

    [Then("the verifier exits non-zero")]
    public void ThenTheVerifierExitsNonZero()
    {
        this.Verifier.ExitCode.Should().NotBe(0, this.Verifier.Describe());
        ((bool?)this.Verification["passed"]).Should().BeFalse();
        this.Verification["violations"]!.AsArray().Should().NotBeEmpty();
    }

    [Then("the verifier exits {int} with no violation")]
    public void ThenTheVerifierExits(int exitCode)
    {
        this.Verifier.ExitCode.Should().Be(exitCode, this.Verifier.Describe());
        ((bool?)this.Verification["passed"]).Should().BeTrue(this.Verifier.Describe());
        Strings(this.Verification["violations"]).Should().BeEmpty(this.Verifier.Describe());
    }

    [Then("the verifier's {word} comparison has missing {string}, unexpected {string} and duplicates {string}")]
    public void ThenTheComparisonHas(string set, string missing, string unexpected, string duplicates)
    {
        set.Should().BeOneOf("caseRows", "trxTests");
        var comparison = this.Verification[set]!.AsObject();
        foreach (var (kind, labels) in new[] { ("missing", missing), ("unexpected", unexpected), ("duplicates", duplicates) })
        {
            var expected = this.Cases(labels).Select(name => set == "caseRows" ? this.CaseRowId(name) : this.TrxTestId(name)).ToList();
            Strings(comparison[kind]).Should().Equal(expected, "{0}.{1}.\n{2}", set, kind, this.Verifier.Describe());
        }
    }

    [Then("the verifier reports {int} TRX results and {int} journal lines, so only identity catches the wrong subset")]
    public void ThenTheCountsAgree(int trxResults, int journalLines)
    {
        ((int?)this.Verification["trxResults"]).Should().Be(trxResults);
        ((int?)this.Verification["journalLines"]).Should().Be(journalLines);
        Strings(this.Verification["violations"])
            .Should().NotContain(v => v.Contains("differs from journal line count", StringComparison.Ordinal), "the counts agree");
    }

    // Rule 4 counts ledger cases (suite, catalogId), so the examples rows of one case count once.
    [Then("the verifier counts {int} ledger cases over {int} journal lines and {int} TRX results")]
    public void ThenTheVerifierCountsLedgerCases(int ledgerCases, int journalLines, int trxResults)
    {
        ((int?)this.Verification["ledgerCases"]).Should().Be(ledgerCases, this.Verifier.Describe());
        ((int?)this.Verification["journalCases"]).Should().Be(ledgerCases, "the journal's distinct ledger cases.\n{0}", this.Verifier.Describe());
        ((int?)this.Verification["journalLines"]).Should().Be(journalLines, this.Verifier.Describe());
        ((int?)this.Verification["trxResults"]).Should().Be(trxResults, this.Verifier.Describe());
    }

    [Then("the verifier's failed list names the case {string} as Failed, with TRX failed count {int}")]
    public void ThenTheVerifierReportsTheFailedResult(string label, int failedCount)
    {
        Strings(this.Verification["failed"]).Should().Equal([$"{this.TrxTestId(this.Case(label))}: Failed"], this.Verifier.Describe());
        ((int?)this.Verification["failedCount"]).Should().Be(failedCount, this.Verifier.Describe());
    }

    [Then("the verifier annotates the TRX result of case {string} as not Passed")]
    public void ThenTheVerifierAnnotatesTheFailedResult(string label)
    {
        this.ThenTheVerifierAnnotates($"TRX results not Passed: {this.TrxTestId(this.Case(label))}: Failed");
    }

    // Identity, counts and notExecuted all agree, so rule 3 (outcomes and the failed counter) is the only rule broken.
    [Then("every violation is an outcome violation, so only the failed outcome rejects the run")]
    public void ThenOnlyOutcomeViolations()
    {
        Strings(this.Verification["violations"]).Should().OnlyContain(
            v => v.StartsWith("TRX results not Passed: ", StringComparison.Ordinal)
                || v.StartsWith("TRX ResultSummary failed = ", StringComparison.Ordinal),
            this.Verifier.Describe());
    }

    [Then("the verifier annotates the journal missing case {string} and the journal unexpected case {string}")]
    public void ThenTheVerifierAnnotatesMissingAndUnexpected(string missing, string unexpected)
    {
        this.ThenTheVerifierAnnotates($"journal missing: {this.CaseRowId(this.Case(missing))}");
        this.ThenTheVerifierAnnotates($"journal unexpected: {this.CaseRowId(this.Case(unexpected))}");
    }

    [Then("the verifier annotates the journal duplicate case {string}")]
    public void ThenTheVerifierAnnotatesTheDuplicate(string label)
    {
        this.ThenTheVerifierAnnotates($"journal duplicates: {this.CaseRowId(this.Case(label))}");
    }

    [Then("the verifier annotates {string}")]
    public void ThenTheVerifierAnnotates(string violation)
    {
        Strings(this.Verification["violations"]).Should().Contain(violation, this.Verifier.Describe());
        this.Verifier.Stdout.Should().Contain($"::error::{violation}", "each violation is a GitHub Actions error annotation");
    }

    [Then("the verifier reports notExecuted {int}")]
    public void ThenTheVerifierReportsNotExecuted(int notExecuted)
    {
        ((int?)this.Verification["notExecuted"]).Should().Be(notExecuted, this.Verifier.Describe());
    }

    [When("the committed Pester test {string} of {string} runs")]
    public async Task WhenThePesterTestRuns(string testName, string testFile)
    {
        var path = RepoPath(testFile);
        File.Exists(path).Should().BeTrue("{0} is committed", testFile);
        var runner = Path.Combine(this.NewDirectory(), "run-pester.ps1");
        File.WriteAllText(runner, """
            param([string] $Path, [string] $FullName)
            $ErrorActionPreference = 'Stop'
            Import-Module Pester -MinimumVersion 5.0 -ErrorAction Stop
            $configuration = New-PesterConfiguration
            $configuration.Run.Path = $Path
            $configuration.Run.PassThru = $true
            $configuration.Filter.FullName = $FullName
            $configuration.Output.Verbosity = 'Detailed'
            $result = Invoke-Pester -Configuration $configuration
            [ordered]@{
                version = (Get-Module Pester).Version.ToString()
                passed  = $result.PassedCount
                failed  = $result.FailedCount
                skipped = $result.SkippedCount
                notRun  = $result.NotRunCount
                tests   = @($result.Tests | ForEach-Object { "$($_.ExpandedPath)=$($_.Result)" })
            } | ConvertTo-Json -Compress
            """);

        this.pesterTest = $"verify-acceptance-run.ps1.{testName}";
        var run = await RunPwshAsync(["-File", runner, "-Path", path, "-FullName", this.pesterTest]);
        this.output.WriteLine($"{run.Command} -> exit {run.ExitCode}");
        var summary = ParseLastJsonObject(run.Stdout);
        summary.Should().NotBeNull("the Pester runner prints a summary; Pester 5 must be installed for pwsh.\n{0}", run.Describe());
        this.pester = new PesterSummary(
            (string)summary!["version"]!,
            (int)summary["passed"]!,
            (int)summary["failed"]!,
            (int)summary["skipped"]!,
            (int)summary["notRun"]!,
            Strings(summary["tests"]),
            run);
        this.output.WriteLine($"Pester {this.pester.Version}: {string.Join(", ", this.pester.Tests)}");
    }

    // The FullName filter leaves every other test of the file NotRun; only the named test may run, and it must pass.
    [Then("Pester {int} reports that test Passed as the only selected test, with {int} failed or skipped")]
    public void ThenPesterReports(int major, int failedOrSkipped)
    {
        this.pester.Should().NotBeNull();
        var summary = this.pester!;
        Version.Parse(summary.Version).Major.Should().BeGreaterThanOrEqualTo(major);
        summary.Passed.Should().Be(1, summary.Run.Describe());
        summary.Tests.Where(t => !t.EndsWith("=NotRun", StringComparison.Ordinal))
            .Should().Equal([$"{this.pesterTest}=Passed"], summary.Run.Describe());
        (summary.Failed + summary.Skipped).Should().Be(failedOrSkipped, summary.Run.Describe());
        summary.Run.ExitCode.Should().Be(0, summary.Run.Describe());
    }

    // ---------------- Workflow rules (in-process) ----------------
    [Given("the gate identity rule {string} of the built {string}")]
    public void GivenTheGateIdentityRule(string rule, string project)
    {
        rule.Should().Be($"{GateRule.TypeName}.{GateRule.MethodName}");
        project.Should().Be(GateRule.Project);
        this.output.WriteLine($"rule: {GateRule.Method.Value.DeclaringType!.Assembly.Location}");
    }

    [Given("the committed {string} yields no gate identity finding")]
    public void GivenTheCommittedWorkflowPasses(string workflow)
    {
        workflow.Should().Be(".github/workflows/build.yml");
        var committed = CommittedWorkflow;
        File.ReadAllText(RepoPath(workflow)).Replace("\r\n", "\n", StringComparison.Ordinal)
            .Should().Be(committed, "the embedded workflow is the checked-out {0}", workflow);
        GateRule.Evaluate(committed).Should().BeEmpty("the committed {0} wires the identity check", workflow);
    }

    [Given("an in-memory copy of the committed build.yml with the mutation {string}")]
    public void GivenAMutatedWorkflow(string mutation)
    {
        var committed = CommittedWorkflow;
        this.mutatedWorkflow = Mutate(committed, mutation);
        this.mutatedWorkflow.Should().NotBe(committed, "the mutation '{0}' changes the workflow", mutation);
    }

    [When("the gate identity rule evaluates the in-memory build.yml")]
    public void WhenTheRuleEvaluates()
    {
        this.mutatedWorkflow.Should().NotBeNull();
        this.findings = GateRule.Evaluate(this.mutatedWorkflow!);
        foreach (var finding in this.findings)
        {
            this.output.WriteLine($"finding: {finding}");
        }
    }

    [Then("it reports exactly {int} gate identity finding")]
    public void ThenItReportsFindings(int count)
    {
        this.findings.Should().HaveCount(count, "findings: {0}", string.Join(" | ", this.findings));
    }

    [Then("the finding reads {string}")]
    public void ThenTheFindingReads(string finding)
    {
        this.findings.Should().ContainSingle().Which.Should().Be(finding);
    }

    // ---------------- Gate run with the active set of the closed stages (service:vstest-trx) ----------------
    [Given("the cases under {string} carrying the {string} tag are exactly the {int} cases of the closed stages in {string}")]
    public void GivenTheTaggedCasesAreTheClosedStageCases(string suitesDirectory, string tag, int expected, string stagesFile) =>
        ClosedStageActiveSet.AssertTaggedCasesAreTheClosedStageCases(RepoPath(suitesDirectory), RepoPath(stagesFile), tag, expected);

    [When("the gate's dotnet test runs {string} with the TRX logger into a fresh results directory, with OPANET_ACCEPTANCE_JOURNAL set to {string} there")]
    public async Task WhenTheGateRuns(string projects, string journal)
    {
        this.resultsDirectory = this.NewDirectory();
        var journalPath = Path.Combine(this.resultsDirectory, journal);
        foreach (var project in SplitList(projects))
        {
            var run = await RunGateProjectAsync(project, this.resultsDirectory, journalPath);
            this.output.WriteLine($"{run.Command} -> exit {run.ExitCode}");
            this.gateRuns.Add(run);
        }
    }

    [Then("every gate dotnet test run exited {int}")]
    public void ThenEveryGateRunExited(int exitCode)
    {
        this.gateRuns.Should().NotBeEmpty();
        foreach (var run in this.gateRuns)
        {
            run.ExitCode.Should().Be(exitCode, run.Describe());
        }
    }

    [Then("the results directory holds {string} with selection {string}, ledgerCases {int} and {int} expected case rows and TRX tests")]
    public void ThenTheResultsDirectoryHoldsTheManifest(string file, string selection, int ledgerCases, int expandedTests)
    {
        var path = this.ResultsPath(file);
        File.Exists(path).Should().BeTrue("AcceptanceGuardTests writes {0} beside {1}", file, JournalVariable);
        var manifest = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        ((string?)manifest["schema"]).Should().Be("opanet-acceptance-expected/v1");
        ((string?)manifest["selection"]).Should().Be(selection);
        ((int?)manifest["ledgerCases"]).Should().Be(ledgerCases);
        manifest["expectedCaseRows"]!.AsArray().Should().HaveCount(expandedTests);
        manifest["expectedTrxTests"]!.AsArray().Should().HaveCount(expandedTests);
    }

    [Then("the results directory holds exactly one TRX of {string}, reporting total {int} and notExecuted {int}")]
    public void ThenTheResultsDirectoryHoldsTheTrx(string dll, int total, int notExecuted)
    {
        XNamespace ns = TrxNamespace;
        var trxFiles = Directory.GetFiles(this.resultsDirectory!, "*.trx")
            .Select(file => (File: file, Xml: XDocument.Load(file)))
            .Where(t => t.Xml.Descendants(ns + "UnitTest").Select(u => (string?)u.Attribute("storage") ?? string.Empty)
                .Concat(t.Xml.Descendants(ns + "RunInfo").Select(r => r.Value))
                .Any(mention => mention.Contains(dll, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        trxFiles.Should().ContainSingle("the gate writes one TRX for {0}", dll);
        var counters = trxFiles[0].Xml.Descendants(ns + "Counters").Single();
        ((int)counters.Attribute("total")!).Should().Be(total);
        ((int)counters.Attribute("notExecuted")!).Should().Be(notExecuted);
    }

    [Then("the verifier prints {string}: {int} with empty {string}, {string}, {string} and {string}")]
    public void ThenTheVerifierPrints(string field, int value, string missing, string unexpected, string duplicates, string failed)
    {
        Regex.IsMatch(this.Verifier.Stdout, $@"""{Regex.Escape(field)}"":\s*{value}\b").Should().BeTrue(this.Verifier.Describe());
        ((int?)this.Verification[field]).Should().Be(value);
        foreach (var set in new[] { "caseRows", "trxTests" })
        {
            foreach (var kind in new[] { missing, unexpected, duplicates })
            {
                this.Verification[set]![kind]!.AsArray().Should().BeEmpty("{0}.{1}", set, kind);
            }
        }

        this.Verification[failed]!.AsArray().Should().BeEmpty();
        ((int?)this.Verification["failedCount"]).Should().Be(0);
    }

    [Then("the verifier reports {int} journal lines and {int} TRX results")]
    public void ThenTheVerifierReportsCounts(int journalLines, int trxResults)
    {
        ((int?)this.Verification["journalLines"]).Should().Be(journalLines);
        ((int?)this.Verification["trxResults"]).Should().Be(trxResults);
        var journal = this.ResultsPath(JournalFile);
        if (journalLines == 0)
        {
            File.Exists(journal).Should().BeFalse("no case.begin ran, so no journal line was written");
        }
        else
        {
            File.ReadLines(journal).Count(line => line.Length > 0).Should().Be(journalLines, "each case.begin writes one journal line");
        }
    }

    // ---------------- helpers ----------------
    private ProcessRun Verifier => this.verifier ?? throw new InvalidOperationException("The verifier has not run.");

    private JsonObject Verification => this.verification ?? throw new InvalidOperationException("The verifier printed no JSON.");

    private static string Mutate(string workflow, string mutation)
    {
        var lines = workflow.Split('\n').ToList();
        var job = lines.FindIndex(l => l.Trim() == GateJob + ":");
        job.Should().BeGreaterThanOrEqualTo(0, "build.yml has the '{0}' job", GateJob);
        var testRun = lines.FindIndex(job, l => l.TrimStart().StartsWith("run: dotnet test ", StringComparison.Ordinal));
        var verify = lines.FindIndex(job, l => l.Trim() == $"- name: {VerifyStepName}");
        var journal = lines.FindIndex(job, l => l.Trim() == $"{JournalVariable}: TestResults/{JournalFile}");
        new[] { testRun, verify, journal }.Should().OnlyContain(i => i > job, "the committed '{0}' job is wired as Stage 1.6 requires", GateJob);

        switch (mutation)
        {
            case "drop --logger trx from the gate dotnet test step":
                lines[testRun] = RemoveOnce(lines[testRun], " --logger trx");
                break;
            case "drop --results-directory TestResults":
                lines[testRun] = RemoveOnce(lines[testRun], " --results-directory TestResults");
                break;
            case "drop the OPANET_ACCEPTANCE_JOURNAL env entry":
                lines[journal - 1].Trim().Should().Be("env:");
                lines.RemoveRange(journal - 1, 2);
                break;
            case "remove the verification step":
                var next = lines.FindIndex(verify + 1, l => l.TrimStart().StartsWith("- name:", StringComparison.Ordinal));
                next.Should().BeGreaterThan(verify);
                lines.RemoveRange(verify, next - verify);
                break;
            case "set continue-on-error on the verification step":
                lines.Insert(verify + 1, new string(' ', Indent(lines[verify]) + 2) + "continue-on-error: true");
                break;
            case "set continue-on-error on the build-and-test job":
                lines.Insert(job + 1, new string(' ', Indent(lines[job]) + 2) + "continue-on-error: true");
                break;
            default:
                throw new ArgumentException($"Unknown build.yml mutation '{mutation}'.", nameof(mutation));
        }

        return string.Join('\n', lines);
    }

    private static string RemoveOnce(string line, string fragment)
    {
        Regex.Matches(line, Regex.Escape(fragment)).Should().ContainSingle("'{0}' appears once in: {1}", fragment, line);
        return line.Replace(fragment, string.Empty, StringComparison.Ordinal);
    }

    private static int Indent(string line) => line.Length - line.TrimStart().Length;

    private static async Task<ProcessRun> RunGateProjectAsync(string project, string results, string journalPath)
    {
        var projectFile = RepoPath($"{BindingsDirectory}/{project}/{project}.csproj");
        File.Exists(projectFile).Should().BeTrue("{0} exists", projectFile);

        // --no-build: built in this configuration by this project's build-order references. No --filter: the project's
        // own VSTestTestCaseFilter applies, exactly as in the plain gate of build.yml.
        var info = NewStartInfo(DotnetCommand());
        foreach (var arg in new[]
                 {
                     "test", projectFile, "--configuration", BuildConfiguration, "--no-build",
                     "--logger", $"trx;LogFileName={project}.trx", "--results-directory", results, "-nodeReuse:false",
                 })
        {
            info.ArgumentList.Add(arg);
        }

        foreach (var name in info.Environment.Keys.ToList())
        {
            if (name.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("VSTEST", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("OPANET_ACCEPTANCE_PROCESS", StringComparison.OrdinalIgnoreCase))
            {
                info.Environment.Remove(name);
            }
        }

        // Replaces an outer gate's journal, so the nested run never writes into it.
        info.Environment[JournalVariable] = journalPath;
        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        info.Environment["DOTNET_NOLOGO"] = "1";
        return await RunAsync(info, $"({JournalVariable}={journalPath})");
    }

    private static Task<ProcessRun> RunPwshAsync(IEnumerable<string> args)
    {
        var info = NewStartInfo("pwsh");
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive" }.Concat(args))
        {
            info.ArgumentList.Add(arg);
        }

        return RunAsync(info, string.Empty);
    }

    private static ProcessStartInfo NewStartInfo(string fileName) => new(fileName)
    {
        WorkingDirectory = RepoRoot,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
        CreateNoWindow = true,
    };

    private static async Task<ProcessRun> RunAsync(ProcessStartInfo info, string note)
    {
        var command = $"{Path.GetFileName(info.FileName)} {string.Join(' ', info.ArgumentList.Select(a => a.Contains(' ') ? $"\"{a}\"" : a))} {note}".TrimEnd();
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
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(ProcessTimeout);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException($"{command} did not finish within {ProcessTimeout}.");
            }

            return new ProcessRun(command, process.ExitCode, await stdout, await stderr);
        }
    }

    // The JSON object printed last: from the last line that is exactly "{" (pretty) or starts with "{" (compressed).
    private static JsonNode? ParseLastJsonObject(string stdout)
    {
        var lines = stdout.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        for (var i = lines.Length - 1; i >= 0; i--)
        {
            if (!lines[i].StartsWith('{'))
            {
                continue;
            }

            try
            {
                return JsonNode.Parse(string.Join('\n', lines[i..]));
            }
            catch (JsonException)
            {
            }
        }

        return null;
    }

    private static List<string> Strings(JsonNode? node) => node switch
    {
        null => [],
        JsonArray array => array.Select(n => (string)n!).ToList(),
        _ => [(string)node!],
    };

    private static List<string> SplitList(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static string DotnetCommand()
    {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        return !string.IsNullOrEmpty(host) && File.Exists(host) ? host : "dotnet";
    }

    private static string RepoPath(string relative) =>
        Path.Combine([RepoRoot, .. relative.Split('/', StringSplitOptions.RemoveEmptyEntries)]);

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

    private string NewDirectory()
    {
        var fixture = new TempDirFixture();
        this.disposables.Add(fixture);
        return fixture.Path;
    }

    private string ResultsPath(string file)
    {
        this.resultsDirectory.Should().NotBeNull();
        return Path.Combine(this.resultsDirectory!, file);
    }

    private void WriteTrx(string dll, string labels, string failedLabel, int notExecuted)
    {
        var cases = this.Cases(labels).Select(c => c.Name).ToList();
        var failedNames = this.Cases(failedLabel).Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        XNamespace ns = TrxNamespace;
        var storage = $"/repo/tests/bdd/bindings/dotnet/bin/{BuildConfiguration.ToLowerInvariant()}/net10.0/{dll.ToLowerInvariant()}";
        var tests = cases.Select(name => (Name: name, Id: Guid.NewGuid().ToString(), Outcome: failedNames.Contains(name) ? "Failed" : "Passed")).ToList();
        var failed = tests.Count(t => t.Outcome == "Failed");
        var summary = new XElement(
            ns + "ResultSummary",
            new XAttribute("outcome", failed > 0 ? "Failed" : "Completed"),
            new XElement(
                ns + "Counters",
                new XAttribute("total", tests.Count + notExecuted),
                new XAttribute("executed", tests.Count),
                new XAttribute("passed", tests.Count - failed),
                new XAttribute("failed", failed),
                new XAttribute("error", 0),
                new XAttribute("notExecuted", notExecuted)));
        if (tests.Count == 0)
        {
            // VSTest names the container in RunInfo when the project filter matches nothing.
            summary.Add(new XElement(ns + "RunInfos", new XElement(ns + "RunInfo", new XElement(ns + "Text", $"No test matches the given testcase filter in {storage}"))));
        }

        var trx = new XDocument(new XElement(
            ns + "TestRun",
            new XAttribute("id", Guid.NewGuid()),
            new XAttribute("name", "gate-execution-identity-check"),
            new XElement(ns + "Results", tests.Select(t => new XElement(
                ns + "UnitTestResult",
                new XAttribute("executionId", Guid.NewGuid()),
                new XAttribute("testId", t.Id),
                new XAttribute("testName", t.Name),
                new XAttribute("outcome", t.Outcome)))),
            new XElement(ns + "TestDefinitions", tests.Select(t => new XElement(
                ns + "UnitTest",
                new XAttribute("name", t.Name),
                new XAttribute("storage", storage),
                new XAttribute("id", t.Id),
                new XElement(
                    ns + "TestMethod",
                    new XAttribute("codeBase", storage),
                    new XAttribute("className", this.sampleClass),
                    new XAttribute("name", "M" + t.Id.Replace("-", string.Empty, StringComparison.Ordinal)))))),
            summary));
        trx.Save(this.ResultsPath(SampleTrxFile));
    }

    private SampleCase Case(string label) =>
        this.sampleCases.TryGetValue(label, out var sample) ? sample : throw new ArgumentException($"No sample case labelled '{label}'.");

    private List<SampleCase> Cases(string labels) => SplitList(labels).Select(this.Case).ToList();

    // The verifier's journal id: suite/case, or suite/case#row for an examples row.
    private string CaseRowId(SampleCase sample) =>
        sample.Row is int row ? $"{this.sampleSuite}/{sample.Name}#{row}" : $"{this.sampleSuite}/{sample.Name}";

    private string TrxTestId(SampleCase sample) => $"{this.sampleClass}::{sample.Name}";

    /// <summary>
    /// <c>WorkflowGuardTests.GateIdentityFindings(string)</c> of the built <c>OpaNet.Syntax.Tests</c> (built in this
    /// configuration by the E2E project's build-order reference), loaded once per test run in its own load context.
    /// </summary>
    private static class GateRule
    {
        public const string Project = "OpaNet.Syntax.Tests";
        public const string TypeName = "WorkflowGuardTests";
        public const string MethodName = "GateIdentityFindings";

        public static readonly Lazy<MethodInfo> Method = new(() =>
        {
            var path = RepoPath($"tests/{Project}/bin/{BuildConfiguration}/{TargetFramework}/{Project}.dll");
            File.Exists(path).Should().BeTrue("{0} is built in {1} before the E2E tests run", Project, BuildConfiguration);
            var context = new IsolatedLoadContext(path);
            var assembly = context.LoadFromAssemblyName(new AssemblyName(Project));
            var type = assembly.GetType($"{Project}.{TypeName}")
                ?? throw new InvalidOperationException($"{Project} has no {TypeName} (Stage 1.6).");
            // Since #184 (Stage 6.6) WorkflowGuardTests asserts the rule through `using static OpaNet.TestFixtures.WorkflowGuard`.
            var method = type.GetMethod(MethodName, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static, [typeof(string)])
                ?? context.LoadFromAssemblyName(new AssemblyName("OpaNet.TestFixtures")).GetType("OpaNet.TestFixtures.WorkflowGuard")?
                    .GetMethod(MethodName, BindingFlags.Public | BindingFlags.Static, [typeof(string)])
                ?? throw new MissingMethodException($"{TypeName}.{MethodName}(string) (Stage 1.6).");
            typeof(IEnumerable<string>).IsAssignableFrom(method.ReturnType).Should().BeTrue("{0} returns the findings", MethodName);
            return method;
        });

        public static IReadOnlyList<string> Evaluate(string yaml)
        {
            try
            {
                return ((IEnumerable<string>)Method.Value.Invoke(null, [yaml])!).ToList();
            }
            catch (TargetInvocationException exception) when (exception.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
                throw;
            }
        }
    }

    /// <summary>Resolves an assembly's dependencies from its own deps.json, sharing MSTest's framework with this process.</summary>
    private sealed class IsolatedLoadContext(string mainAssemblyPath) : AssemblyLoadContext("OpaNet.Syntax.Tests.GateIdentity")
    {
        private readonly AssemblyDependencyResolver resolver = new(mainAssemblyPath);

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name?.StartsWith("Microsoft.VisualStudio.TestPlatform.TestFramework", StringComparison.Ordinal) == true)
            {
                return null;
            }

            var path = this.resolver.ResolveAssemblyToPath(assemblyName);
            return path is null ? null : this.LoadFromAssemblyPath(path);
        }
    }

    private sealed record ProcessRun(string Command, int ExitCode, string Stdout, string Stderr)
    {
        public string Describe() => $"{this.Command} exited {this.ExitCode}\n{Tail(this.Stdout)}\n{Tail(this.Stderr)}";

        private static string Tail(string text) => text.Length <= 4000 ? text : "..." + text[^4000..];
    }

    private sealed record SampleCase(string Name, int? Row)
    {
        public string CatalogId => this.Name.Split(' ')[0];
    }

    private sealed record PesterSummary(string Version, int Passed, int Failed, int Skipped, int NotRun, IReadOnlyList<string> Tests, ProcessRun Run);
}
