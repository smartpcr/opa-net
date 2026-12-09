// -----------------------------------------------------------------------
// <copyright file="GuardRulesTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Ledger;

/// <summary>
/// Stage 1.5: each guard rule over in-memory documents (in-process, C4a); no file is read. A consistent document set
/// passes every rule, and each broken rule is reported with the case and the offending action, stage or path.
/// </summary>
[TestClass]
public sealed class GuardRulesTests
{
    private const string Hooks = """
        beforeEach:
          - action: case.begin
        afterEach:
          - action: case.end

        """;

    private static readonly HashSet<string> LifecycleActions = new(StringComparer.Ordinal) { "case.begin", "case.end" };

    [TestMethod]
    public void AConsistentDocumentSet_PassesEveryRule()
    {
        var documents = Documents(
            Stages(Stage("stage-h0", "closed", "pr-1", owes: 1, provides: "core.*, wait, case.begin, case.end")),
            Suite("demo", Case("dem-001-noop", "DEM-001, p0, in-process, gate, existing, cover, stage-h0, active", "core.noop")));

        GuardRules.Evaluate(documents).Should().BeEmpty();
    }

    [TestMethod]
    public void AnActiveCaseReachingAStub_IsReportedWithItsIdAndAction()
    {
        var documents = Documents(
            Stages(
                Stage("stage-h0", "closed", "pr-1", owes: 0, provides: "core.*, wait, case.begin, case.end"),
                Stage("stage-h4", "closed", "pr-2", owes: 1, needs: "stage-h0", provides: "server.start")),
            Suite("demo", Case("srv-001-start", "SRV-001, p0, in-process, gate, existing, cover, stage-h4, active", "server.start")));

        GuardRules.Evaluate(documents).Should().ContainSingle(e => e.Contains("SRV-001") && e.Contains("'server.start'") && e.Contains("OpaNetActions.Implemented"));
    }

    [TestMethod]
    public void AnActiveCaseOfAnOpenStage_AndASuiteLevelTeardown_AreBothReported()
    {
        var documents = Documents(
            Stages(
                Stage("stage-h0", "closed", "pr-1", owes: 0, provides: "core.*, wait, case.begin, case.end"),
                Stage("stage-h1", "open", null, owes: 1, needs: "stage-h0", provides: "engine.build")),
            Suite("demo", Case("eng-001-build", "ENG-001, p0, in-process, gate, existing, cover, stage-h1, active", "core.noop"), teardown: true));

        var errors = GuardRules.Evaluate(documents);

        errors.Should().Contain(e => e.Contains("ENG-001") && e.Contains("belongs to stage-h1, which is not closed"));
        errors.Should().Contain(e => e.StartsWith("demo: suite-level teardown is not allowed"));
    }

    [TestMethod]
    public void AnActiveCaseWhoseProviderIsOpen_NamesTheActionAndTheProviderStage()
    {
        var stages = Stages(
            Stage("stage-h3", "open", null, owes: 0, provides: "cli.run"),
            Stage("stage-h4", "closed", "pr-7", owes: 1, provides: "core.*, wait, case.begin, case.end"));
        var suite = Suite("demo", Case("cli-001-run", "CLI-001, p0, in-process, gate, existing, cover, stage-h4, active", "cli.run"));

        GuardRules.ActiveProvidersClosed([suite.Ledger], stages)
            .Should().ContainSingle().Which.Should().Contain("'cli.run' is provided by stage-h3, which is not closed (HC-26)");
    }

    [TestMethod]
    public void AnActiveCaseCopyingAMissingFixture_NamesTheCaseAndThePath()
    {
        var steps = """
                  - action: fixture.copy
                    from: testdata/fuzz/parser/nosuch.txt
                    to: seeds.txt
                  - action: fixture.copy
                    from: testdata/opa-1.23.0/cli/compile-errors/${row.set}
                    to: set
            """;
        var suite = Suite("demo", Case("fuz-001-seeds", "FUZ-001, p0, in-process, gate, existing, cover, stage-h1, active", rawSteps: steps));
        var files = new HashSet<string>(StringComparer.Ordinal) { "testdata/opa-1.23.0/cli/compile-errors/" };

        GuardRules.ActiveFixtureCopiesExist([suite], files.Contains)
            .Should().ContainSingle().Which.Should().Contain("FUZ-001").And.Contain("testdata/fuzz/parser/nosuch.txt");
    }

    [TestMethod]
    public void AnExamplesRowNamingAMissingFixture_IsReportedEvenWhenItsDirectoryExists()
    {
        var steps = """
                  - action: fixture.copy
                    from: testdata/compile-errors/${row.set}
                    to: set
                examples:
                  - set: present.txt
                  - set: missing.txt
            """;
        var suite = Suite("demo", Case("cmp-001-errors", "CMP-001, p0, in-process, gate, existing, cover, stage-h1, active", rawSteps: steps));
        var files = new HashSet<string>(StringComparer.Ordinal) { "testdata/compile-errors/", "testdata/compile-errors/present.txt" };

        GuardRules.ActiveFixtureCopiesExist([suite], files.Contains)
            .Should().ContainSingle().Which.Should().Contain("CMP-001").And.Contain("'testdata/compile-errors/missing.txt'");
    }

    [TestMethod]
    public void AFixtureCopiedInsideANestedMetaStep_IsResolvedWithItsParameters()
    {
        var metaSteps = """
            metaSteps:
              - name: seed-corpus
                params:
                  - name: file
                    type: string
                steps:
                  - meta: copy-one
                    with:
                      target: ${param.file}
                  - action: fixture.copy
                    from: testdata/fuzz/always-missing.txt
                    to: extra.txt
              - name: copy-one
                params:
                  - name: target
                    type: string
                steps:
                  - action: fixture.copy
                    from: testdata/fuzz/${param.target}
                    to: seed.txt

            """;
        var steps = """
                  - meta: seed-corpus
                    with:
                      file: ${row.seed}
                examples:
                  - seed: ok.txt
                  - seed: gone.txt
            """;
        var suite = Suite("demo", Case("fuz-002-meta", "FUZ-002, p0, in-process, gate, existing, cover, stage-h1, active", rawSteps: steps), prelude: metaSteps);
        var files = new HashSet<string>(StringComparer.Ordinal) { "testdata/fuzz/", "testdata/fuzz/ok.txt" };

        GuardRules.ActiveFixtureCopiesExist([suite], files.Contains)
            .Should().HaveCount(2)
            .And.Contain(e => e.Contains("FUZ-002") && e.Contains("'testdata/fuzz/gone.txt'"))
            .And.Contain(e => e.Contains("FUZ-002") && e.Contains("'testdata/fuzz/always-missing.txt'"));
    }

    [TestMethod]
    public void ActionShapedDataInsideAStepParameter_IsNotTreatedAsAStep()
    {
        var steps = """
                  - action: fixture.writeFiles
                    files:
                      config.json:
                        action: fixture.copy
                        from: testdata/not-a-real-source.txt
                      nested.json:
                        steps:
                          - action: fixture.copy
                            from: testdata/also-not-real.txt
            """;
        var suite = Suite("demo", Case("fix-001-inert", "FIX-001, p0, in-process, gate, existing, cover, stage-h1, active", rawSteps: steps));

        GuardRules.ActiveFixtureCopiesExist([suite], _ => false).Should().BeEmpty();
    }

    [TestMethod]
    public void AFixtureCopiedInCleanupOrAPolledForStep_IsChecked()
    {
        var steps = """
                  - action: wait
                    forStep:
                      action: fixture.copy
                      from: testdata/polled-missing.txt
                      to: p.txt
                cleanup:
                  - action: fixture.copy
                    from: testdata/cleanup-missing.txt
                    to: c.txt
            """;
        var suite = Suite("demo", Case("fix-002-reach", "FIX-002, p0, in-process, gate, existing, cover, stage-h1, active", rawSteps: steps));

        GuardRules.ActiveFixtureCopiesExist([suite], _ => false)
            .Should().HaveCount(2)
            .And.Contain(e => e.Contains("'testdata/polled-missing.txt'"))
            .And.Contain(e => e.Contains("'testdata/cleanup-missing.txt'"));
    }

    [TestMethod]
    public void AClosedHarnessStageWithAPendingCase_IsReported()
    {
        var stages = Stages(Stage("stage-h1", "closed", "pr-40", owes: 2, provides: "engine.build"));
        var suite = Suite(
            "demo",
            Case("eng-001-on", "ENG-001, p0, in-process, gate, existing, cover, stage-h1, active", "engine.build") +
            Case("eng-002-off", "ENG-002, p0, in-process, gate, existing, cover, stage-h1, pending", "engine.build"));

        GuardRules.ClosedHarnessStagesHaveNoPendingCase([suite.Ledger], stages)
            .Should().ContainSingle().Which.Should().Contain("stage-h1").And.Contain("ENG-002").And.Contain("pr-40");
    }

    [TestMethod]
    [DataRow("closed", "pr-40", false)]
    [DataRow("open", null, false)]
    [DataRow("closed", null, true)]
    [DataRow("closed", "PR-40", true)]
    [DataRow("closed", "pr-", true)]
    [DataRow("open", "pr-40", true)]
    [DataRow("open", "garbage", true)]
    public void ClosedIn_MatchesPrNumber_IfAndOnlyIfTheStageIsClosed(string status, string? closedIn, bool violation)
    {
        var stages = Stages(Stage("stage-h1", status, closedIn, owes: 0, provides: "engine.build"));

        GuardRules.ClosedInMatchesStatus(stages).Should().HaveCount(violation ? 1 : 0);
    }

    [TestMethod]
    public void AnOpenStageWithAClosedIn_FailsTheGuard()
    {
        var stages = Stages(Stage("stage-h0", "open", "pr-12", owes: 0, provides: "case.begin, case.end"));

        GuardRules.Evaluate(Documents(stages)).Should().ContainSingle()
            .Which.Should().Contain("stage-h0").And.Contain("open").And.Contain("pr-12");
    }

    [TestMethod]
    public void TheSwitchOnRule_PassesWrappedProse_AndANamedFileFailsWithoutIt()
    {
        const string Rule = """
            Switch-on rule (HD-10): a PR completing `PG-NN` is a single closing candidate that flips every `stage-pg-NN` case to
            `active` with `suiterun ledger apply --activate stage-pg-NN --closed-in pr-<number>`, implements any stub those cases
            reach, closes `stage-pg-NN` in `tests/bdd/stages.yaml` in the same PR (the same command writes it), and merges only
            with the gate (and `acceptance-process` when a `ci-only` case is activated) green on the PR's head commit, as
            recorded in the PR body by `scripts/finalize-closing-pr.ps1 -Phase PreMerge` (D-13), with `closedIn` checked
            against the PR number (D-14). The same rule applies to the harness switch-on stages (`stage-hN`).
            """;
        var template = $"**What this PR does**:\n\n{Rule}\n\n**Release notes**:\n";

        GuardRules.SwitchOnRuleStated(".github/PULL_REQUEST_TEMPLATE.md", template).Should().BeEmpty();
        GuardRules.SwitchOnRuleStated(".github/PULL_REQUEST_TEMPLATE.md", template.Replace(Rule, string.Empty, StringComparison.Ordinal))
            .Should().HaveCount(GuardRules.SwitchOnRuleClauses.Count + GuardRules.SwitchOnRuleEvidenceClauses.Count)
            .And.OnlyContain(e => e.StartsWith(".github/PULL_REQUEST_TEMPLATE.md: ", StringComparison.Ordinal));
        GuardRules.SwitchOnRuleStated("CLAUDE.md", Rule.Replace("in the same PR", "in a later PR", StringComparison.Ordinal))
            .Should().ContainSingle().Which.Should().StartWith("CLAUDE.md: ").And.Contain("in the same PR");
        GuardRules.SwitchOnRuleStated("CLAUDE.md", Rule.Replace("against the PR number", "against the merge commit", StringComparison.Ordinal))
            .Should().ContainSingle().Which.Should().StartWith("CLAUDE.md: ").And.Contain("with closedIn checked against the PR number");
    }

    [TestMethod]
    public void AFinalizerMarkerInsideACodeSpan_IsReportedForThePrTemplate()
    {
        const string Template = ".github/PULL_REQUEST_TEMPLATE.md";
        const string Checklist = "- [ ] The evidence record is in this description, with the CI fields left as the one `gate-evidence` placeholder block (D-13)\n";

        GuardRules.NoFinalizerBodyMarker(Template, Checklist).Should().BeEmpty();
        GuardRules.NoFinalizerBodyMarker(Template, "- [ ] CI fields left as `<!-- gate-evidence:begin -->pending-ci<!-- gate-evidence:end -->`\n")
            .Should().Equal(
                $"{Template}: holds the finalize-closing-pr.ps1 body marker '<!-- gate-evidence:begin -->'; a closing PR body built from it would carry it twice (D-13)",
                $"{Template}: holds the finalize-closing-pr.ps1 body marker '<!-- gate-evidence:end -->'; a closing PR body built from it would carry it twice (D-13)");
        GuardRules.NoFinalizerBodyMarker(Template, "`<!-- budget-overrun-note:begin -->`")
            .Should().ContainSingle().Which.Should().Contain("budget-overrun-note:begin");
    }

    [TestMethod]
    public void AFinalizerMarkerRenamedInTheScript_IsReported()
    {
        const string Script = "scripts/finalize-closing-pr.ps1";
        const string Assignments = """
            $GateBegin = '<!-- gate-evidence:begin -->'
            $GateEnd = '<!-- gate-evidence:end -->'
            $NoteBegin = '<!-- budget-overrun-note:begin -->'
            $NoteEnd = '<!-- budget-overrun-note:end -->'
            """;

        GuardRules.FinalizerMarkersMatchScript(Script, Assignments.ReplaceLineEndings("\r\n")).Should().BeEmpty();
        GuardRules.FinalizerMarkersMatchScript(Script, Assignments.Replace("gate-evidence:end", "ci-evidence:end", StringComparison.Ordinal))
            .Should().Equal($"{Script}: $GateEnd is '<!-- ci-evidence:end -->' but GuardRules.FinalizerBodyMarkers expects '<!-- gate-evidence:end -->' (D-13)");
        GuardRules.FinalizerMarkersMatchScript(Script, Assignments.Replace("$NoteBegin", "$OverrunBegin", StringComparison.Ordinal))
            .Should().ContainSingle().Which.Should().Contain("$NoteBegin as a single-quoted literal 0 time(s)");
        GuardRules.FinalizerMarkersMatchScript(Script, $"{Assignments}\n$NoteEnd = '<!-- budget-overrun-note:end -->'")
            .Should().ContainSingle().Which.Should().Contain("$NoteEnd as a single-quoted literal 2 time(s)");
    }

    [TestMethod]
    public void HooksMustOpenAndCloseTheCase()
    {
        var suite = GuardSuite.Parse("demo", """
            suite: demo
            beforeEach:
              - action: core.noop
            tests:
              - name: dem-001-x
                tags: [DEM-001, p0, in-process, gate, existing, cover, stage-h0, pending]
                steps:
                  - action: core.noop
            """);

        GuardRules.SuiteHooks([suite]).Should().Equal(
            "demo: beforeEach must start with case.begin",
            "demo: afterEach must end with case.end");
    }

    [TestMethod]
    public void ActionSets_ReportAnActionMissingFromOneSet()
    {
        var all = new HashSet<string>(StringComparer.Ordinal) { "case.begin", "case.end" };
        var schema = new HashSet<string>(StringComparer.Ordinal) { "case.begin" };

        GuardRules.ActionSetsAgree(all, all, schema)
            .Should().Equal("action 'case.end' is missing from the schema (catalog, registrations list it)");
    }

    [TestMethod]
    public void IntegrationTestClasses_StayCiOnly()
    {
        var committed = GuardRules.TestClasses(typeof(GuardRulesTests).Assembly);
        TestClassShape[] inMemory =
        [
            new("FooIntegrationTests", ["slow"]),
            new("BarIntegrationTests", [GuardRules.CiOnly]),
            new("CiOnlyFilterCanaryTests", [GuardRules.CiOnly]),
            new("PlainTests", []),
        ];

        committed.Should().Contain(c => c.Name == "CiOnlyFilterCanaryTests");
        GuardRules.CiOnlyClasses(committed).Should().BeEmpty();
        GuardRules.CiOnlyClasses(inMemory).Should().ContainSingle().Which.Should().StartWith("FooIntegrationTests ");
    }

    [TestMethod]
    public void AParallelizeAttribute_IsReported()
    {
        GuardRules.NoParallelize("Gen", ["System.Runtime.CompilerServices.CompilationRelaxationsAttribute"]).Should().BeEmpty();
        GuardRules.NoParallelize("Gen", ["Microsoft.VisualStudio.TestTools.UnitTesting.ParallelizeAttribute"])
            .Should().ContainSingle().Which.Should().Contain("AD-12");
    }

    private static GuardDocuments Documents(StageLedger stages, params GuardSuite[] suites) => new()
    {
        Suites = suites,
        Stages = stages,
        CatalogActions = LifecycleActions,
        RegisteredActions = LifecycleActions,
        SchemaActions = LifecycleActions,
        ImplementedActions = LifecycleActions,
        PathExists = _ => true,
    };

    private static StageLedger Stages(params string[] entries) => StageLedger.Parse("stages:\n" + string.Concat(entries));

    private static string Stage(string id, string status, string? closedIn, int owes, string provides, string needs = "") => $"""
          - id: {id}
            kind: harness
            status: {status}
            closedIn: {closedIn ?? "null"}
            needs: [{needs}]
            owes: {owes}
            provides: [{provides}]

        """;

    private static GuardSuite Suite(string name, string tests, bool teardown = false, string prelude = "") =>
        GuardSuite.Parse(name, $"suite: {name}\n{prelude}{Hooks}{(teardown ? "teardown:\n  - action: core.noop\n" : string.Empty)}tests:\n{tests}");

    private static string Case(string name, string tags, string? action = null, string? rawSteps = null) =>
        $"  - name: {name}\n    tags: [{tags}]\n    steps:\n{(rawSteps is null ? $"      - action: {action}" : rawSteps)}\n";
}
