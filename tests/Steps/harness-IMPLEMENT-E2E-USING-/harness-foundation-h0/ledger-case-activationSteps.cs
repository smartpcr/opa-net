// -----------------------------------------------------------------------
// <copyright file="ledger-case-activationSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.harness_foundation_h0;

using System.Collections;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>ledger-case-activation.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase "Harness
/// Foundation H0", Stage 1.8 Ledger Case Activation). The built <c>OpaNet.Acceptance</c> binding is loaded from
/// <c>OpaNet.Acceptance.MsTest</c>'s output folder in a separate <see cref="AssemblyLoadContext"/> (this project keeps
/// its YamlDotNet and JsonSchema.Net ranges out of its graph, NU1608) and driven through <see cref="Acceptance"/>: the
/// real <c>LedgerRules.Activate</c>, <c>StageLedger.WithClosed</c> and <c>LedgerCommand.Run</c> behind
/// <c>suiterun ledger apply --activate</c>. Only BCL types cross the context boundary. Expected texts are built by
/// plain string surgery on the inputs, never by calling the code under test.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class LedgerCaseActivationSteps
{
    private const string FeatureTitle = "harness_foundation_h0_ledger_case_activation";

    private const string Pending = "pending";
    private const string Active = "active";

    /// <summary>The in-memory suite of the Activate scenarios (CRLF applied in <see cref="ActivationSuite"/>).</summary>
    private const string ActivationSuiteText = """
        # leading comment, kept
        suite: sample   # suite comment
        beforeEach:
          - action: case.begin
        tests:
          - name: sto-001-first # trailing comment
            tags: [STO-001, p0, E2E-P1-01, local-fs, gate, existing,
              cover, pending, stage-h1]   # wrapped flow sequence
            steps:
              - action: engine.build
          - name: sto-002-second
            tags: [STO-002, p1, in-process, gate, new, cover, pending, stage-h1]
            steps:
              - action: engine.eval

          # a comment between cases
          - name: sto-003-third
            tags: [STO-003, p1, golden, gate, new, cover, pending, stage-h2] # other stage
            steps:
              - action: conformance.run
          - name: sto-004-fourth
            tags: [STO-004, p2, in-process, gate, existing, out, pending]
            steps:
              - action: engine.eval
        """;

    /// <summary>The stage ledger of the minimal repository; the in-memory WithClosed scenario uses it with CRLF.</summary>
    private const string RepoStages = """
        # synthetic ledger
        stages:
          - id: stage-h0
            kind: harness
            status: closed
            closedIn: pr-1
            needs: []
            owes: 0
            provides: [core.*, wait, case.begin, case.end]
          - id: stage-h1
            kind: harness
            status: open    # flipped by apply --activate
            closedIn: null  # set by apply --activate
            needs: [stage-h0]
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
            needs: [stage-h1]
            owes: 1
            provides: [host.start]

        """;

    private const string RepoSuiteA = """
        # first suite
        suite: a
        tests:
          - name: sto-001-first
            tags: [STO-001, p0, in-process, gate, existing, cover, pending, stage-h1]
            steps:
              - action: engine.eval
          - name: sto-002-second
            tags: [STO-002, p1, in-process, gate, existing,
              cover, pending, stage-h1]   # wrapped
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

        """;

    private static readonly string StagesKey = Path.Combine("tests", "bdd", "stages.yaml");
    private static readonly string SuitesKey = Path.Combine("tests", "bdd", "suites");

    private readonly List<IDisposable> disposables = [];

    // In-process state: the input text, its parsed form and the text the code under test returned.
    private string? input;
    private object? parsed;
    private string? output;
    private List<string> activationErrors = [];

    // Command state.
    private TempDirFixture? repo;
    private Dictionary<string, string> originalTexts = [];
    private Dictionary<string, string> createdHashes = [];
    private Dictionary<string, string> recordedHashes = [];
    private HashSet<string>? implemented;
    private string? lastCommand;
    private int exit;
    private string commandOutput = string.Empty;
    private string commandError = string.Empty;

    private static string RepoRoot { get; } = FindRepoRoot();

    private static string ActivationSuite => Crlf(ActivationSuiteText) + "\r\n";

    [AfterScenario]
    public void DisposeScenarioResources()
    {
        foreach (var disposable in Enumerable.Reverse(this.disposables))
        {
            disposable.Dispose();
        }

        this.disposables.Clear();
    }

    // ---------------- Activation flips only the stage's switch tags / is idempotent ----------------

    [Given("the in-memory activation suite with CRLF line ends, comments and a wrapped tags flow sequence:")]
    public void GivenTheInMemoryActivationSuite(Table cases)
    {
        this.input = ActivationSuite;
        HasBareLf(this.input).Should().BeFalse();
        this.input.Should().Contain("# a comment between cases").And.Contain("existing,\r\n      cover, pending, stage-h1]", "sto-001-first's tags are a wrapped flow sequence");
        this.parsed = ParseSuite("sample", this.input);

        Cases(this.parsed).Select(c => (Name(c), Tags(c, "Vote") as string, StagesOf(c).SingleOrDefault() ?? string.Empty, string.Join(",", Strings(Tags(c, "Switches")))))
            .Should().Equal(cases.Rows.Select(r => (r["case"], (string?)r["vote"], r["stage"], r["switch"])));
    }

    [Given("the output of {string} for {string} over the in-memory activation suite")]
    public void GivenTheOutputOfActivate(string method, string stage)
    {
        method.Should().Be("LedgerRules.Activate");
        var source = ActivationSuite;
        var errors = new List<string>();
        var activated = Activate(ParseSuite("sample", source), stage, errors);
        errors.Should().BeEmpty();
        activated.Should().NotBe(source, "the first run switches on the stage's pending cases");

        this.input = activated;
        this.parsed = ParseSuite("sample", activated);
    }

    [When("{string} runs over the suite for {string}")]
    [When("{string} runs over that output for {string}")]
    public void WhenActivateRuns(string method, string stage)
    {
        method.Should().Be("LedgerRules.Activate");
        this.activationErrors = [];
        this.output = Activate(this.parsed!, stage, this.activationErrors);
    }

    [Then("the activation reports no errors")]
    public void ThenTheActivationReportsNoErrors()
    {
        this.activationErrors.Should().BeEmpty();
    }

    [Then("the switch tags of the cases now read {string}")]
    public void ThenTheSwitchTagsRead(string switches)
    {
        Cases(ParseSuite("sample", this.output!)).Select(c => Strings(Tags(c, "Switches")).Should().ContainSingle().Subject)
            .Should().Equal(SplitList(switches));
    }

    [Then("the output differs from the input only inside the tags spans of {string}, where {string} became {string}")]
    public void ThenTheOutputDiffersOnlyInsideTheSpans(string names, string from, string to)
    {
        var spans = SplitList(names).Select(n => Span(Cases(this.parsed!).Single(c => Name(c) == n))).OrderBy(s => s.Start).ToList();
        var expected = new StringBuilder();
        var at = 0;
        foreach (var (start, end) in spans)
        {
            var span = this.input![start..end];
            Regex.Count(span, $@"\b{Regex.Escape(from)}\b").Should().Be(1, "the span {0} holds one switch tag", span);
            expected.Append(this.input, at, start - at).Append(Regex.Replace(span, $@"\b{Regex.Escape(from)}\b", to));
            at = end;
        }

        expected.Append(this.input, at, this.input!.Length - at);
        this.output.Should().Be(expected.ToString(), "only the switch tags of {0} change; every other byte is kept", names);
    }

    [Then("the output keeps every CRLF line end and has no bare LF")]
    public void ThenTheOutputKeepsEveryCrlf()
    {
        Regex.Count(this.output!, "\r\n").Should().Be(Regex.Count(this.input!, "\r\n"));
        HasBareLf(this.output!).Should().BeFalse();
    }

    [Then("the text is byte-equal to its input")]
    public void ThenTheTextIsByteEqual()
    {
        Encoding.UTF8.GetBytes(this.output!).Should().Equal(Encoding.UTF8.GetBytes(this.input!));
    }

    // ---------------- Closing writes only the stage entry ----------------

    [Given("an in-memory stages.yaml with CRLF line ends where {string} is {string} with closedIn {string}")]
    public void GivenAnInMemoryStagesYaml(string stage, string status, string closedIn)
    {
        this.input = Crlf(RepoStages);
        HasBareLf(this.input).Should().BeFalse();

        // The fixture is checked as YAML text: the entry holds the plain scalars WithClosed must rewrite.
        var text = EntryText(this.input, stage);
        text.Should().MatchRegex(PlainScalar("status", status)).And.MatchRegex(PlainScalar("closedIn", closedIn));

        // The parser may surface YAML null as either null or "", so only "no value recorded" is asserted.
        this.parsed = ParseLedger(this.input);
        var entry = Find(this.parsed, stage);
        Acceptance.Get(entry, "Status").Should().Be(status);
        Acceptance.Get(entry, "IsClosed").Should().Be(false);
        if (closedIn == "null")
        {
            ((string?)Acceptance.Get(entry, "ClosedIn")).Should().BeNullOrEmpty();
        }
        else
        {
            Acceptance.Get(entry, "ClosedIn").Should().Be(closedIn);
        }
    }

    [When("{string} closes {string} in {string}")]
    public void WhenWithClosedCloses(string method, string stage, string closedIn)
    {
        method.Should().Be("WithClosed");
        this.output = (string)Acceptance.Call(this.parsed!, "WithClosed", stage, closedIn)!;
    }

    [Then("the output differs from the input only in the {string} and {string} values of {string}, now {string} and {string}")]
    public void ThenOnlyTheStageEntryChanged(string statusKey, string closedInKey, string stage, string status, string closedIn)
    {
        this.output.Should().Be(ExpectedClosed(this.input!, stage, statusKey, status, closedInKey, closedIn));
    }

    [Then("the result parses with {string} closed in {string} and every other stage as it was")]
    public void ThenTheResultParses(string stage, string closedIn)
    {
        var before = ParseLedger(this.input!);
        var after = ParseLedger(this.output!);
        var closed = Find(after, stage);
        Acceptance.Get(closed, "IsClosed").Should().Be(true);
        Acceptance.Get(closed, "ClosedIn").Should().Be(closedIn);
        Objects(Acceptance.Get(after, "Stages")).Where(s => (string)Acceptance.Get(s, "Id")! != stage).Select(StageState)
            .Should().Equal(Objects(Acceptance.Get(before, "Stages")).Where(s => (string)Acceptance.Get(s, "Id")! != stage).Select(StageState));
    }

    [Then("on that result {string} of {string} in {string} returns the text byte-equal")]
    public void ThenWithClosedRepeatIsByteEqual(string method, string stage, string closedIn)
    {
        method.Should().Be("WithClosed");
        var again = (string)Acceptance.Call(ParseLedger(this.output!), method, stage, closedIn)!;
        Encoding.UTF8.GetBytes(again).Should().Equal(Encoding.UTF8.GetBytes(this.output!));
    }

    [Then("on that result {string} of {string} in {string} throws InvalidOperationException naming {string}")]
    public void ThenWithClosedThrows(string method, string stage, string closedIn, string naming)
    {
        method.Should().Be("WithClosed");
        var result = ParseLedger(this.output!);
        FluentActions.Invoking(() => Acceptance.Call(result, method, stage, closedIn))
            .Should().ThrowExactly<InvalidOperationException>().WithMessage($"*{naming}*");
    }

    // ---------------- suiterun ledger apply --activate over a TempDirFixture repository ----------------

    [Given("a TempDirFixture copy of the minimal repository")]
    public void GivenATempDirFixtureRepository()
    {
        this.repo = new TempDirFixture();
        this.disposables.Add(this.repo);
        this.repo.WriteFile(StagesKey, Lf(RepoStages));
        this.repo.WriteFile(Path.Combine(SuitesKey, "01-a.yml"), Lf(RepoSuiteA));
        this.repo.WriteFile(Path.Combine(SuitesKey, "02-b.yml"), Lf(RepoSuiteB));
        var root = this.repo.Path;
        this.originalTexts = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(root, f), File.ReadAllText, StringComparer.Ordinal);
        this.createdHashes = this.Hashes();
        this.recordedHashes = this.createdHashes;
        this.createdHashes.Should().HaveCount(3);
    }

    [Given("{string} is {string} in its stages.yaml")]
    public void GivenTheStageIs(string stage, string status)
    {
        Acceptance.Get(Find(this.RepoLedger(), stage), "Status").Should().Be(status);
    }

    [Given("{string} owes a {string} case whose steps use {string}")]
    public void GivenTheStageOwesACase(string stage, string switchTag, string actions)
    {
        this.GivenTheStageOwesCases(stage, 1, switchTag, actions);
    }

    [Given("{string} owes {int} {string} cases whose steps use {string}")]
    public void GivenTheStageOwesCases(string stage, int count, string switchTag, string actions)
    {
        var staged = this.RepoSuites().SelectMany(Cases).Where(c => StagesOf(c).Contains(stage)).ToList();
        staged.Should().HaveCount(count);
        foreach (var c in staged)
        {
            Strings(Tags(c, "Switches")).Should().Equal(switchTag);
            Strings(Acceptance.Get(c, "AllActions")).Should().Equal(SplitList(actions));
        }

        Acceptance.Get(Find(this.RepoLedger(), stage), "Owes").Should().Be(count);
    }

    [Given("the injected implemented set is {string}")]
    public void GivenTheInjectedImplementedSet(string actions)
    {
        this.implemented = new HashSet<string>(SplitList(actions), StringComparer.Ordinal);
    }

    [Given("the injected implemented set covers every action of the {string} cases")]
    public void GivenTheImplementedSetCovers(string stage)
    {
        var runtime = Strings(Acceptance.Type("OpaNet.Acceptance.Ledger.LedgerReport").GetProperty("RuntimeActions")!.GetValue(null));
        var used = this.RepoSuites().SelectMany(Cases).Where(c => StagesOf(c).Contains(stage)).SelectMany(c => Strings(Acceptance.Get(c, "AllActions"))).ToList();
        used.Should().NotBeEmpty();
        used.Except(runtime).Should().BeSubsetOf(this.implemented!);
    }

    [Given("{string} has run over the repository and exited 0")]
    public void GivenTheCommandHasRun(string command)
    {
        this.WhenTheCommandRuns(command);
        this.exit.Should().Be(ExitCode(0), "{0}{1}", this.commandOutput, this.commandError);
    }

    [Given("the SHA-256 of every file is recorded")]
    public void GivenTheHashesAreRecorded()
    {
        this.recordedHashes = this.Hashes();
    }

    [When("{string} runs over the repository")]
    public void WhenTheCommandRuns(string command)
    {
        this.lastCommand = command;
        var words = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        words[0].Should().Be("ledger");
        string[] args = [.. words[1..].Select(w => w == "{suite-file}" ? this.repo!.Combine(Path.Combine(SuitesKey, "01-a.yml")) : w), "--repo", this.repo!.Path];
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        this.exit = (int)Acceptance.CallStatic("OpaNet.Acceptance.Ledger.LedgerCommand", "Run", args, stdout, stderr, this.implemented!)!;
        this.commandOutput = stdout.ToString();
        this.commandError = stderr.ToString();
    }

    [When("the same command runs with the injected implemented set {string}, which lacks {string}")]
    public void WhenTheSameCommandRunsWith(string actions, string lacks)
    {
        this.GivenTheInjectedImplementedSet(actions);
        this.implemented.Should().NotContain(lacks);
        this.WhenTheCommandRuns(this.lastCommand!);
    }

    [Then("it exits {int}")]
    public void ThenItExits(int code)
    {
        this.exit.Should().Be(ExitCode(code), "{0} printed{1}{2}{3}", this.lastCommand, Environment.NewLine, this.commandOutput, this.commandError);
        if (code == 0)
        {
            this.commandError.Should().BeEmpty();
        }
        else
        {
            this.commandOutput.Should().NotContain("activate", "a refused run lists no case as switched on");
        }
    }

    [Then("its errors list exactly the HC-26 preflight violations of {string}, naming {string}")]
    public void ThenItsErrorsListThePreflight(string stage, string action)
    {
        var violations = Objects(Acceptance.CallStatic(
            "OpaNet.Acceptance.Ledger.LedgerReport",
            "Preflight",
            SuiteArray(this.RepoSuites()),
            this.RepoLedger(),
            stage,
            true,
            this.implemented!));
        violations.Select(v => (string)Acceptance.Get(v, "Action")!).Should().Contain(action);

        var lines = Lines(this.commandError);
        lines[0].Should().StartWith($"HC-26 preflight of {stage} (");
        lines.Where(l => l.StartsWith("  ", StringComparison.Ordinal)).Select(l => l.Trim())
            .Should().Equal(violations.Select(v => v.ToString()));
        lines[^1].Should().EndWith("nothing written");
    }

    [Then("its errors end with {string}")]
    public void ThenItsErrorsEndWith(string expected)
    {
        Lines(this.commandError)[^1].Should().Be(expected);
    }

    [Then("its errors name {string}")]
    public void ThenItsErrorsName(string problem)
    {
        this.commandError.Should().Contain(problem);
    }

    [Then("every file keeps its recorded SHA-256")]
    public void ThenEveryFileKeepsItsHash()
    {
        this.Hashes().Should().Equal(this.recordedHashes);
    }

    [Then("its output lists every {string} {string} case id as {string}")]
    public void ThenItsOutputListsTheCases(string switchTag, string stage, string verb)
    {
        var expected = this.originalTexts.Where(f => f.Key.StartsWith(SuitesKey, StringComparison.Ordinal)).OrderBy(f => f.Key, StringComparer.Ordinal)
            .SelectMany(f => Cases(ParseSuite(Path.GetFileNameWithoutExtension(f.Key), f.Value)))
            .Where(c => StagesOf(c).Contains(stage) && Strings(Tags(c, "Switches")).Contains(switchTag))
            .Select(c => $"{verb} {Tags(c, "CatalogId")} ({Acceptance.Get(c, "Suite")}/{Name(c)})")
            .ToList();
        expected.Should().NotBeEmpty();
        Lines(this.commandOutput).Where(l => Regex.IsMatch(l, $@"^{Regex.Escape(verb)} [A-Z]+-\d+ \(")).Should().Equal(expected);
    }

    [Then("its output ends with {string}")]
    public void ThenItsOutputEndsWith(string expected)
    {
        Lines(this.commandOutput)[^1].Should().Be(expected);
    }

    [Then("its stages.yaml shows {string} {string} with closedIn {string}")]
    public void ThenItsStagesYamlShows(string stage, string status, string closedIn)
    {
        var entry = Find(this.RepoLedger(), stage);
        Acceptance.Get(entry, "Status").Should().Be(status);
        Acceptance.Get(entry, "ClosedIn").Should().Be(closedIn);
        File.ReadAllText(this.repo!.Combine(StagesKey))
            .Should().Be(ExpectedClosed(this.originalTexts[StagesKey], stage, "status", status, "closedIn", closedIn), "only the stage's two values change");
    }

    [Then("every {string} case of its suites is {string} and every other case is as it was")]
    public void ThenEveryStageCaseIs(string stage, string switchTag)
    {
        foreach (var (key, text) in this.originalTexts.Where(f => f.Key.StartsWith(SuitesKey, StringComparison.Ordinal)))
        {
            var name = Path.GetFileNameWithoutExtension(key);
            var before = Cases(ParseSuite(name, text));
            var after = Cases(ParseSuite(name, File.ReadAllText(this.repo!.Combine(key))));
            after.Select(Name).Should().Equal(before.Select(Name));
            foreach (var (was, now) in before.Zip(after))
            {
                if (StagesOf(was).Contains(stage))
                {
                    Strings(Tags(now, "Switches")).Should().Equal(switchTag);
                }
                else
                {
                    Strings(Tags(now, "Tags")).Should().Equal(Strings(Tags(was, "Tags")), "{0} is not a case of {1}", Name(was), stage);
                }
            }
        }
    }

    [Then("only the suite files holding {string} cases and stages.yaml changed")]
    public void ThenOnlyTheseFilesChanged(string stage)
    {
        var holding = this.originalTexts.Where(f => f.Key.StartsWith(SuitesKey, StringComparison.Ordinal))
            .Where(f => Cases(ParseSuite(Path.GetFileNameWithoutExtension(f.Key), f.Value)).Any(c => StagesOf(c).Contains(stage)))
            .Select(f => f.Key);
        var now = this.Hashes();
        now.Keys.Should().BeEquivalentTo(this.createdHashes.Keys);
        now.Where(h => this.createdHashes[h.Key] != h.Value).Select(h => h.Key)
            .Should().BeEquivalentTo(holding.Append(StagesKey));
    }

    // ---------------- helpers ----------------

    private static string Lf(string text) => text.ReplaceLineEndings("\n");

    private static string Crlf(string text) => text.ReplaceLineEndings("\r\n");

    private static bool HasBareLf(string text) => Regex.IsMatch(text, "(?<!\r)\n");

    private static List<string> SplitList(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static List<string> Lines(string text) =>
        text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();

    private static List<object> Objects(object? value) => ((IEnumerable)value!).Cast<object>().ToList();

    private static List<string> Strings(object? value) => ((IEnumerable)value!).Cast<string>().ToList();

    private static object ParseSuite(string name, string text) => Acceptance.CallStatic("OpaNet.Acceptance.Ledger.LedgerSuite", "Parse", name, text)!;

    private static object ParseLedger(string text) => Acceptance.CallStatic("OpaNet.Acceptance.Ledger.StageLedger", "Parse", text)!;

    private static string Activate(object suite, string stage, List<string> errors) =>
        (string)Acceptance.CallStatic("OpaNet.Acceptance.Ledger.LedgerRules", "Activate", suite, stage, errors)!;

    private static object Find(object ledger, string stage) =>
        Acceptance.Call(ledger, "Find", stage) ?? throw new InvalidOperationException($"stage '{stage}' is not in the ledger");

    private static List<object> Cases(object suite) => Objects(Acceptance.Get(suite, "Cases"));

    private static string Name(object testCase) => (string)Acceptance.Get(testCase, "Name")!;

    private static object? Tags(object testCase, string property) => Acceptance.Get(Acceptance.Get(testCase, "Tags")!, property);

    private static List<string> StagesOf(object testCase) => Strings(Tags(testCase, "Stages"));

    private static (string?, string?, string?, int) StageState(object stage) =>
        ((string?)Acceptance.Get(stage, "Id"), (string?)Acceptance.Get(stage, "Status"), (string?)Acceptance.Get(stage, "ClosedIn"), (int)Acceptance.Get(stage, "Owes")!);

    private static (int Start, int End) Span(object testCase)
    {
        var span = Acceptance.Get(testCase, "TagsSpan")!;
        return ((int)Acceptance.Get(span, "Start")!, (int)Acceptance.Get(span, "End")!);
    }

    /// <summary>The exit code <paramref name="code"/> must be the <c>LedgerCommand</c> constant of that meaning.</summary>
    private static int ExitCode(int code)
    {
        var name = code switch { 0 => "Success", 1 => "Violations", 2 => "Usage", _ => throw new ArgumentOutOfRangeException(nameof(code)) };
        var value = (int)Acceptance.Type("OpaNet.Acceptance.Ledger.LedgerCommand").GetField(name)!.GetValue(null)!;
        value.Should().Be(code, "LedgerCommand.{0} is {1}", name, code);
        return value;
    }

    /// <summary>The lines of the stage entry <c>- id: &lt;stage&gt;</c>, up to the next entry.</summary>
    private static string EntryText(string text, string stage)
    {
        var start = text.IndexOf($"- id: {stage}", StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, "the ledger has an entry for {0}", stage);
        var next = text.IndexOf("- id: ", start + 1, StringComparison.Ordinal);
        return next < 0 ? text[start..] : text[start..next];
    }

    /// <summary>A line <c>key: value</c> with a plain scalar, optionally followed by a comment.</summary>
    private static string PlainScalar(string key, string value) => $@"(?m)^\s+{Regex.Escape(key)}: {Regex.Escape(value)}[ \t]*(#[^\r\n]*)?\r?$";

    /// <summary>The text with the stage entry's two plain scalars replaced, by string surgery on the input.</summary>
    private static string ExpectedClosed(string text, string stage, string statusKey, string status, string closedInKey, string closedIn)
    {
        var entry = text.IndexOf($"- id: {stage}", StringComparison.Ordinal);
        entry.Should().BeGreaterThanOrEqualTo(0);
        var next = text.IndexOf("- id: ", entry + 1, StringComparison.Ordinal);
        var statusAt = text.IndexOf($"{statusKey}: open", entry, StringComparison.Ordinal) + statusKey.Length + 2;
        var closedInAt = text.IndexOf($"{closedInKey}: null", entry, StringComparison.Ordinal) + closedInKey.Length + 2;
        statusAt.Should().BeLessThan(closedInAt);
        (next < 0 || closedInAt < next).Should().BeTrue("both values belong to the entry of {0}", stage);
        return string.Concat(text[..statusAt], status, text[(statusAt + "open".Length)..closedInAt], closedIn, text[(closedInAt + "null".Length)..]);
    }

    private static Array SuiteArray(IReadOnlyList<object> suites)
    {
        var array = Array.CreateInstance(Acceptance.Type("OpaNet.Acceptance.Ledger.LedgerSuite"), suites.Count);
        for (var i = 0; i < suites.Count; i++)
        {
            array.SetValue(suites[i], i);
        }

        return array;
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

    private object RepoLedger() => Acceptance.CallStatic("OpaNet.Acceptance.Ledger.StageLedger", "Load", this.repo!.Combine(StagesKey))!;

    private List<object> RepoSuites() =>
        Directory.GetFiles(this.repo!.Combine(SuitesKey), "*.yml").Order(StringComparer.Ordinal)
            .Select(p => Acceptance.CallStatic("OpaNet.Acceptance.Ledger.LedgerSuite", "Load", p)!)
            .ToList();

    private Dictionary<string, string> Hashes()
    {
        var root = this.repo!.Path;
        return Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .ToDictionary(
                f => Path.GetRelativePath(root, f),
                f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))),
                StringComparer.Ordinal);
    }

    /// <summary>
    /// Late-bound access to the acceptance binding, loaded once per test run from <c>OpaNet.Acceptance.MsTest</c>'s
    /// output folder (built by this project's build-order reference in the same configuration). Reflection exceptions
    /// are unwrapped so the binding's own exception surfaces unchanged.
    /// </summary>
    private static class Acceptance
    {
        private const string HostAssemblyName = "OpaNet.Acceptance.MsTest";
        private static readonly Lazy<Assembly> Assembly = new(Load);

        public static Type Type(string fullName) =>
            Assembly.Value.GetType(fullName) ?? throw new InvalidOperationException($"{fullName} is not in {Assembly.Value.GetName().Name}.");

        public static object? Get(object target, string name) =>
            (target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)
                ?? throw new InvalidOperationException($"{target.GetType().FullName} has no public property {name}.")).GetValue(target);

        public static object? Call(object target, string name, params object?[] args) =>
            Invoke(target.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.Name == name), target, args, name);

        public static object? CallStatic(string typeName, string name, params object?[] args) =>
            Invoke(Type(typeName).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == name), null, args, $"{typeName}.{name}");

        private static object? Invoke(IEnumerable<MethodInfo> candidates, object? target, object?[] args, string what)
        {
            var method = candidates.FirstOrDefault(candidate =>
            {
                var parameters = candidate.GetParameters();
                return parameters.Length == args.Length &&
                    parameters.Zip(args).All(pair => pair.Second is null
                        ? !pair.First.ParameterType.IsValueType || Nullable.GetUnderlyingType(pair.First.ParameterType) is not null
                        : pair.First.ParameterType.IsInstanceOfType(pair.Second));
            }) ?? throw new MissingMethodException($"No overload of {what} takes ({string.Join(", ", args.Select(a => a?.GetType().Name ?? "null"))}).");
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

        private static Assembly Load()
        {
            var configuration = typeof(LedgerCaseActivationSteps).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration
                ?? throw new InvalidOperationException("The test assembly records no build configuration.");
            var targetFramework = new DirectoryInfo(AppContext.BaseDirectory).Name;
            var path = Path.Combine(RepoRoot, "tests", "bdd", "bindings", "dotnet", HostAssemblyName, "bin", configuration, targetFramework, $"{HostAssemblyName}.dll");
            File.Exists(path).Should().BeTrue("{0} is built in {1} before the E2E tests run", HostAssemblyName, configuration);
            return new BindingLoadContext(path).LoadFromAssemblyName(new AssemblyName("OpaNet.Acceptance"));
        }

        /// <summary>Resolves the binding's dependencies (Bdd.Suite, YamlDotNet 16, JsonSchema.Net 7) from the host's deps.json.</summary>
        private sealed class BindingLoadContext(string mainAssemblyPath) : AssemblyLoadContext("OpaNet.Acceptance.Ledger.Activation")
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
