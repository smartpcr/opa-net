// -----------------------------------------------------------------------
// <copyright file="per-case-lifecycle-actionsSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.harness_foundation_h0;

using System.Collections;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.Loader;
using System.Text.Json;
using FluentAssertions;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>per-case-lifecycle-actions.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase
/// "Harness Foundation H0", Stage 1.2 Per Case Lifecycle Actions). The built <c>OpaNet.Acceptance</c> binding and its
/// <c>Smartpcr.BddSuite</c> runtime are loaded from <c>OpaNet.Acceptance.MsTest</c>'s output folder in a separate
/// <see cref="AssemblyLoadContext"/> (this project keeps their YamlDotNet and JsonSchema.Net ranges out of its graph,
/// NU1608) and driven through <see cref="Acceptance"/>: the real <c>case.begin</c> / <c>case.end</c> handlers, the
/// <c>AcceptanceRun</c>, its <c>ResourceStack</c> and <c>ExecutionJournal</c>, and the runtime's <c>SuiteSession</c>.
/// Only BCL types (<see cref="IAsyncDisposable"/>, delegates, collections) cross the context boundary.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class PerCaseLifecycleActionsSteps
{
    private const string FeatureTitle = "harness_foundation_h0_per_case_lifecycle_actions";
    private const string Suite = "lifecycle";
    private static readonly TimeSpan BeginTimeout = TimeSpan.FromSeconds(30);

    private readonly List<string> disposalLog = [];
    private readonly List<IDisposable> disposables = [];

    private object? run;
    private object? context;
    private Exception? failure;
    private object? capture;

    private object? session;
    private List<object> rowSessions = [];
    private object? trace;
    private object? caseResult;
    private List<object> casesWhileStepsRan = [];
    private string? workspacePath;
    private bool workspaceExistedAfterSteps;

    private string? journalPath;
    private string? journalVariable;

    [AfterScenario]
    public void DisposeScenarioResources()
    {
        foreach (var disposable in Enumerable.Reverse(this.disposables))
        {
            disposable.Dispose();
        }

        this.disposables.Clear();
    }

    // ---------------- case.end disposes / fails on a leak ----------------

    [Given("an AcceptanceCase begun by {string} for case {string}")]
    public void GivenAnAcceptanceCaseBegun(string action, string caseName)
    {
        this.run = Acceptance.New("OpaNet.Acceptance.Hosting.AcceptanceRun", RepoRoot, Path.Combine(RepoRoot, "packages"));
        var begun = Acceptance.Handler(action, Acceptance.Request(action, Suite, caseName, -1, this.run));
        Acceptance.Call(begun!, "Value", "case").Should().Be($"{Suite}/{caseName}");
        this.context = Acceptance.Call(this.run, "For", Acceptance.Request(action, Suite, caseName, -1, this.run));
        this.CaseKeys().Should().ContainSingle();
    }

    [Given("the fake resources {string} are registered on its resource stack in that order")]
    public void GivenTheFakeResourcesAreRegistered(string names)
    {
        foreach (var name in SplitList(names))
        {
            this.Push(name, new FakeResource(name, this.disposalLog), stillRunning: null);
        }
    }

    [Given("the fake background resource {string} is registered and reports itself running after disposal")]
    public void GivenTheFakeBackgroundResourceIsRegistered(string name)
    {
        this.Push(name, new FakeResource(name, this.disposalLog), stillRunning: () => true);
    }

    [Given("the fake resource {string} is registered and its DisposeAsync throws {string}")]
    public void GivenTheThrowingFakeResourceIsRegistered(string name, string message)
    {
        this.Push(name, new FakeResource(name, this.disposalLog, new InvalidOperationException(message)), stillRunning: null);
    }

    [When("{string} runs for case {string}")]
    public void WhenTheActionRunsForCase(string action, string caseName)
    {
        try
        {
            this.capture = Acceptance.Handler(action, Acceptance.Request(action, Suite, caseName, -1, this.run!));
        }
        catch (Exception exception) when (Acceptance.IsActionException(exception))
        {
            this.failure = exception;
        }
    }

    [Then("the disposal log is {string}")]
    public void ThenTheDisposalLogIs(string expected)
    {
        lock (this.disposalLog)
        {
            this.disposalLog.Should().Equal(SplitList(expected));
        }
    }

    [Then("the {string} capture is disposed {int} with leaks {string}")]
    public void ThenTheCaptureIs(string action, int disposed, string leaks)
    {
        this.failure.Should().BeNull("{0} succeeds when nothing leaks", action);
        AssertDisposalCapture(this.capture, disposed, leaks);
    }

    [Then("{string} throws ActionException.Failed whose message names {string}")]
    public void ThenTheActionThrowsNaming(string action, string expected)
    {
        this.AssertFailed(expected);
        this.failure!.Message.Should().StartWith($"{action}: ");
    }

    [Then("the failure's capture is disposed {int} with leaks {string}")]
    public void ThenTheFailureCaptureIs(int disposed, string leaks)
    {
        this.failure.Should().NotBeNull();
        AssertDisposalCapture(Acceptance.Get(this.failure!, "Detail"), disposed, leaks);
    }

    [Then("AcceptanceRun.Cases is empty")]
    public void ThenTheCasesAreEmpty()
    {
        this.CaseKeys().Should().BeEmpty("every case.begin was matched by a case.end");
    }

    // ---------------- Cleanup still runs after a failing step ----------------

    [Given("an in-memory suite whose only case has a failing asserting step between the {string} and {string} hooks")]
    public void GivenAFailingInMemorySuite(string begin, string end)
    {
        this.session = this.OpenSession($"""
            suite: {Suite}
            beforeEach:
              - action: {begin}
            afterEach:
              - action: {end}
            tests:
              - name: fails-midway
                steps:
                  - when: deliberate failure
                    action: core.set
                    value: 41
                    captureAs: answer
                    asserts:
                      - var: answer
                        equals: 42
                  - action: core.noop
            """);
    }

    [Given("a SuiteSession opened over it with the opanet extension and a step observer")]
    public void GivenASuiteSessionOpened()
    {
        this.session.Should().NotBeNull();
        Acceptance.Get(this.session!, "Cases").Should().BeAssignableTo<IEnumerable<string>>().Which.Should().ContainSingle();
    }

    [When("the case begins through the SuiteSession beforeEach hook")]
    public void WhenTheCaseBeginsThroughBeforeEach()
    {
        Acceptance.Call(this.session!, "BeforeEach", 0);
        this.CaseKeys().Should().ContainSingle("the beforeEach case.begin opened the case");
    }

    [When("a TempDirFixture workspace {string} holding a file is registered on the begun case's resource stack")]
    public void WhenATempWorkspaceIsRegistered(string name)
    {
        var workspace = new TempDirFixture();

        // Safety net only: if case.end never runs, the scenario still removes the directory (Dispose is idempotent).
        this.disposables.Add(workspace);
        workspace.WriteFile(Path.Combine("state", "disk.vhdx"), "case data");
        this.workspacePath = workspace.Path;

        var begun = ((IDictionary)Acceptance.Get(this.run!, "Cases")!).Values.Cast<object>().Single();
        Acceptance.Call(Acceptance.Get(begun, "Resources")!, "Push", name, new TempWorkspace(name, workspace, this.disposalLog), null);
    }

    [When("the case's steps and afterEach hook run through the SuiteSession")]
    public void WhenTheStepsAndAfterEachRun()
    {
        Acceptance.Call(this.session!, "RunCase", 0);
        this.casesWhileStepsRan = this.CaseKeys();
        this.workspaceExistedAfterSteps = Directory.Exists(this.workspacePath);
        this.caseResult = Acceptance.Call(this.session!, "AfterEach", 0);
        Acceptance.Call(this.session!, "Teardown");
    }

    [Then("the temp workspace still existed when the failing step finished")]
    public void ThenTheWorkspaceExistedAfterTheSteps()
    {
        this.workspaceExistedAfterSteps.Should().BeTrue("only case.end disposes the case's resources");
    }

    [Then("the temp workspace no longer exists")]
    public void ThenTheWorkspaceNoLongerExists()
    {
        this.workspacePath.Should().NotBeNull();
        Directory.Exists(this.workspacePath).Should().BeFalse("case.end disposed the workspace after the failed step");
    }

    [Then("AcceptanceRun.Cases held the case's key while its steps ran")]
    public void ThenTheCasesHeldTheKey()
    {
        this.casesWhileStepsRan.Should().ContainSingle("the beforeEach case.begin opened the case");
        var key = this.casesWhileStepsRan[0];
        Acceptance.Get(key, "Suite").Should().Be(Suite);
        Acceptance.Get(key, "Case").Should().Be("fails-midway");
        Acceptance.Get(key, "ExamplesRow").Should().Be(-1);
    }

    [Then("the case is reported {string} with a message containing {string}")]
    public void ThenTheCaseIsReported(string status, string message)
    {
        Acceptance.Get(this.caseResult!, "Status").Should().Be(status);
        Acceptance.Get(this.caseResult!, "Message").Should().BeOfType<string>().Which.Should().Contain(message);
    }

    [Then("the afterEach hook did not fail")]
    public void ThenTheAfterEachHookDidNotFail()
    {
        Acceptance.Get(this.caseResult!, "AfterEachFailed").Should().Be(false);
    }

    [Then("the trace shows {string} {string} in phase {string}")]
    public void ThenTheTraceShows(string action, string status, string phase)
    {
        this.TraceEntries().Should().Contain(
            entry => entry.Action == action && entry.Status == status && entry.Phase == phase,
            "the trace records every step the session ran:\n{0}",
            string.Join("\n", this.TraceEntries()));
    }

    [Then("the trace has no {string} step")]
    public void ThenTheTraceHasNoStep(string action)
    {
        this.TraceEntries().Should().NotContain(entry => entry.Action == action, "the steps after the failure do not run");
    }

    // ---------------- Examples rows get separate case contexts ----------------

    [Given("an in-memory suite whose case {string} has {int} examples rows and a SuiteSession opened over it")]
    public void GivenAnOutlineSuite(string caseName, int rows)
    {
        var examples = string.Join("\n", Enumerable.Range(0, rows).Select(row => $"      - n: {row}"));
        var suiteText = $"""
            suite: {Suite}
            beforeEach:
              - action: case.begin
            afterEach:
              - action: case.end
            tests:
              - name: {caseName}
                examples:
            {examples}
                steps:
                  - action: core.noop
            """;

        // A session runs one case at a time, so each row gets its own session over the same AcceptanceRun; that keeps
        // all rows begun at once, as concurrent generated test methods would.
        this.rowSessions = Enumerable.Range(0, rows).Select(_ => this.OpenSession(suiteText)).ToList();
        this.rowSessions.Should().AllSatisfy(session =>
            Acceptance.Get(session, "Cases").Should().BeAssignableTo<IEnumerable<string>>().Which.Should().HaveCount(rows));
    }

    [When("each row calls {string} through the beforeEach hook")]
    public void WhenEachRowCallsBeforeEach(string action)
    {
        this.ForEachRow("BeforeEach");
    }

    [When("each row calls {string} through the afterEach hook")]
    public void WhenEachRowCallsAfterEach(string action)
    {
        this.ForEachRow("AfterEach");
        this.rowSessions.ForEach(session => Acceptance.Call(session, "Teardown"));
    }

    [Then("AcceptanceRun.Cases holds {int} distinct CaseKeys for case {string} with ExamplesRow {string}")]
    public void ThenTheCasesHoldDistinctKeys(int count, string caseName, string rows)
    {
        var keys = this.CaseKeys();
        keys.Should().HaveCount(count).And.OnlyHaveUniqueItems();
        keys.Select(key => Acceptance.Get(key, "Suite")).Should().AllBeEquivalentTo(Suite);
        keys.Select(key => (int)Acceptance.Get(key, "ExamplesRow")!).Order()
            .Should().Equal(SplitList(rows).Select(int.Parse));

        // The runtime expands each examples row's name as "<case> [n=<value>]", so every key carries exactly the name
        // its own row was given, paired with that row's ExamplesRow.
        keys.Should().AllSatisfy(key =>
        {
            var row = (int)Acceptance.Get(key, "ExamplesRow")!;
            Acceptance.Get(key, "Case").Should().Be($"{caseName} [n={row}]");
        });
    }

    [When("{string} runs a second time for examples row {int}")]
    public void WhenTheActionRunsASecondTime(string action, int row)
    {
        var key = this.CaseKeys().Single(key => (int)Acceptance.Get(key, "ExamplesRow")! == row);
        try
        {
            Acceptance.Handler(action, Acceptance.Request(action, Suite, (string)Acceptance.Get(key, "Case")!, row, this.run!));
        }
        catch (Exception exception) when (Acceptance.IsActionException(exception))
        {
            this.failure = exception;
        }
    }

    [Then("it throws ActionException.Failed whose message contains {string}")]
    public void ThenItThrows(string expected)
    {
        this.AssertFailed(expected);
    }

    [Then("AcceptanceRun.Cases still holds {int} cases")]
    public void ThenTheCasesStillHold(int count)
    {
        this.CaseKeys().Should().HaveCount(count, "a rejected case.begin leaves the begun case untouched");
    }

    // ---------------- Journal records one line per case.begin ----------------

    [Given("{string} points at {string} under a TempDirFixture")]
    public void GivenTheJournalVariablePointsUnderATempDir(string variable, string relative)
    {
        Acceptance.Constant("OpaNet.Acceptance.Hosting.ExecutionJournal", "Variable").Should().Be(variable);
        var temp = new TempDirFixture();
        this.disposables.Add(temp);
        this.journalVariable = variable;
        this.journalPath = temp.Combine(Path.Combine(relative.Split('/')));
        File.Exists(this.journalPath).Should().BeFalse();
    }

    [Given("an AcceptanceRun started from that environment")]
    public void GivenAnAcceptanceRunStartedFromThatEnvironment()
    {
        // The same entry OpaNetExtension.Start uses, with the variable overlaid on the process environment rather than
        // set on it, so neither parallel scenarios nor an outer run's journal see it.
        Func<string, string?> environment = name =>
            name == this.journalVariable ? this.journalPath : Environment.GetEnvironmentVariable(name);
        this.run = Acceptance.CallStatic(
            "OpaNet.Acceptance.Hosting.AcceptanceRun",
            "Start",
            new Dictionary<string, string>(StringComparer.Ordinal),
            environment,
            AppContext.BaseDirectory);
        var journal = Acceptance.Get(this.run!, "Journal");
        journal.Should().NotBeNull("{0} turns the journal on", this.journalVariable);
        Acceptance.Get(journal!, "Path").Should().Be(Path.GetFullPath(this.journalPath!));
    }

    [When("case {string} and examples row {int} of case {string} begin concurrently through {string}")]
    public void WhenTwoCasesBeginConcurrently(string first, int row, string second, string action)
    {
        // Two dedicated threads released together, so both case.begin calls race for the journal.
        using var start = new Barrier(2);
        var begins = new[] { (Case: first, Row: -1), (Case: second, Row: row) }
            .Select(item => Acceptance.Request(action, "journal", item.Case, item.Row, this.run!))
            .Select(request => Task.Factory.StartNew(
                () =>
                {
                    start.SignalAndWait(BeginTimeout).Should().BeTrue("both case.begin threads start");
                    Acceptance.Handler(action, request);
                },
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default))
            .ToArray();
        Task.WaitAll(begins, BeginTimeout).Should().BeTrue("both case.begin calls finish");
    }

    [Then("the journal file holds exactly {int} lines")]
    public void ThenTheJournalHoldsLines(int count)
    {
        var text = File.ReadAllText(this.journalPath!);
        text.Should().EndWith("\n", "every line is complete");
        text.Split('\n')[..^1].Should().HaveCount(count).And.NotContain(string.Empty);
    }

    [Then("every journal line is one complete JSON object with keys {string}")]
    public void ThenEveryJournalLineIsAnObject(string keys)
    {
        foreach (var line in this.JournalLines())
        {
            using var document = JsonDocument.Parse(line);
            document.RootElement.ValueKind.Should().Be(JsonValueKind.Object, line);
            document.RootElement.EnumerateObject().Select(property => property.Name).Should().Equal(SplitList(keys), line);
        }
    }

    [Then("the journal lines are {string} and {string}")]
    public void ThenTheJournalLinesAre(string first, string second)
    {
        var entries = this.JournalLines().Select(line =>
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            return $"{root.GetProperty("suite").GetString()}|{root.GetProperty("case").GetString()}|{root.GetProperty("row").GetRawText()}";
        });
        entries.Should().BeEquivalentTo(first, second);
    }

    // ---------------- helpers ----------------

    private static string RepoRoot { get; } = FindRepoRoot();

    private static List<string> SplitList(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static void AssertDisposalCapture(object? capture, int disposed, string leaks)
    {
        capture.Should().NotBeNull();
        Acceptance.TypeName(capture!).Should().Be("Bdd.Suite.Model.OrderedMap");
        Acceptance.Call(capture!, "Keys").Should().BeAssignableTo<IEnumerable<string>>().Which.Should().Equal("disposed", "leaks");
        Acceptance.Call(capture!, "Value", "disposed").Should().Be((long)disposed);
        var expected = leaks == "[]" ? new List<string>() : SplitList(leaks);
        Acceptance.Call(capture!, "Value", "leaks").Should().BeAssignableTo<IEnumerable>().Which.Cast<object?>().Should().Equal(expected);
    }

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

    private void AssertFailed(string expected)
    {
        this.failure.Should().NotBeNull("the action fails");
        Acceptance.Get(this.failure!, "Reason").Should().Be(Acceptance.FailedReason, "the action threw ActionException.Failed");
        this.failure!.Message.Should().Contain(expected);
    }

    private void Push(string name, IAsyncDisposable resource, Func<bool>? stillRunning)
    {
        var resources = Acceptance.Get(this.context!, "Resources")!;
        Acceptance.Call(resources, "Push", name, resource, stillRunning);
    }

    private List<object> CaseKeys() =>
        ((IDictionary)Acceptance.Get(this.run!, "Cases")!).Keys.Cast<object>().ToList();

    private IEnumerable<string> JournalLines() => File.ReadAllText(this.journalPath!).Split('\n')[..^1];

    private List<(string Phase, string Case, string Action, string Status)> TraceEntries() =>
        ((IEnumerable)Acceptance.Get(this.trace!, "Entries")!).Cast<object>()
            .Select(entry => (
                (string)Acceptance.Get(entry, "Phase")!,
                (string)Acceptance.Get(entry, "Case")!,
                (string)Acceptance.Get(entry, "Action")!,
                (string)Acceptance.Get(entry, "Status")!))
            .ToList();

    private void ForEachRow(string hook)
    {
        for (var row = 0; row < this.rowSessions.Count; row++)
        {
            var before = this.CaseKeys().Count;
            Acceptance.Call(this.rowSessions[row], hook, row);
            this.CaseKeys().Should().HaveCount(hook == "BeforeEach" ? before + 1 : before - 1, "the {0} hook of row {1} ran", hook, row);
        }
    }

    /// <summary>
    /// Opens a real <c>SuiteSession</c> over in-memory suite text, with the opanet extension's actions and Bdd.Suite's
    /// own <c>EventWriter</c> as the step observer (0.8.1 sets <c>ActionRequest.Ref</c> only when one is attached). The
    /// started state is the scenario's <c>AcceptanceRun</c>, built here with no journal, instead of
    /// <c>OpaNetExtension.Start</c> reading <c>OPANET_ACCEPTANCE_JOURNAL</c> from the process, so an outer gate's
    /// journal never receives these cases.
    /// </summary>
    private object OpenSession(string suiteText)
    {
        var temp = new TempDirFixture();
        this.disposables.Add(temp);
        var observer = Acceptance.New("Bdd.Suite.Run.EventWriter", temp.Combine("events.jsonl"), (Func<string, string>)(text => text));
        this.disposables.Add((IDisposable)observer);

        this.run ??= Acceptance.New("OpaNet.Acceptance.Hosting.AcceptanceRun", RepoRoot, Path.Combine(RepoRoot, "packages"));
        var extension = Acceptance.New("OpaNet.Acceptance.OpaNetExtension");
        var extensions = Array.CreateInstance(Acceptance.Type("Bdd.Suite.Extensions.IExtension"), 1);
        extensions.SetValue(extension, 0);
        var composite = Acceptance.CallStatic("Bdd.Suite.Extensions.Composite", "Compose", extensions)!;
        var started = Acceptance.New(
            "Bdd.Suite.Extensions.StartedExtensions",
            new List<object> { this.run },
            new Dictionary<string, object>(StringComparer.Ordinal),
            new List<Func<string, string>> { text => text });
        this.trace = Acceptance.New("Bdd.Suite.Tracing.Trace");
        var runContext = Acceptance.CallStatic(
            "Bdd.Suite.Execution.RunContext",
            "ForRun",
            Acceptance.Init("Bdd.Suite.Execution.RunOptions", ("Observer", observer)),
            Acceptance.New("Bdd.Suite.Extensions.RunExtensions", composite, started),
            this.trace)!;
        Acceptance.Get(Acceptance.Get(Acceptance.Get(runContext, "Extensions")!, "Started")!, "State", 0).Should().BeSameAs(this.run);

        var suite = Acceptance.Get(Acceptance.CallStatic("Bdd.Suite.Model.SuiteDocument", "Load", suiteText)!, "Value")!;
        return Acceptance.CallStatic("Bdd.Suite.Execution.SuiteSession", "Open", $"in-memory/{Suite}.yml", suite, Acceptance.EmptySchema(), runContext)!;
    }

    /// <summary>Logs its name when disposed; with <paramref name="fault"/>, its disposal then faults with it.</summary>
    private sealed class FakeResource(string name, List<string> log, Exception? fault = null) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            lock (log)
            {
                log.Add(name);
            }

            return fault is null ? ValueTask.CompletedTask : ValueTask.FromException(fault);
        }
    }

    /// <summary>A <see cref="TempDirFixture"/> as a case resource: disposal logs its name and deletes the directory.</summary>
    private sealed class TempWorkspace(string name, TempDirFixture fixture, List<string> log) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            lock (log)
            {
                log.Add(name);
            }

            fixture.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// Late-bound access to the acceptance binding and the Bdd.Suite runtime, loaded once per test run from
    /// <c>OpaNet.Acceptance.MsTest</c>'s output folder (built by this project's build-order reference in the same
    /// configuration). Reflection exceptions are unwrapped so a handler's own exception surfaces unchanged.
    /// </summary>
    private static class Acceptance
    {
        private const string HostAssemblyName = "OpaNet.Acceptance.MsTest";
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

        public static object Init(string typeName, params (string Name, object? Value)[] properties)
        {
            var value = New(typeName);
            foreach (var (name, propertyValue) in properties)
            {
                Property(value.GetType(), name).SetValue(value, propertyValue);
            }

            return value;
        }

        public static object? Get(object target, string name, params object?[] index) =>
            index.Length == 0 ? Property(target.GetType(), name).GetValue(target) : Call(target, name, index);

        public static object? Constant(string typeName, string name) =>
            Type(typeName).GetField(name, BindingFlags.Public | BindingFlags.Static)?.GetValue(null)
            ?? throw new InvalidOperationException($"{typeName}.{name} is not a public constant.");

        public static object? Call(object target, string name, params object?[] args)
        {
            var property = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (args.Length == 0 && property is not null)
            {
                return property.GetValue(target);
            }

            var method = Resolve(target.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.Name == name), args, name);
            return Unwrap(() => method.Invoke(target, Complete(method, args)));
        }

        public static object? CallStatic(string typeName, string name, params object?[] args)
        {
            var method = Resolve(Type(typeName).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == name), args, $"{typeName}.{name}");
            return Unwrap(() => method.Invoke(null, Complete(method, args)));
        }

        /// <summary>Runs the opanet handler registered for <paramref name="action"/> (case.begin -> CaseBegin).</summary>
        public static object? Handler(string action, object request)
        {
            var method = action switch
            {
                "case.begin" => "CaseBegin",
                "case.end" => "CaseEnd",
                _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Stage 1.2 implements case.begin and case.end."),
            };
            ((IEnumerable<string>)Type("OpaNet.Acceptance.OpaNetActions").GetProperty("Implemented")!.GetValue(null)!)
                .Should().Contain(action);
            return CallStatic("OpaNet.Acceptance.OpaNetActions", method, request);
        }

        /// <summary>An <c>ActionRequest</c> as the runtime builds it for a hook step of the given case.</summary>
        public static object Request(string action, string suite, string caseName, int row, object state)
        {
            var phase = action == "case.end" ? "after-each" : "before-each";
            var stepRef = Init(
                "Bdd.Suite.Tracing.StepRef",
                ("Id", action == "case.end" ? "afterEach/0" : "beforeEach/0"),
                ("Phase", phase),
                ("Suite", suite),
                ("Case", caseName),
                ("ExamplesRow", row));
            return Init(
                "Bdd.Suite.Actions.ActionRequest",
                ("Step", New("Bdd.Suite.Model.OrderedMap")),
                ("Action", action),
                ("Ref", stepRef),
                ("State", state));
        }

        /// <summary>A schema with no catalog, as the binding's own <c>CaseLifecycleTests</c> opens its in-memory suite.</summary>
        public static object EmptySchema()
        {
            var schema = New("Bdd.Suite.Schema.SuiteSchema");
            foreach (var name in new[] { "Document", "Defs", "Actions", "ActionNames", "AssertOperators", "StepCommonKeys" })
            {
                var property = Property(schema.GetType(), name);
                var constructor = property.PropertyType.GetConstructors().First(c => c.GetParameters().All(p => p.HasDefaultValue));
                property.SetValue(schema, constructor.Invoke(Complete(constructor, [])));
            }

            return schema;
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
            var configuration = typeof(PerCaseLifecycleActionsSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
                ?? throw new InvalidOperationException("The test assembly records no build configuration.");
            var targetFramework = new DirectoryInfo(AppContext.BaseDirectory).Name;
            var path = Path.Combine(RepoRoot, "tests", "bdd", "bindings", "dotnet", HostAssemblyName, "bin", configuration, targetFramework, $"{HostAssemblyName}.dll");
            File.Exists(path).Should().BeTrue("{0} is built in {1} before the E2E tests run", HostAssemblyName, configuration);
            var context = new BindingLoadContext(path);
            return [context.LoadFromAssemblyName(new AssemblyName("OpaNet.Acceptance")), context.LoadFromAssemblyName(new AssemblyName("Bdd.Suite"))];
        }

        /// <summary>Resolves the binding's dependencies (Bdd.Suite, YamlDotNet 16, JsonSchema.Net 7) from the host's deps.json.</summary>
        private sealed class BindingLoadContext(string mainAssemblyPath) : AssemblyLoadContext("OpaNet.Acceptance.Lifecycle")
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
