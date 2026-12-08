// -----------------------------------------------------------------------
// <copyright file="process-rules-and-h0-closureSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:IMPLEMENT-E2E-USING-" is not a legal C# identifier (':' and '-'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.harness_foundation_h0;

using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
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
/// Step definitions for <c>process-rules-and-h0-closure.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase
/// "Harness Foundation H0", Stage 1.7 Process Rules and H0 Closure). <c>GuardRules</c> and
/// <c>AcceptanceGuardTests</c> are loaded from the built <c>OpaNet.Acceptance.UnitTest</c> in its own
/// <see cref="AssemblyLoadContext"/> and run over the checked-out process-text files and the committed guard documents,
/// with in-memory variants; the closure scenario runs the built <c>suiterun ledger check</c>, the real
/// <c>dotnet test --no-build</c> of both acceptance projects with the journal in a <see cref="TempDirFixture"/>, and
/// <c>scripts/verify-acceptance-run.ps1</c> over the results (service:vstest-trx). Nothing is skipped.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class ProcessRulesAndH0ClosureSteps
{
    private const string FeatureTitle = "harness_foundation_h0_process_rules_and_h0_closure";
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private const string BindingsDirectory = "tests/bdd/bindings/dotnet";
    private const string UnitTestProject = "OpaNet.Acceptance.UnitTest";
    private const string GuardRulesType = "OpaNet.Acceptance.UnitTest.GuardRules";
    private const string GuardTestsType = "OpaNet.Acceptance.UnitTest.AcceptanceGuardTests";
    private const string StageLedgerType = "OpaNet.Acceptance.Ledger.StageLedger";
    private const string JournalFile = "acceptance-executed.jsonl";
    private const string JournalVariable = "OPANET_ACCEPTANCE_JOURNAL";
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromMinutes(10);

    private readonly IReqnrollOutputHelper output;
    private readonly List<IDisposable> disposables = [];
    private readonly List<ProcessRun> gateRuns = [];

    private List<string> processFiles = [];
    private List<string> clauses = [];
    private Exception? guardFailure;
    private bool guardRan;
    private string? editedText;
    private List<string> missing = [];
    private object? committedDocuments;
    private string? stagesText;
    private List<string> violations = [];
    private string? resultsDirectory;
    private ProcessRun? verifier;
    private JsonObject? verification;

    public ProcessRulesAndH0ClosureSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    private static string RepoRoot { get; } = FindRepoRoot();

    private static string BuildConfiguration { get; } =
        typeof(ProcessRulesAndH0ClosureSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
            ?? throw new InvalidOperationException("The test assembly records no build configuration.");

    private static string TargetFramework { get; } = new DirectoryInfo(AppContext.BaseDirectory).Name;

    private ProcessRun Verifier => this.verifier ?? throw new InvalidOperationException("The verifier has not run.");

    private JsonObject Verification => this.verification ?? throw new InvalidOperationException("The verifier printed no JSON.");

    [AfterScenario]
    public void Cleanup()
    {
        foreach (var disposable in Enumerable.Reverse(this.disposables))
        {
            disposable.Dispose();
        }

        this.disposables.Clear();
    }

    // ---------------- Process text (service:repo-tree, in-process) ----------------
    [Given("the checked-out process-text files {string}")]
    public void GivenTheCheckedOutProcessTextFiles(string files)
    {
        this.processFiles = SplitList(files);
        this.processFiles.Should().NotBeEmpty();
        foreach (var file in this.processFiles)
        {
            File.Exists(RepoPath(file)).Should().BeTrue("{0} is checked out", file);
        }
    }

    [Given("they are exactly {string} of the built {string}")]
    public void GivenTheyAreExactlyTheGuardFiles(string member, string project)
    {
        project.Should().Be(UnitTestProject);
        Strings(Harness.GetStatic(GuardRulesType, MemberName(member, "GuardRules"))).Should().Equal(this.processFiles);
    }

    [Given("{string} holds the clauses of the stage-pg-NN switch-on rule:")]
    public void GivenTheClausesAre(string member, DataTable table)
    {
        this.clauses = Strings(Harness.GetStatic(GuardRulesType, MemberName(member, "GuardRules")));
        this.clauses.Should().Equal(table.Rows.Select(r => r["clause"]), "the guard checks every HD-10 clause, no fewer");
    }

    [When("{string} runs in-process")]
    public void WhenTheGuardTestRuns(string test)
    {
        var parts = test.Split('.', 2);
        parts.Should().HaveCount(2);
        parts[0].Should().Be("AcceptanceGuardTests");
        var type = Harness.Type(GuardTestsType);
        var method = type.GetMethod(parts[1], BindingFlags.Public | BindingFlags.Instance, Type.EmptyTypes)
            ?? throw new MissingMethodException($"{GuardTestsType}.{parts[1]}() (Stage 1.7 ProcessTextGuardTests).");
        method.GetCustomAttributes().Select(a => a.GetType().Name).Should().Contain("TestMethodAttribute", "it runs on the gate");
        this.guardRan = true;
        try
        {
            method.Invoke(Activator.CreateInstance(type), null);
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            this.guardFailure = exception.InnerException;
        }
    }

    [Then("the guard test passes")]
    public void ThenTheGuardTestPasses()
    {
        this.guardRan.Should().BeTrue();
        this.guardFailure.Should().BeNull("the committed template and CLAUDE.md state the rule: {0}", this.guardFailure?.Message);
    }

    [Then("{string} finds every clause in each checked-out process-text file")]
    public void ThenEveryClauseIsFound(string member)
    {
        this.clauses.Should().NotBeEmpty();
        foreach (var file in this.processFiles)
        {
            SwitchOnRuleStated(member, file, File.ReadAllText(RepoPath(file))).Should().BeEmpty("{0} states every clause", file);
        }
    }

    [Given("an in-memory copy of the checked-out {string} with the paragraph stating {string} deleted")]
    public void GivenACopyWithTheParagraphDeleted(string file, string marker)
    {
        var text = File.ReadAllText(RepoPath(file)).Replace("\r\n", "\n", StringComparison.Ordinal);
        var paragraphs = Regex.Split(text, @"\n[ \t]*\n");
        paragraphs.Where(p => p.Contains(marker, StringComparison.Ordinal)).Should().ContainSingle("{0} states the rule in one paragraph", file);
        this.editedText = string.Join("\n\n", paragraphs.Where(p => !p.Contains(marker, StringComparison.Ordinal)));
        this.editedText.Length.Should().BeLessThan(text.Length);
    }

    [When("{string} checks the in-memory copy as {string}")]
    public void WhenTheRuleChecksTheCopy(string member, string file)
    {
        this.editedText.Should().NotBeNull();
        this.missing = SwitchOnRuleStated(member, file, this.editedText!);
        this.output.WriteLine(string.Join("\n", this.missing));
    }

    [When("{string} checks the unedited checked-out {string}")]
    public void WhenTheRuleChecksTheFile(string member, string file)
    {
        this.missing = SwitchOnRuleStated(member, file, File.ReadAllText(RepoPath(file)));
    }

    [Then("it reports a missing clause, every message starting with {string}")]
    public void ThenItReportsAMissingClause(string prefix)
    {
        this.missing.Should().NotBeEmpty("the rule paragraph was deleted")
            .And.OnlyContain(m => m.StartsWith(prefix, StringComparison.Ordinal), "each message names the file");
    }

    [Then("the messages name the clauses {string}")]
    public void ThenTheMessagesNameTheClauses(string expected)
    {
        foreach (var clause in SplitList(expected))
        {
            this.missing.Should().Contain(m => m.EndsWith($"\"{clause}\"", StringComparison.Ordinal), "the clause '{0}' is gone", clause);
        }
    }

    [Then("it reports no missing clause")]
    public void ThenItReportsNoMissingClause() => this.missing.Should().BeEmpty();

    // ---------------- closedIn consistency (in-process) ----------------
    [Given("the committed guard documents that AcceptanceGuardTests evaluates, in which GuardRules finds no violation")]
    public void GivenTheCommittedGuardDocuments()
    {
        var method = Harness.Type(GuardTestsType).GetMethod("CommittedDocuments", BindingFlags.NonPublic | BindingFlags.Static, Type.EmptyTypes)
            ?? throw new MissingMethodException($"{GuardTestsType}.CommittedDocuments() (Stage 1.5).");
        this.committedDocuments = Harness.Invoke(method, null, []);
        var found = Strings(Harness.CallStatic(GuardRulesType, "Evaluate", this.committedDocuments!));
        found.Should().BeEmpty("the committed tree satisfies every guard rule:\n{0}", string.Join("\n", found));
        this.stagesText = File.ReadAllText(RepoPath("tests/bdd/stages.yaml")).Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    [Given("an in-memory copy of the committed stages.yaml where {string} is {string} but closedIn is {string}")]
    public void GivenAStagesVariant(string stage, string status, string closedIn) => this.SetStage(stage, status, closedIn);

    [When("the in-memory stages.yaml sets {string} to {string} with closedIn {string}")]
    public void WhenTheStagesVariantChanges(string stage, string status, string closedIn) => this.SetStage(stage, status, closedIn);

    [When("GuardRules evaluates the committed guard documents with the in-memory stages.yaml")]
    public void WhenGuardRulesEvaluates()
    {
        this.committedDocuments.Should().NotBeNull();
        Set(this.committedDocuments!, "Stages", Harness.CallStaticIn("OpaNet.Acceptance", StageLedgerType, "Parse", this.stagesText!));
        this.violations = Strings(Harness.CallStatic(GuardRulesType, "Evaluate", this.committedDocuments!));
        this.output.WriteLine(string.Join("\n", this.violations));
    }

    [Then("it reports exactly {int} violation")]
    public void ThenItReportsViolations(int count) =>
        this.violations.Should().HaveCount(count, "GuardRules reported:\n{0}", string.Join("\n", this.violations));

    [Then("the violation reads {string}")]
    public void ThenTheViolationReads(string expected) => this.violations.Should().Equal(expected);

    [Then("it reports no violation")]
    public void ThenItReportsNoViolation() =>
        this.violations.Should().BeEmpty("GuardRules reported:\n{0}", string.Join("\n", this.violations));

    // ---------------- H0 closure gate run (service:vstest-trx) ----------------
    [Given("the checked-out {string} has {string} at status {string} with a closedIn matching {string} and owes {int}")]
    public void GivenTheStageIsClosed(string stagesFile, string stage, string status, string pattern, int owes)
    {
        var ledger = Harness.CallStaticIn("OpaNet.Acceptance", StageLedgerType, "Parse", File.ReadAllText(RepoPath(stagesFile)))!;
        var entry = Objects(Get(ledger, "Stages")).Should().ContainSingle(s => (string?)Get(s, "Id") == stage).Subject;
        ((string?)Get(entry, "Status")).Should().Be(status);
        ((bool)Get(entry, "IsClosed")!).Should().BeTrue();
        ((string?)Get(entry, "ClosedIn")).Should().MatchRegex(pattern);
        Convert.ToInt32(Get(entry, "Owes"), System.Globalization.CultureInfo.InvariantCulture).Should().Be(owes, "H0 activates no case");
        this.output.WriteLine($"{stage}: {status}, closedIn {Get(entry, "ClosedIn")}");
    }

    [Given("no case under {string} carries the {string} tag")]
    public void GivenNoCaseCarriesTheTag(string suitesDirectory, string tag)
    {
        var tagLists = Directory.GetFiles(RepoPath(suitesDirectory), "*.yml")
            .SelectMany(file => File.ReadLines(file).Select(line => (File: Path.GetFileName(file), Match: Regex.Match(line, @"^\s+tags:\s*\[(?<tags>[^\]]*)\]"))))
            .Where(t => t.Match.Success)
            .Select(t => (t.File, Tags: t.Match.Groups["tags"].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)))
            .ToList();
        tagLists.Should().Contain(t => t.Tags.Contains("pending"), "the case tag lists were read");
        tagLists.Where(t => t.Tags.Contains(tag, StringComparer.Ordinal)).Select(t => t.File)
            .Should().BeEmpty("H0 closes with no case switched on");
    }

    [Given("the built {string} over the checkout exits {int}")]
    public async Task GivenTheBuiltCommandExits(string command, int exitCode)
    {
        var words = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        words[0].Should().Be("suiterun");
        var dll = RepoPath($"{BindingsDirectory}/OpaNet.Acceptance.Cli/bin/{BuildConfiguration}/{TargetFramework}/suiterun.dll");
        File.Exists(dll).Should().BeTrue("suiterun is built in {0} before the E2E tests run", BuildConfiguration);
        var info = NewStartInfo(DotnetCommand());
        foreach (var arg in new[] { dll }.Concat(words[1..]))
        {
            info.ArgumentList.Add(arg);
        }

        var run = await RunAsync(info, string.Empty);
        this.output.WriteLine(run.Describe());
        run.ExitCode.Should().Be(exitCode, run.Describe());
        run.Stderr.Should().BeEmpty();
    }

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

    [When("{string} verifies the results directory")]
    public async Task WhenTheScriptVerifies(string script)
    {
        this.resultsDirectory.Should().NotBeNull("a results directory precedes the verification");
        var scriptPath = RepoPath(script);
        File.Exists(scriptPath).Should().BeTrue("{0} is committed", script);

        var info = NewStartInfo("pwsh");
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-File", scriptPath, "-ResultsDirectory", this.resultsDirectory! })
        {
            info.ArgumentList.Add(arg);
        }

        this.verifier = await RunAsync(info, string.Empty);
        this.output.WriteLine($"{this.verifier.Command} -> exit {this.verifier.ExitCode}");
        this.verification = ParseLastJsonObject(this.verifier.Stdout)?.AsObject();
        this.verification.Should().NotBeNull("the script prints a RunVerification JSON object.\n{0}", this.verifier.Describe());
        this.output.WriteLine(this.verification!.ToJsonString());
    }

    [Then("every gate dotnet test run exited {int} and its TRX reports {int} failed")]
    public void ThenEveryGateRunExited(int exitCode, int failed)
    {
        this.gateRuns.Should().NotBeEmpty();
        foreach (var run in this.gateRuns)
        {
            run.ExitCode.Should().Be(exitCode, run.Describe());
        }

        XNamespace ns = TrxNamespace;
        var trxFiles = Directory.GetFiles(this.resultsDirectory!, "*.trx");
        trxFiles.Should().HaveCount(this.gateRuns.Count, "each gate project writes one TRX");
        foreach (var file in trxFiles)
        {
            var counters = XDocument.Load(file).Descendants(ns + "Counters").Single();
            ((int)counters.Attribute("failed")!).Should().Be(failed, "{0}", Path.GetFileName(file));
        }
    }

    [Then("the {string} TRX reports {int} executed and {int} not-executed")]
    public void ThenTheTrxReportsCounts(string dll, int executed, int notExecuted)
    {
        XNamespace ns = TrxNamespace;
        var counters = this.Trx(dll).Descendants(ns + "Counters").Single();
        ((int)counters.Attribute("executed")!).Should().Be(executed, "no case carries 'active'");
        ((int)counters.Attribute("notExecuted")!).Should().Be(notExecuted);
        ((int)counters.Attribute("total")!).Should().Be(executed + notExecuted);
    }

    [Then("the {string} TRX reports these {string} tests Passed:")]
    public void ThenTheTrxReportsTestsPassed(string dll, string className, DataTable table)
    {
        XNamespace ns = TrxNamespace;
        var trx = this.Trx(dll);
        var outcomes = trx.Descendants(ns + "UnitTestResult")
            .GroupBy(r => (string)r.Attribute("testId")!)
            .ToDictionary(g => g.Key, g => g.Select(r => (string?)r.Attribute("outcome")).ToList());
        foreach (var name in table.Rows.Select(r => r["test"]))
        {
            var ids = trx.Descendants(ns + "UnitTest")
                .Where(u => u.Element(ns + "TestMethod") is { } m &&
                    (string?)m.Attribute("name") == name &&
                    Regex.IsMatch((string?)m.Attribute("className") ?? string.Empty, $"^{Regex.Escape(className)}(,|$)"))
                .Select(u => (string)u.Attribute("id")!)
                .ToList();
            ids.Should().ContainSingle("the gate ran {0}.{1} once", className, name);
            outcomes.GetValueOrDefault(ids[0]).Should().Equal(["Passed"], "{0}.{1} passes on the gate", className, name);
        }
    }

    [Then("the verifier exits {int} with no violation")]
    public void ThenTheVerifierExits(int exitCode)
    {
        this.Verifier.ExitCode.Should().Be(exitCode, this.Verifier.Describe());
        ((bool?)this.Verification["passed"]).Should().BeTrue(this.Verifier.Describe());
        JsonStrings(this.Verification["violations"]).Should().BeEmpty(this.Verifier.Describe());
    }

    [Then("the verifier prints {string}: {int} with empty {string}, {string}, {string} and {string}")]
    public void ThenTheVerifierPrints(string field, int value, string missingSet, string unexpected, string duplicates, string failed)
    {
        Regex.IsMatch(this.Verifier.Stdout, $@"""{Regex.Escape(field)}"":\s*{value}\b").Should().BeTrue(this.Verifier.Describe());
        ((int?)this.Verification[field]).Should().Be(value);
        foreach (var set in new[] { "caseRows", "trxTests" })
        {
            foreach (var kind in new[] { missingSet, unexpected, duplicates })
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
        File.Exists(Path.Combine(this.resultsDirectory!, JournalFile)).Should().BeFalse("no case.begin ran, so no journal line was written");
    }

    // ---------------- helpers ----------------
    private static List<string> SwitchOnRuleStated(string member, string file, string text) =>
        Strings(Harness.CallStatic(GuardRulesType, MemberName(member, "GuardRules"), file, text));

    private static string MemberName(string qualified, string type)
    {
        qualified.Should().StartWith(type + ".");
        return qualified[(type.Length + 1)..];
    }

    private void SetStage(string stage, string status, string closedIn)
    {
        this.stagesText.Should().NotBeNull("the committed stages.yaml was read");
        var lines = this.stagesText!.Split('\n').ToList();
        var start = lines.FindIndex(l => l.Trim() == $"- id: {stage}");
        start.Should().BeGreaterThanOrEqualTo(0, "stages.yaml lists {0}", stage);
        var end = lines.FindIndex(start + 1, l => l.TrimStart().StartsWith("- id:", StringComparison.Ordinal));
        end = end < 0 ? lines.Count : end;
        var statusLine = lines.FindIndex(start, end - start, l => l.TrimStart().StartsWith("status:", StringComparison.Ordinal));
        var closedInLine = lines.FindIndex(start, end - start, l => l.TrimStart().StartsWith("closedIn:", StringComparison.Ordinal));
        new[] { statusLine, closedInLine }.Should().OnlyContain(i => i > start, "{0} has status and closedIn lines", stage);
        lines[statusLine] = lines[statusLine][..Indent(lines[statusLine])] + $"status: {status}";
        lines[closedInLine] = lines[closedInLine][..Indent(lines[closedInLine])] + $"closedIn: {closedIn}";
        this.stagesText = string.Join('\n', lines);
    }

    private static int Indent(string line) => line.Length - line.TrimStart().Length;

    private XDocument Trx(string dll)
    {
        XNamespace ns = TrxNamespace;
        var found = Directory.GetFiles(this.resultsDirectory!, "*.trx")
            .Select(XDocument.Load)
            .Where(x => x.Descendants(ns + "UnitTest").Select(u => (string?)u.Attribute("storage") ?? string.Empty)
                .Concat(x.Descendants(ns + "RunInfo").Select(r => r.Value))
                .Any(mention => mention.Contains(dll, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        found.Should().ContainSingle("the gate writes one TRX for {0}", dll);
        return found[0];
    }

    private static async Task<ProcessRun> RunGateProjectAsync(string project, string results, string journalPath)
    {
        var projectFile = RepoPath($"{BindingsDirectory}/{project}/{project}.csproj");
        File.Exists(projectFile).Should().BeTrue("{0} exists", projectFile);

        // --no-build: built in this configuration by the E2E project's build-order references. No --filter: the
        // project's own VSTestTestCaseFilter applies, exactly as in the plain gate of build.yml.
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

    // The JSON object printed last: from the last line that starts with "{".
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

    private static List<string> JsonStrings(JsonNode? node) => node switch
    {
        null => [],
        JsonArray array => array.Select(n => (string)n!).ToList(),
        _ => [(string)node!],
    };

    private static List<string> Strings(object? value) => ((IEnumerable)value!).Cast<string>().ToList();

    private static List<object> Objects(object? value) => ((IEnumerable)value!).Cast<object>().ToList();

    private static object? Get(object target, string name) =>
        (target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new InvalidOperationException($"{target.GetType().FullName} has no public property {name}.")).GetValue(target);

    private static void Set(object target, string name, object? value) =>
        (target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new InvalidOperationException($"{target.GetType().FullName} has no public property {name}.")).SetValue(target, value);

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

    /// <summary>
    /// Late-bound access to the built acceptance harness, loaded once per test run from
    /// <c>OpaNet.Acceptance.UnitTest</c>'s output folder (built in this configuration by the E2E project's build-order
    /// reference). Reflection exceptions are unwrapped so the harness's own exception surfaces unchanged.
    /// </summary>
    private static class Harness
    {
        private static readonly Lazy<IsolatedLoadContext> Context = new(() =>
        {
            var main = RepoPath($"{BindingsDirectory}/{UnitTestProject}/bin/{BuildConfiguration}/{TargetFramework}/{UnitTestProject}.dll");
            File.Exists(main).Should().BeTrue("{0} is built in {1} before the E2E tests run", UnitTestProject, BuildConfiguration);
            return new IsolatedLoadContext(main);
        });

        public static Type Type(string fullName) => Type(UnitTestProject, fullName);

        public static Type Type(string assemblyName, string fullName)
        {
            var assembly = Context.Value.LoadFromAssemblyName(new AssemblyName(assemblyName));
            return assembly.GetType(fullName) ?? throw new InvalidOperationException($"{fullName} is not in {assemblyName} (Stage 1.7).");
        }

        public static object? GetStatic(string typeName, string property) =>
            (Type(typeName).GetProperty(property, BindingFlags.Public | BindingFlags.Static)
                ?? throw new MissingMemberException($"{typeName}.{property} (Stage 1.7).")).GetValue(null);

        public static object? CallStatic(string typeName, string name, params object?[] args) => CallStaticIn(UnitTestProject, typeName, name, args);

        public static object? CallStaticIn(string assemblyName, string typeName, string name, params object?[] args)
        {
            var method = Type(assemblyName, typeName).GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => m.Name == name)
                .FirstOrDefault(m => m.GetParameters().Length == args.Length &&
                    m.GetParameters().Zip(args).All(p => p.Second is null || p.First.ParameterType.IsInstanceOfType(p.Second)))
                ?? throw new MissingMethodException($"No overload of {typeName}.{name} takes ({string.Join(", ", args.Select(a => a?.GetType().Name ?? "null"))}).");
            return Invoke(method, null, args);
        }

        public static object? Invoke(MethodInfo method, object? target, object?[] args)
        {
            try
            {
                return method.Invoke(target, args);
            }
            catch (TargetInvocationException exception) when (exception.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
                throw;
            }
        }
    }

    /// <summary>Resolves an assembly's dependencies from its own deps.json, sharing MSTest's framework with this process.</summary>
    private sealed class IsolatedLoadContext(string mainAssemblyPath) : AssemblyLoadContext("OpaNet.Acceptance.UnitTest.ProcessRules")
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
}
