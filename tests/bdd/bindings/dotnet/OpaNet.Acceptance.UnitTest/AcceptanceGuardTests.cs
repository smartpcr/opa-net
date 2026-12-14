// -----------------------------------------------------------------------
// <copyright file="AcceptanceGuardTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Bdd.Suite.Actions;
using Bdd.Suite.Run;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Cli.Ledger;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Ledger;
using OpaNet.Acceptance.Suites;

/// <summary>
/// Stage 1.5, the applied guard (architecture 2.8, 4.5; HD-03, AC-06): <see cref="GuardRules"/> over the committed
/// catalog, <c>suite.schema.json</c>, <c>suites/*.yml</c> and <c>stages.yaml</c>, read read-only from the checkout
/// through <see cref="RepoPath"/> (service:repo-tree, C4b), plus lint with the binding check, the per-stage pending
/// counts in the test log, and the gate's expected test sets attached as <c>acceptance-expected.json</c>.
/// </summary>
[TestClass]
public sealed class AcceptanceGuardTests
{
    private const int OpaNetActionCount = 56;
    private const string SchemaDirectory = "tests/bdd/schema";
    private const string SuitesDirectory = "tests/bdd/suites";

    private static readonly Lazy<(string Name, string Text)[]> SuiteFiles = new(() =>
        Directory.GetFiles(RepoPath.Resolve(SuitesDirectory), "*.yml")
            .Order(StringComparer.Ordinal)
            .Select(path => (Path.GetFileNameWithoutExtension(path), File.ReadAllText(path)))
            .ToArray());

    /// <summary>Gets or sets the test context.</summary>
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void CatalogRegistrationsAndSchema_ListTheSame56Actions()
    {
        var documents = CommittedDocuments();

        documents.CatalogActions.Should().HaveCount(OpaNetActionCount);
        documents.RegisteredActions.Should().HaveCount(OpaNetActionCount);
        documents.SchemaActions.Should().HaveCount(OpaNetActionCount);
        GuardRules.ActionSetsAgree(documents.CatalogActions, documents.RegisteredActions, documents.SchemaActions).Should().BeEmpty();
    }

    /// <summary>
    /// <see cref="OpaNetActions.Implemented"/> lists exactly the registered handlers that are not stubs, so a merge
    /// cannot silently drop an implemented action (and the activation guard then refuse its cases) or list a stub.
    /// Each handler runs once on a fresh run whose case has not begun: a stub throws <see cref="NotImplementedException"/>
    /// before touching anything, while an implemented handler returns or fails fast with an <see cref="ActionException"/>.
    /// </summary>
    [TestMethod]
    public void Implemented_ListsExactlyTheHandlersThatAreNotStubs()
    {
        var notStubs = new OpaNetExtension().Actions
            .Where(action => !IsStub(action.Handler, FakeActionRequest.For(action.Name)))
            .Select(action => action.Name)
            .ToArray();

        notStubs.Should().BeEquivalentTo(OpaNetActions.Implemented);
    }

    [TestMethod]
    public void EveryGuardRule_HoldsOverTheCommittedTree()
    {
        GuardRules.Evaluate(CommittedDocuments()).Should().BeEmpty();
    }

    [TestMethod]
    public void Lint_WithTheCSharpBindingCheck_IsClean()
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        string[] args =
        [
            "lint",
            "--path", Path.Combine(RepoPath.Resolve(SuitesDirectory), "*.yml"),
            "--schema-root", RepoPath.Resolve(SchemaDirectory),
            "--binding-check", "--binding", "csharp", "--strict",
        ];

        var exitCode = Runner.Run(args, output, output, new OpaNetExtension());

        this.TestContext.WriteLine(output.ToString());
        exitCode.Should().Be(0, "suiterun lint --binding-check --binding csharp --strict must report no finding:\n{0}", output);
        output.ToString().Should().Contain($"{SuiteFiles.Value.Length} suite file(s), 0 finding(s)");
    }

    [TestMethod]
    public void PendingAndActiveCountsPerStage_AreLogged()
    {
        var cases = SuiteFiles.Value.SelectMany(s => LedgerSuite.Parse(s.Name, s.Text).Cases).ToArray();
        var ledger = StageLedger.Parse(File.ReadAllText(RepoPath.Resolve("tests/bdd/stages.yaml")));

        this.TestContext.WriteLine("stage            pending  active");
        foreach (var stage in ledger.Stages)
        {
            var tagged = cases.Where(c => c.Tags.Stages.Contains(stage.Id, StringComparer.Ordinal)).ToArray();
            this.TestContext.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "{0,-16} {1,7}  {2,6}",
                stage.Id,
                tagged.Count(c => c.Tags.Switches.Contains(TagSet.Pending, StringComparer.Ordinal)),
                tagged.Count(c => c.Tags.Switches.Contains(TagSet.Active, StringComparer.Ordinal))));
        }

        cases.Should().OnlyContain(c => c.Tags.Switches.Count == 1, "every case carries exactly one of pending or active");
    }

    /// <summary>
    /// Stage 8.1 (story close-out, AC-04, S-3): <c>stage-h0</c> to <c>stage-h6</c> are closed with a <c>closedIn</c>,
    /// no case of <c>stage-h1</c> to <c>stage-h6</c> is <c>pending</c>, every <c>active</c> case's stage is closed, and
    /// the harness stages owe the frozen H0 baseline less the recorded HC-23 moves (D-11 (a), D-49 (b)).
    /// </summary>
    [TestMethod]
    public void HarnessStagesH0ToH6_AreClosedAndFullyActive()
    {
        const int FrozenH0Owed = 205;
        const int Hc23Moves = 22;
        string[] harness = ["stage-h0", "stage-h1", "stage-h2", "stage-h3", "stage-h4", "stage-h5", "stage-h6"];
        var cases = SuiteFiles.Value.SelectMany(s => LedgerSuite.Parse(s.Name, s.Text).Cases).ToArray();
        var ledger = StageLedger.Parse(File.ReadAllText(RepoPath.Resolve("tests/bdd/stages.yaml")));

        foreach (var id in harness)
        {
            var stage = ledger.Find(id);
            stage.Should().NotBeNull("{0} is in stages.yaml", id);
            stage!.IsClosed.Should().BeTrue("{0} closed before the story closes", id);
            stage.ClosedIn.Should().MatchRegex("^pr-[0-9]+$", "{0} names its closing PR", id);
        }

        cases.Where(c => c.Tags.Stages.Intersect(harness, StringComparer.Ordinal).Any())
            .Where(c => c.Tags.Switches.Contains(TagSet.Pending, StringComparer.Ordinal))
            .Select(c => c.Name)
            .Should().BeEmpty("every harness-stage case is active once H1 to H6 close");
        cases.Where(c => c.Tags.Switches.Contains(TagSet.Active, StringComparer.Ordinal))
            .Where(c => !c.Tags.Stages.All(s => ledger.Find(s)?.IsClosed == true))
            .Select(c => c.Name)
            .Should().BeEmpty("an active case's stage is closed");
        harness.Sum(id => ledger.Find(id)!.Owes).Should().Be(FrozenH0Owed - Hc23Moves);
    }

    /// <summary>
    /// Stage 8.1 (NG-S1): the actions of the out-of-scope server, container and load areas stay stubs that throw
    /// <see cref="NotImplementedException"/>, and none is listed in <see cref="OpaNetActions.Implemented"/>.
    /// </summary>
    [TestMethod]
    public void OutOfScopeActions_StayStubsAndUnimplemented()
    {
        string[] outOfScope = ["server.start", "server.request", "server.signal", "server.logs", "container.start", "container.exec", "load.run"];
        var handlers = new OpaNetExtension().Actions.ToDictionary(a => a.Name, a => a.Handler, StringComparer.Ordinal);

        foreach (var name in outOfScope)
        {
            handlers.Should().ContainKey(name);
            var invoke = () => handlers[name](FakeActionRequest.For(name));
            invoke.Should().Throw<NotImplementedException>("{0} is out of scope for the harness", name);
        }

        OpaNetActions.Implemented.Should().NotIntersectWith(outOfScope);
    }

    /// <summary>
    /// Stage 8.1 (D-51 (c), (h)): the committed <c>acceptance-process</c> check of the story main confirmation names the
    /// same run, merge commit, <c>push</c> event and <c>main</c> branch as the verifier record beside it, and lists
    /// exactly the ubuntu and Windows <c>acceptance-process</c> jobs, both completed and successful.
    /// </summary>
    [TestMethod]
    public void StoryMainConfirmation_ProcessLegsMatchTheRecordedRun()
    {
        const string Evidence = "tests/e2e/corpus-and-golden-actions-h2/evidence";
        using var manifest = JsonDocument.Parse(File.ReadAllText(RepoPath.Resolve($"{Evidence}/h2-gate-recovery/manifest.json")));
        using var process = JsonDocument.Parse(File.ReadAllText(RepoPath.Resolve($"{Evidence}/h2-gate-recovery-acceptance-process.json")));
        var record = manifest.RootElement;
        var check = process.RootElement;

        record.GetProperty("event").GetString().Should().Be("push");
        record.GetProperty("headBranch").GetString().Should().Be("main");
        check.GetProperty("runId").GetInt64().Should().Be(record.GetProperty("runId").GetInt64());
        check.GetProperty("headSha").GetString().Should().MatchRegex("^[0-9a-f]{40}$")
            .And.Be(record.GetProperty("headSha").GetString());
        check.GetProperty("event").GetString().Should().Be("push");
        check.GetProperty("headBranch").GetString().Should().Be("main");

        var jobs = check.GetProperty("jobs").EnumerateArray().ToArray();
        jobs.Select(j => j.GetProperty("name").GetString())
            .Should().BeEquivalentTo("acceptance-process (ubuntu-latest)", "acceptance-process (windows-latest)");
        jobs.Should().AllSatisfy(j =>
        {
            j.GetProperty("status").GetString().Should().Be("completed");
            j.GetProperty("conclusion").GetString().Should().Be("success");
        });
    }

    /// <summary>
    /// Stage 8.1 (D-51 (e), D-55 (a)): <c>docs/test-scenarios/closing-evidence.md</c> declares itself a supplemental
    /// index naming the records, lists the seven harness closures under the <c>closedIn</c> the live ledger reads, keeps
    /// the value each merge on <c>main</c> wrote (the <c>pr-173</c> and <c>pr-208</c> identity errors included) and the
    /// red push runs of D-51 (3), and keeps #221's recovery head apart from the historical figures. Read-only
    /// <c>git</c> over the full history (fetch-depth: 0); no network.
    /// </summary>
    /// <returns>A task.</returns>
    [TestMethod]
    public async Task ClosingEvidenceIndex_MatchesTheLedgerAndHistory()
    {
        const string RecoveryHead = "5a95fbe425f335a742d135b297ab98850be08dc0";
        const string RecoveryMerge = "eeceee920ac638dfd6fcb03d884102f5ff99ab14";
        var expected = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["stage-h0"] = 103, ["stage-h1"] = 118, ["stage-h2"] = 183, ["stage-h3"] = 175,
            ["stage-h4"] = 206, ["stage-h5"] = 211, ["stage-h6"] = 214,
        };
        string[] greenPush = ["stage-h5"];
        var text = File.ReadAllText(RepoPath.Resolve("docs/test-scenarios/closing-evidence.md")).ReplaceLineEndings("\n");
        var ledger = StageLedger.Parse(File.ReadAllText(RepoPath.Resolve("tests/bdd/stages.yaml")));

        text.Split('\n')[0].Should().StartWith("This file is a supplemental index, not the evidence record")
            .And.Contain("the pull request that adds this file").And.Contain("post-merge-evidence comment on #221");
        text.Should().NotMatchRegex("(?i)new closure|reversed");

        var sections = text.Split("\n### ").Skip(1).Select(s => s.Split("\n## ")[0]).ToArray();
        var entries = sections.ToDictionary(
            s => s[..s.IndexOf(',', StringComparison.Ordinal)],
            s => s.Split('\n').Where(l => l.StartsWith("- ", StringComparison.Ordinal) && l.Contains(": ", StringComparison.Ordinal))
                .ToDictionary(l => l[2..l.IndexOf(": ", StringComparison.Ordinal)], l => l[(l.IndexOf(": ", StringComparison.Ordinal) + 2)..], StringComparer.Ordinal),
            StringComparer.Ordinal);
        entries.Keys.Should().BeEquivalentTo(expected.Keys);

        foreach (var (stage, pr) in expected)
        {
            var e = entries[stage];
            e["PR"].Should().Be($"#{pr}");
            e["closedIn"].Should().Be($"`pr-{pr}`").And.Be($"`{ledger.Find(stage)!.ClosedIn}`", "{0} is indexed under the closedIn main reads", stage);
            var head = e["head"].Trim('`');
            var merge = e["merge"].Trim('`');
            head.Should().MatchRegex("^[0-9a-f]{40}$").And.NotBe(RecoveryHead, "{0} keeps its original head", stage);
            merge.Should().MatchRegex("^[0-9a-f]{40}$");
            (await GitAsync("merge-base", "--is-ancestor", merge, "HEAD")).ExitCode.Should().Be(0, "{0}'s merge {1} is on main", stage, merge);
            var (_, mergedLedger, _) = await GitAsync("show", $"{merge}:tests/bdd/stages.yaml");
            e["closedIn written by the merge"].Should().Be($"`{ClosedInOf(mergedLedger, stage)}`", "{0} keeps the value its merge wrote", stage);
            e["push run"].Should().Contain(greenPush.Contains(stage) ? "`success`" : "`failure`", "{0}'s push run keeps its own conclusion", stage);
            e["PR run"].Should().MatchRegex("^[0-9]+ `(success|failure)`");
            e["gateDurations"].Should().MatchRegex(@"ubuntu-latest/Debug ([0-9.]+ s|unavailable \(.+\))");
            e["mainGateRun"].Should().Contain("`eeceee9`").And.Contain("49263806213");
        }

        var (_, correctedLedger, _) = await GitAsync("show", $"{RecoveryMerge}:tests/bdd/stages.yaml");
        ClosedInOf(correctedLedger, "stage-h2").Should().Be("pr-183");
        ClosedInOf(correctedLedger, "stage-h5").Should().Be("pr-211");
        var recovery = text[text.IndexOf("\n## Recovery: #221", StringComparison.Ordinal)..];
        recovery.Should().Contain($"recovery head: `{RecoveryHead}`").And.Contain($"merge: `{RecoveryMerge}`")
            .And.Contain("PR run: 49263655821 `success`").And.Contain("push run: 49263806213 `success`")
            .And.MatchRegex(@"recovery gateDurations: ubuntu-latest/Debug [0-9.]+ s; ubuntu-latest/Release [0-9.]+ s; windows-latest/Debug [0-9.]+ s; windows-latest/Release [0-9.]+ s");
        text[..text.IndexOf("\n## Recovery: #221", StringComparison.Ordinal)].Should().NotContain("49263655821", "recovery figures stay apart from the historical ones");
    }

    /// <summary>ProcessTextGuardTests (Stage 1.7, HD-10): the switch-on rule cannot silently leave the PR template or CLAUDE.md.</summary>
    [TestMethod]
    public void ProcessTextGuardTests_ThePrTemplateAndClaudeMd_StateTheStagePgSwitchOnRule()
    {
        GuardRules.ProcessTextFiles.Should().Equal(".github/PULL_REQUEST_TEMPLATE.md", "CLAUDE.md");

        GuardRules.ProcessTextFiles
            .SelectMany(file => GuardRules.SwitchOnRuleStated(file, File.ReadAllText(RepoPath.Resolve(file))))
            .Should().BeEmpty();
    }

    /// <summary>
    /// ProcessTextGuardTests (Stage 1.7, D-13): the PR template holds none of the markers finalize-closing-pr.ps1
    /// actually uses, so a closing PR body keeps the evidence record's one <c>gate-evidence</c> placeholder block.
    /// </summary>
    [TestMethod]
    public void ProcessTextGuardTests_ThePrTemplate_LeavesTheFinalizerOneGateEvidenceBlock()
    {
        const string Template = ".github/PULL_REQUEST_TEMPLATE.md";
        const string Finalizer = "scripts/finalize-closing-pr.ps1";

        GuardRules.FinalizerMarkersMatchScript(Finalizer, File.ReadAllText(RepoPath.Resolve(Finalizer))).Should().BeEmpty();
        GuardRules.NoFinalizerBodyMarker(Template, File.ReadAllText(RepoPath.Resolve(Template))).Should().BeEmpty();
    }

    [TestMethod]
    public void TheGeneratedAssembly_IsNotParallelized()
    {
        var generated = typeof(Suite_RegoLanguage).Assembly;

        GuardRules.NoParallelize(generated.GetName().Name!, generated.GetCustomAttributesData().Select(a => a.AttributeType.FullName!))
            .Should().BeEmpty();
    }

    [TestMethod]
    public void TheGateSelection_ExpectsOneGeneratedTestPerRow_AndIsAttached()
    {
        var expected = AcceptanceExpected.Build(
            "gate",
            SuiteFiles.Value,
            AcceptanceExpected.Reflect(typeof(Suite_RegoLanguage).Assembly),
            HeadSha.FromProcess());
        // MSTest deletes its Deploy_* folder before the TRX logger copies attachments, so on the gate the manifest is
        // written beside the journal, where scripts/verify-acceptance-run.ps1 reads it.
        var journal = ExecutionJournal.FromEnvironment(Environment.GetEnvironmentVariable, RepoPath.Root);
        var directory = journal is not null
            ? Path.GetDirectoryName(journal.Path)!
            : this.TestContext.TestResultsDirectory ?? AppContext.BaseDirectory;
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "acceptance-expected.json");
        File.WriteAllText(path, expected.ToJson());
        this.TestContext.AddResultFile(path);
        this.TestContext.WriteLine($"gate: {expected.LedgerCases} ledger case(s), {expected.ExpectedCaseRows.Count} row(s), {expected.ExpectedTrxTests.Count} test(s)");

        expected.Mismatches.Should().BeEmpty();
        expected.ExpectedTrxTests.Should().HaveCount(expected.ExpectedCaseRows.Count);
    }

    private static bool IsStub(Func<ActionRequest, object?> handler, ActionRequest request)
    {
        try
        {
            handler(request);
            return false;
        }
        catch (NotImplementedException)
        {
            return true;
        }
        catch (ActionException)
        {
            return false;
        }
    }

    private static GuardDocuments CommittedDocuments() => new()
    {
        Suites = SuiteFiles.Value.Select(s => GuardSuite.Parse(s.Name, s.Text)).ToArray(),
        Stages = StageLedger.Parse(File.ReadAllText(RepoPath.Resolve("tests/bdd/stages.yaml"))),
        CatalogActions = GuardRules.CatalogActionNames(File.ReadAllText(RepoPath.Resolve($"{SchemaDirectory}/actions.catalog.yaml"))),
        RegisteredActions = new OpaNetExtension().Actions.Select(a => a.Name).ToHashSet(StringComparer.Ordinal),
        SchemaActions = GuardRules.SchemaActionNames(File.ReadAllText(RepoPath.Resolve($"{SchemaDirectory}/suite.schema.json"))),
        ImplementedActions = OpaNetActions.Implemented,
        PathExists = RepoPath.Exists,
    };

    private static string? ClosedInOf(string stagesYaml, string stage)
    {
        var match = Regex.Match(
            stagesYaml.ReplaceLineEndings("\n"),
            $@"- id: {Regex.Escape(stage)}\n(?:(?!  - id: ).*\n)*?\s+closedIn: (?<value>\S+)",
            RegexOptions.CultureInvariant);
        return match.Success ? match.Groups["value"].Value : null;
    }

    private static async Task<(int ExitCode, string Output, string Error)> GitAsync(params string[] arguments)
    {
        var start = new ProcessStartInfo("git")
        {
            CreateNoWindow = true,
            WorkingDirectory = RepoPath.Root,
            StandardOutputEncoding = new UTF8Encoding(false),
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        var result = await ChildProcess.RunAsync(start, TimeSpan.FromMinutes(1));
        result.ExitCode.Should().BeOneOf([0, 1], $"git {string.Join(' ', arguments)} needs the full history (fetch-depth: 0): {result.Error}");
        if (arguments[0] != "merge-base")
        {
            result.ExitCode.Should().Be(0, $"git {string.Join(' ', arguments)} needs the full history (fetch-depth: 0): {result.Error}");
        }

        return result;
    }
}
