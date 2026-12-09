// -----------------------------------------------------------------------
// <copyright file="generated-run-case-identitySteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;

using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.ExceptionServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>generated-run-case-identity.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "Engine and
/// Fixture Actions H1", Stage 2.5 Generated Run Case Identity, D-18). The built <c>OpaNet.Acceptance</c> binding,
/// <c>OpaNet.Acceptance.MsTest</c> (<c>ObservedSuiteRun</c>, <c>CaseIdentityObserver</c>) and their
/// <c>Smartpcr.BddSuite</c> runtime are loaded from <c>OpaNet.Acceptance.UnitTest</c>'s output folder in a separate
/// <see cref="AssemblyLoadContext"/> and driven through <see cref="Acceptance"/> with the calls the generated code makes;
/// only BCL types cross the context boundary. The rewrite and rehearsal scenarios run the committed test projects, built
/// in this configuration by this project's build-order references, as child <c>dotnet test --no-build</c> processes with
/// the TRX logger.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class GeneratedRunCaseIdentitySteps
{
    private const string FeatureTitle = "engine_and_fixture_actions_h1_generated_run_case_identity";
    private const string BindingsDirectory = "tests/bdd/bindings/dotnet";
    private const string MsTestProject = "OpaNet.Acceptance.MsTest";
    private const string UnitTestProject = "OpaNet.Acceptance.UnitTest";
    private const string TargetFramework = "net10.0";
    private const string TrxNamespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private const string ObservedSuiteRunType = "OpaNet.Acceptance.MsTest.ObservedSuiteRun";
    private const string EscapedQuote = "\\\"";

    // The three literal AD-14 rewrites (the third is D-18's), kept independent of the csproj and of GeneratedSuitesRewriteTests.
    private const string UpstreamRun = "global::Bdd.Suite.Testing.BddSuiteRun.";
    private const string ObservedRun = "global::OpaNet.Acceptance.MsTest.ObservedSuiteRun.";
    private static readonly (string From, string To)[] Rewrites =
    [
        (".TestMethod(DisplayName = ", ".TestMethod("),
        ("context.Properties.TryGetValue(name, out var value) ? value as string : null", "context.Properties.Contains(name) ? context.Properties[name] as string : null"),
        (UpstreamRun, ObservedRun),
    ];

    // "... (<action>): ..." or "... (<action>) row N (...): ...": how a generated test reports the step it failed in.
    private static readonly Regex FailedAction = new(@"\((?<action>[a-z]+(?:\.[A-Za-z]+)+)\)(?=: | row \d+)", RegexOptions.CultureInvariant);

    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromMinutes(5);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly List<IDisposable> disposables = [];

    private TempDirFixture? temp;
    private string? suiteName;
    private string? suitePath;
    private readonly List<string> expandedCases = [];
    private string? journalPath;
    private string? tracePath;
    private BeginRecorder? recorder;
    private object? run;
    private string? observerType;
    private readonly List<(string Status, string? Message)> results = [];
    private bool teardownFailed;
    private bool traceBeforeStop;

    private object? request;
    private Exception? failure;

    private string? intermediateDirectory;
    private string? resultsDirectory;
    private ProcessRun? childRun;
    private XDocument? rehearsalTrx;
    private string? rehearsalJournal;
    private readonly Dictionary<string, Evidence> evidence = new(StringComparer.Ordinal);

    [AfterScenario]
    public void DisposeScenarioResources()
    {
        foreach (var disposable in Enumerable.Reverse(this.disposables))
        {
            disposable.Dispose();
        }

        this.disposables.Clear();
    }

    // ---------------- Each generated case gets its own key ----------------

    [Given("a fixture suite {string} in a TempDirFixture with one plain case {string} and one case {string} with the examples rows {string} and {string}")]
    public void GivenAFixtureSuite(string suite, string plain, string outline, string firstRow, string secondRow)
    {
        this.suiteName = suite;
        var rows = new[] { firstRow, secondRow }.Select(row => row.Split('=', 2)).ToList();
        rows.Should().AllSatisfy(row => row.Should().HaveCount(2, "an examples row is written column=value"));

        // Only catalog actions, so the suite lints clean against tests/bdd/schema exactly as a committed suite does.
        var yaml = new StringBuilder()
            .Append("suite: ").Append(suite).Append('\n')
            .Append("beforeEach:\n  - action: case.begin\n")
            .Append("afterEach:\n  - action: case.end\n")
            .Append("tests:\n")
            .Append("  - name: ").Append(plain).Append('\n')
            .Append("    steps:\n      - action: core.noop\n")
            .Append("  - name: ").Append(outline).Append('\n')
            .Append("    examples:\n");
        foreach (var row in rows)
        {
            yaml.Append("      - ").Append(row[0]).Append(": ").Append(row[1]).Append('\n');
        }

        yaml.Append("    steps:\n      - action: core.noop\n");

        this.temp = this.Own(new TempDirFixture());
        this.suitePath = this.temp.WriteFile($"{suite}.yml", yaml.ToString());
        File.Exists(this.suitePath).Should().BeTrue();
        Path.GetFullPath(this.suitePath).Should().StartWith(Path.GetFullPath(this.temp.Path));

        // The runtime's expanded names: the authored name, plus " [column=value]" for an examples row.
        this.expandedCases.Clear();
        this.expandedCases.Add(plain);
        this.expandedCases.AddRange(rows.Select(row => $"{outline} [{row[0]}={row[1]}]"));
    }

    [Given("an ObservedSuiteRun started with the OpaNet extension, a journal and a trace file in that TempDirFixture")]
    public void GivenAnObservedSuiteRunStarted()
    {
        this.journalPath = this.temp!.Combine(Path.Combine("journal", "acceptance-executed.jsonl"));
        this.tracePath = this.temp.Combine(Path.Combine("trace", "run.json"));

        // OpaNetExtension with its case.begin handler wrapped, as GeneratedRunCaseIdentityTests' RecordingOpaNetExtension.
        var extension = Acceptance.New("OpaNet.Acceptance.OpaNetExtension");
        this.recorder = new BeginRecorder(this.journalPath);
        var actions = (IList)Acceptance.Get(extension, "Actions")!;
        var wrapped = 0;
        for (var i = 0; i < actions.Count; i++)
        {
            if ((string?)Acceptance.Get(actions[i]!, "Name") == "case.begin")
            {
                actions[i] = this.recorder.Wrap(actions[i]!);
                wrapped++;
            }
        }

        wrapped.Should().Be(1, "OpaNetExtension registers case.begin once");

        var settings = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["BDD_SUITE_TAGS"] = string.Empty,
            ["BDD_SUITE_DRY_RUN"] = string.Empty,
            ["BDD_SUITE_TRACE_FILE"] = this.tracePath,
        };
        Func<string, string?> lookup = name => settings.GetValueOrDefault(name);
        var extensions = Array.CreateInstance(Acceptance.Type("Bdd.Suite.Extensions.IExtension"), 1);
        extensions.SetValue(extension, 0);

        // OpaNetExtension.Start reads the journal variable from the process environment; this project runs its
        // scenarios sequentially and the previous value is restored as soon as the run has started.
        var journalVariable = (string)Acceptance.Constant("OpaNet.Acceptance.Hosting.ExecutionJournal", "Variable")!;
        using (new EnvironmentScope(journalVariable, this.journalPath))
        {
            Acceptance.CallStatic(ObservedSuiteRunType, "Start", lookup, extensions);
        }

        this.disposables.Add(new StopRun());
        var context = Acceptance.GetStatic(ObservedSuiteRunType, "Context")!;
        this.observerType = Acceptance.Get(Acceptance.Get(context, "Options")!, "Observer")?.GetType().FullName;
        this.run = Acceptance.Call(Acceptance.Get(Acceptance.Get(context, "Extensions")!, "Started")!, "State", 0)!;
        Acceptance.TypeName(this.run).Should().Be("OpaNet.Acceptance.Hosting.AcceptanceRun");
        Acceptance.Get(this.run, "Journal").Should().NotBeNull("the run journals to {0}", this.journalPath);
    }

    [When("the suite is driven through the generated call sequence Open, Setup, BeforeEach, Run, AfterEach, Teardown and Stop for the tests {string}")]
    public void WhenTheSuiteIsDriven(string methods)
    {
        var names = SplitList(methods);
        names.Should().HaveCount(this.expandedCases.Count, "one generated test method per expanded case");
        var cases = names.Zip(this.expandedCases, (method, caseName) => (method, caseName)).ToArray();

        try
        {
            var suite = Acceptance.CallStatic(ObservedSuiteRunType, "Open", this.suitePath!, SchemaRoot, false, cases)!;
            Acceptance.Call(suite, "Setup");
            foreach (var (method, caseName) in cases)
            {
                Acceptance.Call(suite, "BeforeEach", method);
                this.results.Add(Result(Acceptance.Call(suite, "Run", caseName)!));
                this.results.Add(Result(Acceptance.Call(suite, "AfterEach", method)!));
            }

            this.teardownFailed = (bool)Acceptance.Get(Acceptance.Call(suite, "Teardown")!, "Failed")!;
            this.traceBeforeStop = File.Exists(this.tracePath);
        }
        finally
        {
            Acceptance.CallStatic(ObservedSuiteRunType, "Stop");
        }
    }

    [Then("the run's observer is a {string} and every case passed")]
    public void ThenTheObserverIsAttachedAndEveryCasePassed(string observer)
    {
        this.observerType.Should().Be(observer, "ObservedSuiteRun attaches the step observer that makes BddSuite set ActionRequest.Ref");
        this.results.Should().HaveCount(2 * this.expandedCases.Count);
        this.results.Should().OnlyContain(
            result => result.Status == "passed",
            string.Join("; ", this.results.Select(result => $"{result.Status}: {result.Message}")));
        this.teardownFailed.Should().BeFalse();
    }

    [Then("{string} ran {int} times and returned the case keys {string}")]
    public void ThenCaseBeginReturnedTheKeys(string action, int times, string keys)
    {
        action.Should().Be("case.begin");
        var expected = SplitList(keys);
        this.recorder!.Begun.Should().HaveCount(times);
        this.recorder.Begun.Select(begun => begun.Key.ToString()).Should().Equal(expected, "the CaseKey of each step comes from its ActionRequest.Ref (AD-5)");
        this.recorder.Begun.Select(begun => begun.Returned).Should().Equal(expected, "case.begin returns the key it began");
    }

    [Then("the {int} keys are distinct and each examples row has its own row number")]
    public void ThenTheKeysAreDistinct(int count)
    {
        var keys = this.recorder!.Begun.Select(begun => begun.Key).ToList();
        keys.Should().HaveCount(count).And.OnlyHaveUniqueItems();
        keys.Select(key => key.ToString()).Should().OnlyHaveUniqueItems();

        var noRow = (int)Acceptance.Constant("OpaNet.Acceptance.Hosting.CaseKey", "NoExamplesRow")!;
        var rows = keys.Select(key => (int)Acceptance.Get(key, "ExamplesRow")!).ToList();
        rows.Should().Equal(new[] { noRow }.Concat(Enumerable.Range(0, count - 1)), "the plain case has no row and each examples row has its own, from 0");
        keys.Select(key => (string)Acceptance.Get(key, "Suite")!).Should().OnlyContain(suite => suite == this.suiteName);
        keys.Select(key => (string)Acceptance.Get(key, "Case")!).Should().Equal(this.expandedCases);
    }

    [Then("when each {string} returned, the journal already ended with that case's line")]
    public void ThenTheJournalLineWasWrittenBeforeReturn(string action)
    {
        action.Should().Be("case.begin");
        var lines = this.ExpectedJournalLines();
        foreach (var (begun, index) in this.recorder!.Begun.Select((begun, index) => (begun, index)))
        {
            begun.JournalOnReturn.Should().Equal(
                lines.Take(index + 1),
                "the journal line of {0} is written before case.begin returns",
                begun.Key);
        }
    }

    [Then("the journal holds exactly the {int} lines in run order, every case ended, and the trace file was written once at Stop")]
    public void ThenTheJournalHoldsTheLines(int count)
    {
        var lines = this.ExpectedJournalLines();
        lines.Should().HaveCount(count);
        File.ReadAllLines(this.journalPath!).Should().Equal(lines);
        ((IDictionary)Acceptance.Get(this.run!, "Cases")!).Count.Should().Be(0, "every case.begin had its case.end");
        this.traceBeforeStop.Should().BeFalse("the trace is written once, at Stop");
        File.Exists(this.tracePath).Should().BeTrue("Stop writes the run's trace");
    }

    // ---------------- MsTest 3 copies equal their sources after the three rewrites ----------------

    [Given("the OpaNet.Acceptance.MsTest build output of this configuration, with generated {string} sources and rewritten {string} copies under its obj")]
    public void GivenTheMsTestBuildOutput(string sourceFolder, string copyFolder)
    {
        this.intermediateDirectory = RepoPath($"{BindingsDirectory}/{MsTestProject}/obj/{BuildConfiguration}/{TargetFramework}");
        RequireGenerated(Path.Combine(this.intermediateDirectory, sourceFolder));
        RequireGenerated(Path.Combine(this.intermediateDirectory, copyFolder));
    }

    [When("the committed test class {string} of {string} runs with the TRX logger into a fresh results directory")]
    public async Task WhenTheTestClassRuns(string testClass, string project)
    {
        this.resultsDirectory = this.NewDirectory("rewrite-results");
        this.childRun = await RunTestProjectAsync(project, this.resultsDirectory, $"FullyQualifiedName~{testClass}");
    }

    [Then("that run exits {int} and its TRX reports the tests {string} Passed, with {int} failed and {int} not executed")]
    public void ThenTheClassRunPassed(int exitCode, string tests, int failed, int notExecuted)
    {
        this.childRun!.ExitCode.Should().Be(exitCode, this.childRun.Describe());
        var trx = this.SingleTrx($"{UnitTestProject}.dll");
        var counters = Counters(trx);
        ((int)counters.Attribute("failed")!).Should().Be(failed);
        ((int)counters.Attribute("notExecuted")!).Should().Be(notExecuted);
        var outcomes = Results(trx).ToDictionary(result => result.Name, result => result.Outcome);
        outcomes.Keys.Should().BeEquivalentTo(SplitList(tests), "the filter selects exactly that class");
        outcomes.Values.Should().OnlyContain(outcome => outcome == "Passed");
    }

    [Then("every {string} copy equals its {string} source after exactly the three AD-14 rewrites, byte for byte")]
    public void ThenEveryCopyEqualsItsSource(string copyFolder, string sourceFolder)
    {
        var sources = RequireGenerated(Path.Combine(this.intermediateDirectory!, sourceFolder));
        var copies = RequireGenerated(Path.Combine(this.intermediateDirectory!, copyFolder));
        copies.Select(Path.GetFileName).Should().BeEquivalentTo(sources.Select(Path.GetFileName), "every source has one copy of the same name");

        var mismatches = sources
            .Where(source => !File.ReadAllBytes(Path.Combine(this.intermediateDirectory!, copyFolder, Path.GetFileName(source)))
                .SequenceEqual(Utf8.GetBytes(Rewrite(File.ReadAllText(source)))))
            .Select(Path.GetFileName)
            .ToList();
        mismatches.Should().BeEmpty("each copy equals its source after the three AD-14 rewrites, byte for byte");
    }

    [Then("at least one source calls {string} and no copy does, and the run hook copy calls {string} for Start and Stop")]
    public void ThenNoCopyCallsTheUpstreamRun(string upstream, string observed)
    {
        upstream.Should().Be(UpstreamRun);
        observed.Should().Be(ObservedRun);
        var sources = RequireGenerated(Path.Combine(this.intermediateDirectory!, "BddSuite"));
        var copies = RequireGenerated(Path.Combine(this.intermediateDirectory!, "BddSuite.MsTest3"));

        sources.Should().Contain(source => File.ReadAllText(source).Contains(upstream, StringComparison.Ordinal), "the generator calls {0}", upstream);
        copies.Should().NotContain(copy => File.ReadAllText(copy).Contains(upstream, StringComparison.Ordinal), "every generated run goes through ObservedSuiteRun (D-18)");

        var hook = File.ReadAllText(copies.Single(copy => Path.GetFileName(copy) == "BddSuite.Run.g.cs"));
        hook.Should().Contain(observed + "Start(").And.Contain(observed + "Stop()");
        copies.Where(copy => Path.GetFileName(copy) != "BddSuite.Run.g.cs")
            .Should().OnlyContain(copy => File.ReadAllText(copy).Contains(observed + "Open(", StringComparison.Ordinal), "every suite class opens its suite through ObservedSuiteRun");
    }

    [Then("at least one copy still contains a backslash-escaped double quote")]
    public void ThenACopyContainsAnEscapedQuote()
    {
        RequireGenerated(Path.Combine(this.intermediateDirectory!, "BddSuite.MsTest3"))
            .Should().Contain(copy => File.ReadAllText(copy).Contains(EscapedQuote, StringComparison.Ordinal), "the D-15 regression check still covers the copies");
    }

    [Then("the built {string} holds no member reference to {string}")]
    public void ThenTheBuiltAssemblyHoldsNoMemberReference(string dll, string type)
    {
        var path = RepoPath($"{BindingsDirectory}/{MsTestProject}/bin/{BuildConfiguration}/{TargetFramework}/{dll}");
        File.Exists(path).Should().BeTrue("{0} is built in {1} before the E2E tests run", dll, BuildConfiguration);

        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        var referenced = metadata.MemberReferences
            .Select(handle => metadata.GetMemberReference(handle))
            .Where(member => member.Parent.Kind == HandleKind.TypeReference)
            .Select(member =>
            {
                var parent = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
                return $"{metadata.GetString(parent.Namespace)}.{metadata.GetString(parent.Name)}::{metadata.GetString(member.Name)}";
            })
            .ToList();

        referenced.Should().Contain(name => name.StartsWith("Bdd.Suite.Testing.SuiteTests::", StringComparison.Ordinal), "the walk sees the generated code's calls into Bdd.Suite.Testing");
        referenced.Should().NotContain(name => name.StartsWith(type + "::", StringComparison.Ordinal), "the compiled generated code calls ObservedSuiteRun, never {0}", type);
        metadata.TypeDefinitions.Select(handle => metadata.GetTypeDefinition(handle))
            .Should().Contain(definition => metadata.GetString(definition.Namespace) == "OpaNet.Acceptance.MsTest" && metadata.GetString(definition.Name) == "ObservedSuiteRun");
    }

    // ---------------- Missing Ref still fails loudly ----------------

    [Given("an AcceptanceRun whose journal is a fresh file in a TempDirFixture")]
    public void GivenAnAcceptanceRunWithAJournal()
    {
        this.temp = this.Own(new TempDirFixture());
        this.journalPath = this.temp.Combine("acceptance-executed.jsonl");
        File.Exists(this.journalPath).Should().BeFalse();
        var journal = Acceptance.New("OpaNet.Acceptance.Hosting.ExecutionJournal", this.journalPath);
        this.run = Acceptance.New("OpaNet.Acceptance.Hosting.AcceptanceRun", RepoRoot, Path.Combine(RepoRoot, "packages"), null, journal);
    }

    [Given("a fake ActionRequest for {string} on that run whose Ref is null")]
    public void GivenAFakeRequestWithoutRef(string action)
    {
        this.request = Acceptance.FakeRequest(action, string.Empty, this.run, "without-ref");
        Acceptance.Set(this.request, "Ref", null);
        Acceptance.Get(this.request, "Ref").Should().BeNull();
        Acceptance.Get(this.request, "State").Should().BeSameAs(this.run);
    }

    [When("the {string} handler runs")]
    public void WhenTheHandlerRuns(string action)
    {
        try
        {
            Acceptance.Handler(action, this.request!);
        }
        catch (Exception exception)
        {
            this.failure = exception;
        }
    }

    [Then("the step fails with ActionException.Failed and a message starting {string} that names {string} and {string}")]
    public void ThenTheStepFails(string prefix, string decision, string remedy)
    {
        this.failure.Should().NotBeNull("case.begin cannot identify its case without Ref");
        Acceptance.IsActionException(this.failure!).Should().BeTrue("the failure is an ActionException, got {0}", this.failure!.GetType().FullName);
        Acceptance.Get(this.failure!, "Reason").Should().Be(Acceptance.FailedReason, "the step threw ActionException.Failed");
        this.failure!.Message.Should().StartWith(prefix).And.Contain(decision).And.Contain(remedy);
    }

    [Then("no journal line is written and the run holds no case")]
    public void ThenNoJournalLineIsWritten()
    {
        File.Exists(this.journalPath).Should().BeFalse("no case began, so no journal line is written");
        ((IDictionary)Acceptance.Get(this.run!, "Cases")!).Count.Should().Be(0);
    }

    [Then("the same handler given a fake request whose Ref names case {string} returns {string} and writes exactly one journal line")]
    public void ThenTheSameHandlerWithRefWritesOneLine(string caseName, string key)
    {
        var withRef = Acceptance.FakeRequest("case.begin", string.Empty, this.run, caseName);
        var begun = Acceptance.Handler("case.begin", withRef)!;
        Acceptance.Call(begun, "Value", "case").Should().Be(key);

        var caseKey = Acceptance.CallStatic("OpaNet.Acceptance.Hosting.CaseKey", "From", withRef)!;
        File.ReadAllLines(this.journalPath!).Should().Equal(
            new[] { (string)Acceptance.CallStatic("OpaNet.Acceptance.Hosting.ExecutionJournal", "Line", caseKey)! },
            "the journal is live: only the request without Ref wrote nothing");

        Acceptance.Handler("case.end", Acceptance.FakeRequest("case.end", string.Empty, this.run, caseName));
        ((IDictionary)Acceptance.Get(this.run!, "Cases")!).Count.Should().Be(0);
    }

    // ---------------- H1 rehearsal passes case.begin ----------------

    [Given("the generated OpaNet.Acceptance.MsTest project built in this configuration from this branch")]
    public void GivenTheGeneratedProjectIsBuilt()
    {
        var dll = RepoPath($"{BindingsDirectory}/{MsTestProject}/bin/{BuildConfiguration}/{TargetFramework}/{MsTestProject}.dll");
        File.Exists(dll).Should().BeTrue("{0} is built in {1} by this project's build-order reference", MsTestProject, BuildConfiguration);
        var hook = RepoPath($"{BindingsDirectory}/{MsTestProject}/obj/{BuildConfiguration}/{TargetFramework}/BddSuite.MsTest3/BddSuite.Run.g.cs");
        File.ReadAllText(hook).Should().Contain(ObservedRun + "Start(", "this branch's build drives generated runs through ObservedSuiteRun");
    }

    [Given("the e2e workflow {string} runs these scenarios on {string}")]
    public void GivenTheWorkflowRunsOnBothOses(string workflow, string oses)
    {
        var text = File.ReadAllText(RepoPath(workflow));
        var matrix = Regex.Match(text, @"^\s*os:\s*\[(?<list>[^\]]*)\]", RegexOptions.Multiline);
        matrix.Success.Should().BeTrue("{0} has an os matrix", workflow);
        SplitList(matrix.Groups["list"].Value).Should().BeEquivalentTo(SplitList(oses));
        text.Should().Contain("Category=e2e&TestCategory=phase-engine-and-fixture-actions-h1", "the workflow runs this phase's scenarios, this one included");
    }

    [When("the {string} filter runs on this OS with the TRX logger and a fresh journal")]
    public async Task WhenTheRehearsalRuns(string filter)
    {
        this.resultsDirectory = this.NewDirectory("rehearsal-results");
        this.rehearsalJournal = Path.Combine(this.resultsDirectory, "acceptance-executed.jsonl");
        this.childRun = await RunTestProjectAsync(MsTestProject, this.resultsDirectory, filter, this.rehearsalJournal);

        // Not asserted: failures in steps after case.begin belong to Stage 2.4 while every stage-h1 case is pending.
        Console.WriteLine($"{this.childRun.Command} -> exit {this.childRun.ExitCode}");
    }

    [Then("the TRX of {string} holds at least {int} executed test and every failure names the action it failed in")]
    public void ThenTheTrxHoldsExecutedTests(string dll, int minimum)
    {
        this.rehearsalTrx = this.SingleTrx(dll);
        var executed = (int)Counters(this.rehearsalTrx).Attribute("executed")!;
        executed.Should().BeGreaterThanOrEqualTo(minimum, this.childRun!.Describe());

        var results = Results(this.rehearsalTrx);
        results.Should().HaveCount(executed);
        var unnamed = results
            .Where(result => result.Outcome == "Failed" && !FailedAction.IsMatch(result.Message ?? string.Empty))
            .Select(result => $"{result.Name}: {result.Message}")
            .ToList();
        unnamed.Should().BeEmpty("a generated test reports the step it failed in as '(<action>)', so a case.begin failure cannot hide");
    }

    [Then("the TRX holds no failure whose message comes from {string}")]
    public void ThenNoFailureComesFrom(string action)
    {
        FailuresFrom(this.rehearsalTrx!, action).Should().BeEmpty("generated runs give {0} its case identity through ObservedSuiteRun (D-18)", action);
    }

    [Then("the journal holds one distinct case key per executed test")]
    public void ThenTheJournalHoldsOneKeyPerTest()
    {
        var executed = (int)Counters(this.rehearsalTrx!).Attribute("executed")!;
        File.Exists(this.rehearsalJournal).Should().BeTrue("case.begin journals each case it begins");
        var lines = File.ReadAllLines(this.rehearsalJournal!).Where(line => line.Length > 0).ToList();
        lines.Should().HaveCount(executed, "every executed test began its case").And.OnlyHaveUniqueItems("each expanded test has its own CaseKey");
    }

    [Then("the committed rehearsal evidence under {string} holds a manifest, a gzipped TRX and a journal for each OS {string}")]
    public void ThenTheCommittedEvidenceExists(string directory, string oses)
    {
        foreach (var os in SplitList(oses))
        {
            var root = RepoPath($"{directory}/{os}");
            using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "manifest.json")));
            var m = manifest.RootElement;
            m.GetProperty("os").GetString().Should().Be(os);
            m.GetProperty("commit").GetString().Should().MatchRegex("^[0-9a-f]{40}$", "the manifest names the commit the {0} run was built from", os);
            m.GetProperty("command").GetString().Should().Contain("--filter \"TestCategory=stage-h1&TestCategory=gate\"").And.Contain(MsTestProject);

            var trxBytes = Gunzip(Path.Combine(root, m.GetProperty("trx").GetString()!));
            var journal = File.ReadAllLines(Path.Combine(root, m.GetProperty("journal").GetString()!)).Where(line => line.Length > 0).ToList();
            this.evidence[os] = new Evidence(
                os,
                m.GetProperty("trxSha256").GetString()!,
                m.GetProperty("counters").GetProperty("executed").GetInt32(),
                trxBytes,
                XDocument.Parse(Utf8.GetString(trxBytes)),
                journal);
        }

        this.evidence.Keys.Should().BeEquivalentTo(SplitList(oses));
    }

    // The manifest's commit and trees record what the evidence was built from; this check ties the evidence to the tree
    // under test by its effect: the evidence must cover exactly the tests and case keys of this scenario's live rehearsal.
    [Then("each OS's evidence ran the same tests and began the same case keys as this rehearsal")]
    public void ThenTheEvidenceMatchesThisRehearsal()
    {
        this.rehearsalTrx.Should().NotBeNull("this scenario's rehearsal ran before its evidence is compared");
        var liveTests = Results(this.rehearsalTrx!).Select(result => result.Name).ToList();
        var liveJournal = File.ReadAllLines(this.rehearsalJournal!).Where(line => line.Length > 0).ToList();

        var stale = new List<string>();
        foreach (var (os, run) in this.evidence)
        {
            var tests = Results(run.Trx).Select(result => result.Name).ToList();
            stale.AddRange(liveTests.Except(tests, StringComparer.Ordinal).Select(name => $"{os}: test '{name}' ran in this rehearsal but not in the evidence"));
            stale.AddRange(tests.Except(liveTests, StringComparer.Ordinal).Select(name => $"{os}: test '{name}' is in the evidence but not in this rehearsal"));
            stale.AddRange(liveJournal.Except(run.Journal, StringComparer.Ordinal).Select(line => $"{os}: case key {line} began in this rehearsal but not in the evidence"));
            stale.AddRange(run.Journal.Except(liveJournal, StringComparer.Ordinal).Select(line => $"{os}: case key {line} is in the evidence but not in this rehearsal"));
        }

        stale.Should().BeEmpty(
            "the committed evidence must come from the stage-h1 cases of this tree; regenerate the evidence on Linux and Windows with each manifest's command and update its commit, trees, trxSha256 and counters");
    }

    [Then("each OS's evidence TRX matches its manifest's SHA-256 and counters, was written on that OS, and holds no failure whose message comes from {string}")]
    public void ThenEachEvidenceTrxHoldsNoFailureFrom(string action)
    {
        foreach (var (os, run) in this.evidence)
        {
            Convert.ToHexString(SHA256.HashData(run.TrxBytes)).Should().BeEquivalentTo(run.Sha256, "the {0} TRX is the one its manifest recorded", os);
            var executed = (int)Counters(run.Trx).Attribute("executed")!;
            executed.Should().Be(run.Executed).And.BeGreaterThan(0, "the {0} run executed the stage-h1 cases", os);
            var results = Results(run.Trx);
            results.Should().HaveCount(executed);
            results.Where(result => result.Outcome == "Failed" && !FailedAction.IsMatch(result.Message ?? string.Empty))
                .Select(result => $"{result.Name}: {result.Message}")
                .Should().BeEmpty("every {0} failure names the action it failed in", os);

            // The generated stack frames point into the repo with the run's own path separator.
            var separator = os == "windows" ? "{repo}\\tests\\bdd\\" : "{repo}/tests/bdd/";
            Utf8.GetString(run.TrxBytes).Should().Contain(separator, "the {0} TRX was written by a run on {0}", os);

            FailuresFrom(run.Trx, action).Should().BeEmpty("the {0} rehearsal gives {1} its case identity through ObservedSuiteRun (D-18)", os, action);
        }
    }

    [Then("each OS's evidence journal holds one distinct case key per executed test of its TRX, and both OSes began the same cases")]
    public void ThenEachEvidenceJournalMatchesItsTrx()
    {
        foreach (var (os, run) in this.evidence)
        {
            run.Journal.Should().HaveCount(run.Executed, "every executed {0} test began its case", os).And.OnlyHaveUniqueItems();
            var journalCases = run.Journal.Select(line => JsonDocument.Parse(line).RootElement.GetProperty("case").GetString()!);
            journalCases.Should().BeEquivalentTo(
                Results(run.Trx).Select(result => result.Name),
                "the {0} journal holds one line for each test of its TRX, examples rows included, under the test's own expanded name",
                os);
        }

        this.evidence.Values.Select(run => run.Journal.Order(StringComparer.Ordinal).ToList()).Distinct(new SequenceComparer()).Should()
            .ContainSingle("Linux and Windows began the same cases with the same keys");
    }

    // ---------------- helpers ----------------

    private static string RepoRoot { get; } = FindRepoRoot();

    private static string BuildConfiguration { get; } =
        typeof(GeneratedRunCaseIdentitySteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
        ?? throw new InvalidOperationException("The test assembly records no build configuration.");

    private static string SchemaRoot => RepoPath("tests/bdd/schema");

    private static (string Status, string? Message) Result(object caseResult) =>
        ((string)Acceptance.Get(caseResult, "Status")!, (string?)Acceptance.Get(caseResult, "Message"));

    private static string Rewrite(string text) =>
        Rewrites.Aggregate(text, (current, rewrite) => current.Replace(rewrite.From, rewrite.To, StringComparison.Ordinal));

    private static string[] RequireGenerated(string directory)
    {
        Directory.Exists(directory).Should().BeTrue("{0} is written by the build of {1} in {2}", directory, MsTestProject, BuildConfiguration);
        var files = Directory.GetFiles(directory, "*.g.cs");
        files.Should().NotBeEmpty("{0} holds the generated files", directory);
        return files;
    }

    private static List<string> SplitList(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static XElement Counters(XDocument trx) => trx.Descendants(XName.Get("Counters", TrxNamespace)).Single();

    private static List<string> FailuresFrom(XDocument trx, string action) =>
        Results(trx)
            .Where(result => result.Outcome != "Passed")
            .Where(result => FailedAction.Match(result.Message ?? string.Empty).Groups["action"].Value == action ||
                (result.Message ?? string.Empty).Contains(action, StringComparison.Ordinal) ||
                (result.Message ?? string.Empty).Contains("ActionRequest.Ref", StringComparison.Ordinal))
            .Select(result => $"{result.Name}: {result.Message}")
            .ToList();

    private static byte[] Gunzip(string path)
    {
        using var file = File.OpenRead(path);
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var buffer = new MemoryStream();
        gzip.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static List<(string Name, string Outcome, string? Message)> Results(XDocument trx)
    {
        XNamespace ns = TrxNamespace;
        return trx.Descendants(ns + "UnitTestResult")
            .Select(result => (
                (string)result.Attribute("testName")!,
                (string)result.Attribute("outcome")!,
                (string?)result.Element(ns + "Output")?.Element(ns + "ErrorInfo")?.Element(ns + "Message")))
            .ToList();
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

    // --no-build: built in this configuration by this project's build-order references. A filter with a positive
    // TestCategory predicate replaces the project's default filter; any other filter is ANDed with it.
    private static Task<ProcessRun> RunTestProjectAsync(string project, string results, string filter, string? journal = null)
    {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        var info = new ProcessStartInfo(!string.IsNullOrEmpty(host) && File.Exists(host) ? host : "dotnet")
        {
            WorkingDirectory = RepoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in new[]
                 {
                     "test", RepoPath($"{BindingsDirectory}/{project}/{project}.csproj"), "--configuration", BuildConfiguration, "--no-build",
                     "--logger", $"trx;LogFileName={project}.trx", "--results-directory", results, "--filter", filter, "-nodeReuse:false",
                 })
        {
            info.ArgumentList.Add(arg);
        }

        foreach (var name in info.Environment.Keys.Where(key =>
                     key.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase) || key.StartsWith("VSTEST", StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("OPANET_ACCEPTANCE_PROCESS", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            info.Environment.Remove(name);
        }

        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        info.Environment["DOTNET_NOLOGO"] = "1";
        info.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        info.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";

        // Replaces an outer gate's journal, so the nested run never writes into it.
        info.Environment["OPANET_ACCEPTANCE_JOURNAL"] = journal ?? Path.Combine(results, "acceptance-executed.jsonl");
        return RunAsync(info);
    }

    private static async Task<ProcessRun> RunAsync(ProcessStartInfo info)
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
            using var timeout = new CancellationTokenSource(ProcessTimeout);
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

                throw new TimeoutException($"{command} did not finish within {ProcessTimeout}.");
            }

            return new ProcessRun(command, process.ExitCode, await stdout, await stderr);
        }
    }

    private T Own<T>(T disposable)
        where T : IDisposable
    {
        this.disposables.Add(disposable);
        return disposable;
    }

    private string NewDirectory(string name)
    {
        var fixture = this.Own(new TempDirFixture());
        var path = fixture.Combine(name);
        Directory.CreateDirectory(path);
        return path;
    }

    private XDocument SingleTrx(string dll)
    {
        XNamespace ns = TrxNamespace;
        var found = Directory.GetFiles(this.resultsDirectory!, "*.trx", SearchOption.AllDirectories)
            .Select(XDocument.Load)
            .Where(trx => trx.Descendants(ns + "UnitTest")
                .Any(test => ((string?)test.Attribute("storage") ?? string.Empty).Contains(dll, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        found.Should().ContainSingle("the run writes one TRX for {0}; {1}", dll, this.childRun?.Describe());
        return found[0];
    }

    private List<string> ExpectedJournalLines() =>
        this.recorder!.Begun
            .Select(begun => (string)Acceptance.CallStatic("OpaNet.Acceptance.Hosting.ExecutionJournal", "Line", begun.Key)!)
            .ToList();

    /// <summary>One finished child process.</summary>
    private sealed record Evidence(string Os, string Sha256, int Executed, byte[] TrxBytes, XDocument Trx, List<string> Journal);

    private sealed class SequenceComparer : IEqualityComparer<List<string>>
    {
        public bool Equals(List<string>? x, List<string>? y) => x is not null && y is not null && x.SequenceEqual(y, StringComparer.Ordinal);

        public int GetHashCode(List<string> obj) => obj.Count;
    }

    private sealed record ProcessRun(string Command, int ExitCode, string StdOut, string StdErr)
    {
        public string Describe() => $"{this.Command} exited {this.ExitCode}\n{Tail(this.StdOut)}\n{Tail(this.StdErr)}";

        private static string Tail(string text) => text.Length <= 4000 ? text : text[^4000..];
    }

    /// <summary>Sets an environment variable for its lifetime and restores the previous value.</summary>
    private sealed class EnvironmentScope : IDisposable
    {
        private readonly string name;
        private readonly string? previous;

        public EnvironmentScope(string name, string? value)
        {
            this.name = name;
            this.previous = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, value);
        }

        public void Dispose() => Environment.SetEnvironmentVariable(this.name, this.previous);
    }

    /// <summary>Ends the ObservedSuiteRun when a scenario stops before its own Stop (idempotent).</summary>
    private sealed class StopRun : IDisposable
    {
        public void Dispose() => Acceptance.CallStatic(ObservedSuiteRunType, "Stop");
    }

    /// <summary>
    /// Wraps the <c>case.begin</c> handler: as it returns, records the key of the step's case (from its
    /// <c>ActionRequest.Ref</c>), the key <c>case.begin</c> returned, and the journal as it stood at that moment.
    /// </summary>
    private sealed class BeginRecorder(string journalPath)
    {
        private Delegate? inner;

        public List<(object Key, string? Returned, string[] JournalOnReturn)> Begun { get; } = [];

        /// <summary>A copy of <paramref name="registration"/> whose handler is this recorder around the original.</summary>
        public object Wrap(object registration)
        {
            var type = registration.GetType();
            var handler = type.GetProperty("Handler", BindingFlags.Public | BindingFlags.Instance)
                ?? throw new InvalidOperationException($"{type.FullName} has no Handler.");
            this.inner = (Delegate)handler.GetValue(registration)!;
            var copy = type.IsValueType
                ? registration
                : type.GetMethod("<Clone>$", BindingFlags.Public | BindingFlags.Instance)!.Invoke(registration, null)!;

            // Func<object, object?> bound to Func<ActionRequest, object?>: parameter contravariance across the context.
            var wrapped = Delegate.CreateDelegate(handler.PropertyType, this, typeof(BeginRecorder).GetMethod(nameof(this.Handle))!);
            handler.SetValue(copy, wrapped);
            return copy;
        }

        public object? Handle(object request)
        {
            object? returned;
            try
            {
                returned = this.inner!.DynamicInvoke(request);
            }
            catch (TargetInvocationException exception) when (exception.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
                throw;
            }

            var journal = File.Exists(journalPath) ? File.ReadAllLines(journalPath) : [];
            var key = Acceptance.CallStatic("OpaNet.Acceptance.Hosting.CaseKey", "From", request)!;
            this.Begun.Add((key, returned is null ? null : Acceptance.Call(returned, "Value", "case") as string, journal));
            return returned;
        }
    }

    /// <summary>
    /// Late-bound access to the acceptance binding, <c>OpaNet.Acceptance.MsTest</c>, the Bdd.Suite runtime and the harness
    /// unit-test helpers, loaded once per test run from <c>OpaNet.Acceptance.UnitTest</c>'s output folder (built by this
    /// project's build-order reference in the same configuration). Reflection exceptions are unwrapped so the binding's
    /// own exception surfaces unchanged.
    /// </summary>
    private static class Acceptance
    {
        private const string HostAssemblyName = UnitTestProject;
        private static readonly Lazy<string> HostPath = new(FindHostPath);
        private static readonly Lazy<BindingLoadContext> LoadContext = new(() => new BindingLoadContext(HostPath.Value));
        private static readonly Lazy<IReadOnlyList<Assembly>> Assemblies = new(Load);

        public static string FailedReason { get; } = (string)Get(CallStatic("Bdd.Suite.Actions.ActionException", "Failed", "probe")!, "Reason")!;

        public static Type Type(string fullName) =>
            Assemblies.Value.Select(assembly => assembly.GetType(fullName)).FirstOrDefault(type => type is not null)
            ?? throw new InvalidOperationException($"{fullName} is not in {string.Join(", ", Assemblies.Value.Select(a => a.GetName().Name))}.");

        public static string? TypeName(object value) => value.GetType().FullName;

        public static bool IsActionException(Exception exception) =>
            exception.GetType().FullName == "Bdd.Suite.Actions.ActionException";

        public static object New(string typeName, params object?[] args)
        {
            var type = Type(typeName);
            var constructor = Resolve(type.GetConstructors(), args, typeName);
            return Unwrap(() => constructor.Invoke(Complete(constructor, args)))!;
        }

        public static object? Get(object target, string name) =>
            Property(target.GetType(), name).GetValue(target);

        public static void Set(object target, string name, object? value) =>
            Property(target.GetType(), name).SetValue(target, value);

        public static object? GetStatic(string typeName, string name) =>
            Unwrap(() => (Type(typeName).GetProperty(name, BindingFlags.Public | BindingFlags.Static)
                ?? throw new InvalidOperationException($"{typeName} has no public static property {name}.")).GetValue(null));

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

        /// <summary>An <c>ActionRequest</c> built by the harness's own <c>FakeActionRequest</c> (suite <c>fake</c>).</summary>
        public static object FakeRequest(string action, string yaml, object? run, string caseName) =>
            CallStatic("OpaNet.Acceptance.UnitTest.FakeActionRequest", "For", action, yaml, run, caseName)!;

        /// <summary>Runs the opanet handler registered for <paramref name="action"/>.</summary>
        public static object? Handler(string action, object request)
        {
            var method = action switch
            {
                "case.begin" => "CaseBegin",
                "case.end" => "CaseEnd",
                _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Only case.begin and case.end are driven here."),
            };
            ((IEnumerable<string>)Type("OpaNet.Acceptance.OpaNetActions").GetProperty("Implemented")!.GetValue(null)!)
                .Should().Contain(action);
            return CallStatic("OpaNet.Acceptance.OpaNetActions", method, request);
        }

        private static PropertyInfo Property(Type type, string name) =>
            type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new InvalidOperationException($"{type.FullName} has no public property {name}.");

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
                context.LoadFromAssemblyName(new AssemblyName("OpaNet.Acceptance.MsTest")),
                context.LoadFromAssemblyName(new AssemblyName("Bdd.Suite")),
            ];
        }

        private static string FindHostPath()
        {
            var path = RepoPath($"{BindingsDirectory}/{HostAssemblyName}/bin/{BuildConfiguration}/{new DirectoryInfo(AppContext.BaseDirectory).Name}/{HostAssemblyName}.dll");
            File.Exists(path).Should().BeTrue("{0} is built in {1} before the E2E tests run", HostAssemblyName, BuildConfiguration);
            return path;
        }

        /// <summary>Resolves the harness's dependencies (Bdd.Suite, YamlDotNet 16, JsonSchema.Net 7, NodaTime, MSTest) from its deps.json.</summary>
        private sealed class BindingLoadContext(string mainAssemblyPath) : AssemblyLoadContext("OpaNet.Acceptance.GeneratedRunCaseIdentity")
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
