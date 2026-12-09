// -----------------------------------------------------------------------
// <copyright file="GeneratedRunCaseIdentityTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using Bdd.Suite.Actions;
using Bdd.Suite.Execution;
using Bdd.Suite.Extensions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.MsTest;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 2.5 (D-18): a generated MSTest run, driven through <see cref="ObservedSuiteRun"/> with the calls the generated
/// code makes (<c>Start</c>, <c>Open</c>, <c>Setup</c>, <c>BeforeEach</c>, <c>Run</c>, <c>AfterEach</c>,
/// <c>Teardown</c>, <c>Stop</c>), gives <c>case.begin</c> the <see cref="CaseKey"/> of each expanded test from
/// <see cref="ActionRequest.Ref"/> (AD-5), and a step without <c>Ref</c> still fails naming D-18.
/// </summary>
[TestClass]
public sealed class GeneratedRunCaseIdentityTests
{
    private const string SuiteName = "generated-identity";

    // One plain case and one case with two examples rows: three generated test methods. Only catalog actions, so the
    // suite lints clean against tests/bdd/schema exactly as a committed suite does.
    private const string FixtureSuite = """
        suite: generated-identity
        beforeEach:
          - action: case.begin
        afterEach:
          - action: case.end
        tests:
          - name: plain
            steps:
              - action: core.noop
          - name: outline
            examples:
              - n: 1
              - n: 2
            steps:
              - action: core.noop
        """;

    private static readonly (string Method, string Case)[] Methods =
    [
        ("Plain", "plain"),
        ("OutlineN1", "outline [n=1]"),
        ("OutlineN2", "outline [n=2]"),
    ];

    [TestMethod]
    public void EveryGeneratedCase_GetsItsOwnKey_AndItsJournalLineBeforeCaseBeginReturns()
    {
        using var temp = new TempDirFixture();
        var suitePath = temp.Combine("generated-identity.yml");
        File.WriteAllText(suitePath, FixtureSuite);
        var journalPath = temp.Combine(Path.Combine("journal", "acceptance-executed.jsonl"));
        var tracePath = temp.Combine(Path.Combine("trace", "run.json"));
        var opanet = new RecordingOpaNetExtension(journalPath);
        var settings = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["BDD_SUITE_TAGS"] = string.Empty,
            ["BDD_SUITE_DRY_RUN"] = string.Empty,
            ["BDD_SUITE_TRACE_FILE"] = tracePath,
        };

        var results = new List<CaseResult>();
        AcceptanceRun run;
        using (new EnvironmentScope(ExecutionJournal.Variable, journalPath))
        {
            ObservedSuiteRun.Start(name => settings.GetValueOrDefault(name), opanet);
        }

        try
        {
            ObservedSuiteRun.Context.Options.Observer.Should().BeOfType<CaseIdentityObserver>();
            run = ObservedSuiteRun.Context.Extensions.Started.State(0).Should().BeOfType<AcceptanceRun>().Subject;

            var suite = ObservedSuiteRun.Open(suitePath, SchemaRoot(), guarded: false, Methods);
            suite.Setup();
            foreach (var (method, caseName) in Methods)
            {
                suite.BeforeEach(method);
                results.Add(suite.Run(caseName));
                results.Add(suite.AfterEach(method));
            }

            suite.Teardown().Failed.Should().BeFalse();
            File.Exists(tracePath).Should().BeFalse("the trace is written once, at Stop");
        }
        finally
        {
            ObservedSuiteRun.Stop();
        }

        File.Exists(tracePath).Should().BeTrue("Stop writes the run's trace");
        results.Should().OnlyContain(result => result.Status == "passed", string.Join("; ", results.Select(result => result.Message)));

        var expected = new[]
        {
            new CaseKey(SuiteName, "plain", CaseKey.NoExamplesRow),
            new CaseKey(SuiteName, "outline [n=1]", 0),
            new CaseKey(SuiteName, "outline [n=2]", 1),
        };
        opanet.Begun.Select(begun => begun.Key).Should().Equal(expected, "each generated test begins its own case, each examples row with its own row");
        opanet.Begun.Select(begun => begun.Returned).Should().Equal(expected.Select(key => key.ToString()), "case.begin returns the key it began");
        foreach (var begun in opanet.Begun)
        {
            begun.JournalOnReturn.Should().Equal(
                expected.TakeWhile(key => key != begun.Key).Append(begun.Key).Select(Line),
                "the journal line of {0} is written before case.begin returns",
                begun.Key);
        }

        File.ReadAllLines(journalPath).Should().Equal(expected.Select(Line));
        run.Cases.Should().BeEmpty("every case.begin had its case.end");
    }

    [TestMethod]
    public void Start_TakesARunSettingOverTheEnvironment()
    {
        const string Variable = "BDD_SUITE_OPTION_PACKAGES_DIR";
        using var environment = new EnvironmentScope(Variable, "from-environment");

        var fromSettings = StartAndReadPackagesDir(name => name == Variable ? "from-settings" : null);
        var fromEnvironment = StartAndReadPackagesDir(_ => null);

        Path.GetFileName(fromSettings).Should().Be("from-settings", "a run setting wins over the environment, as in BddSuiteRun");
        Path.GetFileName(fromEnvironment).Should().Be("from-environment", "the environment is read when no run setting is set");
    }

    [TestMethod]
    public void CaseBegin_WithoutRef_FailsNamingD18_AndWritesNoJournalLine()
    {
        using var temp = new TempDirFixture();
        var journal = new ExecutionJournal(temp.Combine("acceptance-executed.jsonl"));
        var run = new AcceptanceRun(AppContext.BaseDirectory, Path.Combine(AppContext.BaseDirectory, "packages"), journal: journal);
        var request = new ActionRequest { Step = new OrderedMap(), Action = "case.begin", Ref = null, State = run };

        var act = () => OpaNetActions.CaseBegin(request);

        act.Should().Throw<ActionException>()
            .Where(exception => exception.Reason == ActionException.Failed(string.Empty).Reason, "case.begin fails with ActionException.Failed")
            .WithMessage("case.begin: the runtime gave this step no ActionRequest.Ref*D-18*ObservedSuiteRun*");
        File.Exists(journal.Path).Should().BeFalse("no case began, so no journal line is written");
        run.Cases.Should().BeEmpty();
    }

    private static string StartAndReadPackagesDir(Func<string, string?> settings)
    {
        using var journal = new EnvironmentScope(ExecutionJournal.Variable, null);
        ObservedSuiteRun.Start(settings, new OpaNetExtension());
        try
        {
            return ObservedSuiteRun.Context.Extensions.Started.State(0).Should().BeOfType<AcceptanceRun>().Subject.PackagesDir;
        }
        finally
        {
            ObservedSuiteRun.Stop();
        }
    }

    private static string Line(CaseKey key) => ExecutionJournal.Line(key);

    private static string SchemaRoot() =>
        Path.Combine(AcceptanceRun.FindRepositoryRoot(AppContext.BaseDirectory), "tests", "bdd", "schema");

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

    /// <summary>
    /// <see cref="OpaNetExtension"/> with its <c>case.begin</c> handler wrapped: as the handler returns, it records the
    /// key of the step's case, the key <c>case.begin</c> returned, and the journal as it stood at that moment.
    /// </summary>
    private sealed class RecordingOpaNetExtension(string journalPath) : IExtension
    {
        private readonly IExtension inner = new OpaNetExtension();

        public List<(CaseKey Key, string? Returned, string[] JournalOnReturn)> Begun { get; } = [];

        public string Name => this.inner.Name;

        public IReadOnlyList<ActionRegistration> Actions => this.inner.Actions
            .Select(action => action.Name == "case.begin" ? action with { Handler = request => this.Record(action.Handler, request) } : action)
            .ToList();

        public IReadOnlyList<string> ContextKeys => this.inner.ContextKeys;

        public IReadOnlyList<ExtensionOption> Options => this.inner.Options;

        public ExtensionRules Rules => this.inner.Rules;

        public string? EnvPrefix => this.inner.EnvPrefix;

        public RunState Start(IReadOnlyDictionary<string, string> options) => this.inner.Start(options);

        private object? Record(Func<ActionRequest, object?> handler, ActionRequest request)
        {
            var returned = handler(request);
            var journal = File.Exists(journalPath) ? File.ReadAllLines(journalPath) : [];
            lock (this.Begun)
            {
                this.Begun.Add((CaseKey.From(request), (returned as OrderedMap)?.Text("case"), journal));
            }

            return returned;
        }
    }
}
