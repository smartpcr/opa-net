// -----------------------------------------------------------------------
// <copyright file="CaseLifecycleTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bdd.Suite.Actions;
using Bdd.Suite.Execution;
using Bdd.Suite.Extensions;
using Bdd.Suite.Model;
using Bdd.Suite.Schema;
using Bdd.Suite.Tracing;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Hosting;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 1.2: the per-case lifecycle (<c>case.begin</c> / <c>case.end</c>), its resource stack, the examples-row case
/// keys, the executed-test journal, and a run through the runtime's <see cref="SuiteSession"/> proving
/// <c>afterEach</c> cleans up after a failed step (A-3).
/// </summary>
[TestClass]
public sealed class CaseLifecycleTests
{
    private const string Suite = "lifecycle";

    [TestMethod]
    public void CaseEnd_DisposesResourcesInReverseOrder()
    {
        var run = NewRun();
        var request = Request("case.end", Ref("only"), run);
        var context = run.Begin(CaseKey.From(request));
        var log = new List<string>();
        foreach (var name in new[] { "A", "B", "C" })
        {
            context.Resources.Push(name, new FakeResource(name, log));
        }

        var capture = (OrderedMap)OpaNetActions.CaseEnd(request)!;

        log.Should().Equal("C", "B", "A");
        capture.Value("disposed").Should().Be(3L);
        ((List<object?>)capture.Value("leaks")!).Should().BeEmpty();
        run.Cases.Should().BeEmpty();
    }

    [TestMethod]
    public void CaseEnd_FailsAndNamesEveryLeak_AfterDisposingTheRest()
    {
        var run = NewRun();
        var request = Request("case.end", Ref("leaky"), run);
        var context = run.Begin(CaseKey.From(request));
        var log = new List<string>();
        context.Resources.Push("A", new FakeResource("A", log));
        context.Resources.Push("server background", new FakeResource("server background", log), stillRunning: () => true);
        context.Resources.Push("broken", new FakeResource("broken", log, fail: true));

        var act = () => OpaNetActions.CaseEnd(request);

        var failure = act.Should().Throw<ActionException>().Which;
        failure.Reason.Should().Be("action");
        failure.Message.Should().Contain("2 resource(s) leaked")
            .And.Contain("server background (still running after disposal)")
            .And.Contain("broken (InvalidOperationException: broken refused to stop)");
        var capture = failure.Detail.Should().BeOfType<OrderedMap>().Subject;
        capture.Value("disposed").Should().Be(1L);
        ((List<object?>)capture.Value("leaks")!).Should().Equal("broken", "server background");
        log.Should().Equal("broken", "server background", "A");
        run.Cases.Should().BeEmpty("a failed case.end still ends the case");
    }

    [TestMethod]
    public async Task ResourceStack_ReportsAResourceThatOverrunsItsStopBudget()
    {
        var stack = new ResourceStack(TimeProvider.System);
        var never = new TaskCompletionSource();
        stack.Push("hung", new DelegateResource(() => new ValueTask(never.Task)), stopBudget: TimeSpan.FromMilliseconds(50));

        var result = await stack.DisposeAllAsync();

        result.Disposed.Should().Be(0);
        result.Leaks.Should().ContainSingle().Which.Should().Be(new ResourceLeak("hung", "did not stop within its 0.05s budget"));
        stack.Count.Should().Be(0);
    }

    [TestMethod]
    public async Task ResourceStack_ReportsATimeoutTheResourceThrowsItself_NotAsAMissedBudget()
    {
        var stack = new ResourceStack(TimeProvider.System);
        stack.Push(
            "process",
            new DelegateResource(() => ValueTask.FromException(new TimeoutException("process wait timed out"))),
            stopBudget: TimeSpan.FromSeconds(30));

        var result = await stack.DisposeAllAsync();

        result.Disposed.Should().Be(0);
        result.Leaks.Should().ContainSingle().Which.Should().Be(new ResourceLeak("process", "TimeoutException: process wait timed out"));
    }

    [TestMethod]
    public async Task ResourceStack_RefusesARegistrationAfterCleanup()
    {
        var stack = new ResourceStack(TimeProvider.System);
        var log = new List<string>();
        stack.Push("A", new FakeResource("A", log));
        (await stack.DisposeAllAsync()).Should().BeEquivalentTo(new ResourceDisposal(1, []));

        await using var late = new MemoryStream();
        var act = () => stack.Push("late", late);

        act.Should().Throw<InvalidOperationException>().WithMessage("resource 'late' was registered after the case's cleanup began*caller still owns it");
        stack.IsClosed.Should().BeTrue();
        stack.Count.Should().Be(0, "the stack never takes a late resource it would not dispose");
        (await stack.DisposeAllAsync()).Should().BeEquivalentTo(new ResourceDisposal(0, []), "only the first cleanup disposes");
        late.CanWrite.Should().BeTrue("the refused resource stays with its caller");
        log.Should().Equal("A");
    }

    [TestMethod]
    public void CaseEnd_FailsWhenAResourceIsRegisteredWhileCleanupRuns()
    {
        var run = NewRun();
        var request = Request("case.end", Ref("racing"), run);
        var context = run.Begin(CaseKey.From(request));
        var log = new List<string>();
        Exception? refusal = null;
        var lateDisposed = false;
        context.Resources.Push("A", new FakeResource("A", log));
        context.Resources.Push("spawner", new DelegateResource(() =>
        {
            // Deterministic interleaving: a registration lands while case.end is disposing the case.
            log.Add("spawner");
            try
            {
                context.Resources.Push("late child", new DelegateResource(() =>
                {
                    lateDisposed = true;
                    return ValueTask.CompletedTask;
                }));
            }
            catch (InvalidOperationException exception)
            {
                refusal = exception;
            }

            return ValueTask.CompletedTask;
        }));

        var act = () => OpaNetActions.CaseEnd(request);

        var failure = act.Should().Throw<ActionException>().Which;
        failure.Message.Should().Contain("1 resource(s) leaked").And.Contain($"late child ({ResourceStack.RegisteredAfterCleanupReason})");
        var capture = failure.Detail.Should().BeOfType<OrderedMap>().Subject;
        capture.Value("disposed").Should().Be(2L);
        ((List<object?>)capture.Value("leaks")!).Should().Equal("late child");
        refusal.Should().BeOfType<InvalidOperationException>("the late registration was refused, not silently accepted");
        lateDisposed.Should().BeFalse("the case never took the late resource");
        context.Resources.Count.Should().Be(0);
        log.Should().Equal("spawner", "A");
        run.Cases.Should().BeEmpty();
    }

    [TestMethod]
    public void ExamplesRows_GetSeparateCaseContexts()
    {
        var run = NewRun();
        var keys = new List<string>();
        for (var row = 0; row < 3; row++)
        {
            var begun = (OrderedMap)OpaNetActions.CaseBegin(Request("case.begin", Ref($"outline [n={row}]", row), run))!;
            keys.Add((string)begun.Value("case")!);
        }

        run.Cases.Keys.Should().BeEquivalentTo(new[]
        {
            new CaseKey(Suite, "outline [n=0]", 0),
            new CaseKey(Suite, "outline [n=1]", 1),
            new CaseKey(Suite, "outline [n=2]", 2),
        });
        keys.Should().Equal($"{Suite}/outline [n=0]#0", $"{Suite}/outline [n=1]#1", $"{Suite}/outline [n=2]#2");

        var again = () => OpaNetActions.CaseBegin(Request("case.begin", Ref("outline [n=1]", 1), run));
        again.Should().Throw<ActionException>().WithMessage($"case.begin: case {Suite}/outline [n=1]#1 has already begun*");
        run.Cases.Should().HaveCount(3);
    }

    [TestMethod]
    public void CaseKey_KeepsBracketedNamesDistinct_AsTheRuntimeExpandsThem()
    {
        const string Outlines = """
            suite: lifecycle
            tests:
              - name: assumption [part]
                examples:
                  - n: 0
              - name: assumption
                examples:
                  - n: 0
              - name: value
                examples:
                  - v: "a] [b"
                  - v: a
              - name: value [v=a]
              - name: plain [not an outline]
            """;
        var suite = SuiteDocument.Load(Outlines).Value.Should().BeOfType<OrderedMap>().Subject;
        var cases = SuiteExpansion.Cases(suite)
            .Select(held => (Name: held.Text("name"), Row: held.Value("__examplesRow") is long row ? (int)row : CaseKey.NoExamplesRow))
            .ToList();
        var run = NewRun();

        foreach (var (name, row) in cases)
        {
            OpaNetActions.CaseBegin(Request("case.begin", Ref(name, row), run));
        }

        run.Cases.Keys.Should().BeEquivalentTo(new[]
        {
            new CaseKey(Suite, "assumption [part] [n=0]", 0),
            new CaseKey(Suite, "assumption [n=0]", 0),
            new CaseKey(Suite, "value [v=a] [b]", 0),
            new CaseKey(Suite, "value [v=a]", 1),
            new CaseKey(Suite, "value [v=a]", CaseKey.NoExamplesRow),
            new CaseKey(Suite, "plain [not an outline]", CaseKey.NoExamplesRow),
        });
        foreach (var (name, row) in cases)
        {
            CaseKey.From(Ref(name, row)).Case.Should().Be(name, "the runtime's case name is kept verbatim");
        }
    }

    [TestMethod]
    public void CaseEnd_WithoutCaseBegin_FailsWithNoActiveCase()
    {
        var run = NewRun();

        var act = () => OpaNetActions.CaseEnd(Request("case.end", Ref("never-begun"), run));

        act.Should().Throw<ActionException>().WithMessage($"case.end: no active case: no case.begin for {Suite}/never-begun");
    }

    [TestMethod]
    public void CaseBegin_WithoutAStepReference_FailsAndSaysWhy()
    {
        var run = NewRun();

        var act = () => OpaNetActions.CaseBegin(Request("case.begin", stepRef: null, run));

        act.Should().Throw<ActionException>().WithMessage("case.begin: the runtime gave this step no ActionRequest.Ref*");
        run.Cases.Should().BeEmpty();
    }

    [TestMethod]
    public void CaseBegin_RefusesAStateThatIsNotTheRun()
    {
        var act = () => OpaNetActions.CaseBegin(Request("case.begin", Ref("x"), state: "something else"));

        act.Should().Throw<ActionException>().WithMessage("case.begin: ActionRequest.State is String, not the AcceptanceRun*");
    }

    [TestMethod]
    public void Journal_RecordsOneLinePerCaseBegin()
    {
        using var temp = new TempDirFixture();
        var path = temp.Combine(Path.Combine("journal", "acceptance-executed.jsonl"));
        var previous = Environment.GetEnvironmentVariable(ExecutionJournal.Variable);
        Environment.SetEnvironmentVariable(ExecutionJournal.Variable, path);
        try
        {
            var run = new OpaNetExtension().Start(new Dictionary<string, string>(StringComparer.Ordinal)).State
                .Should().BeOfType<AcceptanceRun>().Subject;
            run.Journal!.Path.Should().Be(Path.GetFullPath(path));

            Parallel.Invoke(
                () => OpaNetActions.CaseBegin(Request("case.begin", Ref("first"), run)),
                () => OpaNetActions.CaseBegin(Request("case.begin", Ref("outline [n=2]", 2), run)));

            var entries = File.ReadAllLines(path)
                .Select(line => JsonNode.Parse(line)!.AsObject())
                .Select(entry => $"{entry["suite"]}|{entry["case"]}|{entry["row"]?.ToJsonString() ?? "null"}")
                .ToList();
            entries.Should().BeEquivalentTo($"{Suite}|first|null", $"{Suite}|outline [n=2]|2");
        }
        finally
        {
            Environment.SetEnvironmentVariable(ExecutionJournal.Variable, previous);
        }
    }

    [TestMethod]
    public void Start_ReturnsTheRunWithTheRepositoryAndPackagesFolders()
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal) { [OpaNetExtension.PackagesDirOption] = "artifacts/pkgs" };

        var run = new OpaNetExtension().Start(options).State.Should().BeOfType<AcceptanceRun>().Subject;

        File.Exists(Path.Combine(run.RepoRoot, AcceptanceRun.RootMarker)).Should().BeTrue();
        run.PackagesDir.Should().Be(Path.GetFullPath(Path.Combine(run.RepoRoot, "artifacts", "pkgs")));
        run.Cases.Should().BeEmpty();

        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [AcceptanceRun.FsRootVariable] = Path.Combine("artifacts", "e2e-fs"),
            [ExecutionJournal.Variable] = Path.Combine("TestResults", "acceptance-executed.jsonl"),
            [AcceptanceRun.DesignerHostDirVariable] = Path.Combine("artifacts", "host-out"),
        };

        var relative = AcceptanceRun.Start(options, name => environment.GetValueOrDefault(name), AppContext.BaseDirectory);

        relative.RepoRoot.Should().Be(run.RepoRoot);
        relative.FsRoot.Should().Be(Path.GetFullPath(Path.Combine(run.RepoRoot, "artifacts", "e2e-fs")), "a relative sandbox root is rooted at the repository, not bin");
        relative.Journal!.Path.Should().Be(Path.GetFullPath(Path.Combine(run.RepoRoot, "TestResults", "acceptance-executed.jsonl")), "a relative journal is rooted at the repository, not bin");
        relative.DesignerHostDir.Should().Be(Path.GetFullPath(Path.Combine(run.RepoRoot, "artifacts", "host-out")), "a relative published-host folder is rooted at the repository, not bin");
        AcceptanceRun.Start(options, _ => null, AppContext.BaseDirectory).DesignerHostDir
            .Should().Be(Path.GetFullPath(Path.Combine(run.RepoRoot, "artifacts", "designer-host")), "without the variable the host is where the documented publish writes it");
    }

    [TestMethod]
    public async Task Workspace_RetriesALockedDelete_ThenGivesUpNamingThePath()
    {
        var calls = 0;
        var flaky = new WorkspaceResource("ws-flaky", TimeProvider.System, maxAttempts: 5, retryDelay: TimeSpan.FromMilliseconds(1), delete: _ =>
        {
            if (++calls < 3)
            {
                throw new IOException("locked");
            }
        });

        await flaky.DisposeAsync();

        flaky.Attempts.Should().Be(3);

        var locked = new WorkspaceResource("ws-locked", TimeProvider.System, maxAttempts: 3, retryDelay: TimeSpan.FromMilliseconds(1), delete: _ =>
            throw new UnauthorizedAccessException("denied"));

        var act = async () => await locked.DisposeAsync();

        await act.Should().ThrowAsync<IOException>().WithMessage("could not delete workspace ws-locked after 3 attempt(s): denied");
        locked.Attempts.Should().Be(3);
    }

    [TestMethod]
    public async Task Workspace_DeletesReadOnlyEntries_OnTheFirstAttempt()
    {
        using var temp = new TempDirFixture();
        var workspace = temp.Combine("ro-workspace");
        var nested = Path.Combine(workspace, "bundle");
        Directory.CreateDirectory(nested);
        var topFile = Path.Combine(workspace, "policy.rego");
        var nestedFile = Path.Combine(nested, "data.json");
        File.WriteAllText(topFile, "package p\n");
        File.WriteAllText(nestedFile, "{}");
        File.SetAttributes(topFile, FileAttributes.ReadOnly);
        File.SetAttributes(nestedFile, FileAttributes.ReadOnly | FileAttributes.Hidden);
        new DirectoryInfo(nested).Attributes |= FileAttributes.ReadOnly;

        var resource = new WorkspaceResource(workspace, TimeProvider.System, maxAttempts: 1);

        await resource.DisposeAsync();

        Directory.Exists(workspace).Should().BeFalse("read-only entries are cleared before the recursive delete");
        resource.Attempts.Should().Be(1);
    }

    [TestMethod]
    public void CleanupStillRuns_AfterAFailingStep()
    {
        using var temp = new TempDirFixture();
        var workspace = temp.Combine("case-workspace");
        var probe = new ProbeExtension(workspace);
        var observer = new RecordingObserver();

        // The in-process run must not journal into an outer gate's OPANET_ACCEPTANCE_JOURNAL (verify-acceptance-run.ps1).
        var previousJournal = Environment.GetEnvironmentVariable(ExecutionJournal.Variable);
        Environment.SetEnvironmentVariable(ExecutionJournal.Variable, null);
        RunContext context;
        try
        {
            context = RunContext.Create(new RunOptions { Observer = observer }, Composite.Compose(new OpaNetExtension(), probe));
        }
        finally
        {
            Environment.SetEnvironmentVariable(ExecutionJournal.Variable, previousJournal);
        }

        var run = context.Extensions.Started.State(0).Should().BeOfType<AcceptanceRun>().Subject;
        run.Journal.Should().BeNull();
        probe.Run = run;
        var suite = SuiteDocument.Load(FailingSuite).Value.Should().BeOfType<OrderedMap>().Subject;
        var session = SuiteSession.Open("in-memory/lifecycle.yml", suite, EmptySchema(), context);

        session.BeforeEach(0);
        session.RunCase(0);
        var result = session.AfterEach(0);
        session.Teardown();

        result.Status.Should().Be("failed");
        result.AfterEachFailed.Should().BeFalse();
        result.Message.Should().Contain("deliberate failure");
        observer.Finished.Should().Contain(step => step.Step.Action == "case.end" && step.Status == "passed");
        observer.Finished.Should().NotContain(step => step.Step.Action == "core.noop", "the step after the failure is not run");
        run.Cases.Should().BeEmpty();
        Directory.Exists(workspace).Should().BeFalse("case.end deleted the workspace the case registered");
    }

    private const string FailingSuite = """
        suite: lifecycle
        beforeEach:
          - action: case.begin
        afterEach:
          - action: case.end
        tests:
          - name: fails-midway
            steps:
              - action: probe.workspace
              - action: core.fail
                message: deliberate failure
              - action: core.noop
        """;

    private static SuiteSchema EmptySchema() => new()
    {
        Document = new JsonObject(),
        Defs = new JsonObject(),
        Actions = new Dictionary<string, CatalogAction>(StringComparer.Ordinal),
        ActionNames = [],
        AssertOperators = [],
        StepCommonKeys = [],
    };

    private static AcceptanceRun NewRun() =>
        new(AppContext.BaseDirectory, Path.Combine(AppContext.BaseDirectory, "packages"));

    private static StepRef Ref(string caseName, int row = CaseKey.NoExamplesRow) => new()
    {
        Id = "beforeEach/0",
        Phase = "before-each",
        Suite = Suite,
        Case = caseName,
        ExamplesRow = row,
    };

    private static ActionRequest Request(string action, StepRef? stepRef, object? state) => new()
    {
        Step = new OrderedMap(),
        Action = action,
        Ref = stepRef,
        State = state,
    };

    private sealed class FakeResource(string name, List<string> log, bool fail = false) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            lock (log)
            {
                log.Add(name);
            }

            return fail ? ValueTask.FromException(new InvalidOperationException($"{name} refused to stop")) : ValueTask.CompletedTask;
        }
    }

    private sealed class DelegateResource(Func<ValueTask> dispose) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => dispose();
    }

    /// <summary>Registers a workspace on the current case, as a fixture action would.</summary>
    private sealed class ProbeExtension(string workspace) : IExtension
    {
        public AcceptanceRun? Run { get; set; }

        public string Name => "probe";

        public IReadOnlyList<ActionRegistration> Actions =>
        [
            new ActionRegistration("probe.workspace", request =>
            {
                Directory.CreateDirectory(workspace);
                File.WriteAllText(Path.Combine(workspace, "policy.rego"), "package p\n");
                this.Run!.For(request).AddWorkspace(workspace);
                return null;
            }),
        ];
    }

    private sealed class RecordingObserver : IRunObserver, IStepObserver
    {
        public ConcurrentQueue<StepResult> Finished { get; } = new();

        public void CaseStarted(string suite, string caseName)
        {
        }

        public void CaseFinished(string suite, CaseResult result)
        {
        }

        public void Entry(TraceEntry entry)
        {
        }

        public void StepStarted(StepRef step, DateTimeOffset at)
        {
        }

        public void StepFinished(StepResult result) => this.Finished.Enqueue(result);

        public void Note(StepRef step, string text, DateTimeOffset at)
        {
        }
    }
}
