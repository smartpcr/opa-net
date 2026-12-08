// -----------------------------------------------------------------------
// <copyright file="LedgerTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Ledger;

/// <summary>
/// The ledger verb of Stage 1.3 (AD-6): tag parsing by vocabulary, the node-span rewrite that leaves every other byte
/// of a suite unchanged, stage derivation, the HC-26 preflight, and the committed suites and stages.yaml.
/// </summary>
[TestClass]
public sealed class LedgerTests
{
    private const string Stages = """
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
            status: closed
            closedIn: pr-2
            needs: [stage-h0]
            owes: 0
            provides: [fixture.workspace, fixture.copy, engine.build, engine.eval, engine.inspect]
          - id: stage-h2
            kind: harness
            status: open
            closedIn: null
            needs: [stage-h1]
            owes: 0
            provides: [conformance.run, golden.compare]
          - id: stage-h3
            kind: harness
            status: closed
            closedIn: pr-3
            needs: [stage-h1]
            owes: 0
            provides: [cli.run, bundle.write]
          - id: stage-h4
            kind: harness
            status: open
            closedIn: null
            needs: [stage-h1]
            owes: 0 # rewritten by apply
            provides: [host.start, host.request]
          - id: stage-h5
            kind: harness
            status: open
            closedIn: null
            needs: [stage-h3]
            owes: 0
            provides: [tool.run]
          - id: stage-h6
            kind: harness
            status: open
            closedIn: null
            needs: [stage-h1]
            owes: 0
            provides: []
            fixtures: [testdata/integration/]
          - id: stage-pg-19
            kind: product
            status: open
            closedIn: null
            needs: [stage-h3]
            owes: 0
            cases: [TST-001]
        """;

    private const string TotalRow = "Total";

    /// <summary>
    /// The cases whose rule-derived stage corrected the first version of table 7.1 in H0 (A-6), as (case ids, stage).
    /// The table now records the corrected stages; these pin each correction to its cause.
    /// </summary>
    private static readonly (string[] Cases, string Stage)[] ReconciledMoves =
    [
        (["DEP-010", "DEP-017"], "stage-h3"), // was one H3 and one H6; both use only H1/H3 actions and no integration fixture
        (["AUTH-013", "AUTH-014"], "stage-h6"), // was H2; both copy testdata/integration/authz, which only H6 vendors
        (["FUZ-005"], "stage-h3"), // was H5; bundle.write/bundle.read only, gate and in-process
    ];

    private static readonly IReadOnlySet<string> AllImplemented =
        new HashSet<string>(["case.begin", "case.end", "host.start", "cli.run", "conformance.run"], StringComparer.Ordinal);

    [TestMethod]
    public void TagSet_ClassifiesByVocabularyNotPosition()
    {
        var tags = TagSet.Parse(["PAR-003", "pending", "p1", "PAR-ENG-01", "E2E-P1-12", "cover", "in-process", "gate", "new", "stage-pg-20"]);

        tags.CatalogId.Should().Be("PAR-003");
        tags.Priority.Should().Be("p1");
        tags.ScenarioIds.Should().Equal("PAR-ENG-01", "E2E-P1-12");
        tags.Tiers.Should().Equal("in-process");
        tags.Gating.Should().Be("gate");
        tags.Coverage.Should().Equal("new");
        tags.Vote.Should().Be("cover", "the vote is found by vocabulary, not as the last tag");
        tags.Stages.Should().Equal("stage-pg-20");
        tags.Switches.Should().Equal("pending");
        tags.Validate("par-003-x", requireLedgerTags: true).Should().BeEmpty();
        TagSet.Classify("K8S-001").Should().Be(TagKind.CatalogId);
        TagSet.Classify("stage-h4").Should().Be(TagKind.Stage);
        TagSet.Classify("opanet").Should().Be(TagKind.Unknown);
    }

    [TestMethod]
    public void TagSet_ReportsBrokenCardinalities()
    {
        TagSet.Parse(["STO-001", "p0", "gate", "local-fs", "existing", "cover", "defer"]).Validate("sto-001-x", false)
            .Should().ContainSingle(e => e.Contains("vote", StringComparison.Ordinal));
        TagSet.Parse(["STO-001", "p0", "gate", "local-fs", "existing", "out", "pending", "stage-h1"]).Validate("sto-001-x", false)
            .Should().ContainSingle(e => e.Contains("must not carry a stage tag", StringComparison.Ordinal));
        TagSet.Parse(["STO-001", "p0", "gate", "local-fs", "existing", "cover"]).Validate("sto-001-x", requireLedgerTags: true)
            .Should().HaveCount(2, "the switch and the stage tag are both missing");
        TagSet.Parse(["STO-001", "p0", "gate", "local-fs", "existing", "cover"]).Validate("sto-002-x", false)
            .Should().ContainSingle(e => e.Contains("prefix", StringComparison.Ordinal));
    }

    [TestMethod]
    public void Rewrite_PreservesEveryOtherByte()
    {
        var suite = string.Join(
            "\r\n",
            "# leading comment, kept",
            "suite: sample",
            "tests:",
            "  - name: sto-001-first # trailing comment",
            "    tags: [STO-001, p0, E2E-P1-01, local-fs, gate, existing,",
            "      cover]   # wrapped flow sequence",
            "    steps:",
            "      - given: a workspace",
            "        action: fixture.workspace",
            "      - action: engine.build",
            "  - name: sto-002-second",
            "    tags: [STO-002, p1, in-process, gate, existing, out]",
            "    steps:",
            "      - action: host.start",
            string.Empty);
        var ledger = StageLedger.Parse(Stages);
        var parsed = LedgerSuite.Parse("sample", suite);
        var first = parsed.Cases[0].TagsSpan;
        var second = parsed.Cases[1].TagsSpan;

        var errors = new List<string>();
        var rewritten = LedgerRules.Rewrite(parsed, ledger, errors);

        errors.Should().BeEmpty();
        var firstGrowth = ", pending, stage-h1".Length;
        rewritten[..first.Start].Should().Be(suite[..first.Start]);
        rewritten.Substring(first.Start, first.End - first.Start + firstGrowth)
            .Should().Be("[STO-001, p0, E2E-P1-01, local-fs, gate, existing,\r\n      cover, pending, stage-h1]");
        rewritten[(first.End + firstGrowth)..(second.Start + firstGrowth)].Should().Be(suite[first.End..second.Start]);
        rewritten.Substring(second.Start + firstGrowth).Should().Be(suite[second.Start..].Replace("out]", "out, pending]", StringComparison.Ordinal));
        LedgerRules.Rewrite(LedgerSuite.Parse("sample", rewritten), ledger, errors).Should().Be(rewritten, "apply is idempotent");
    }

    [TestMethod]
    public void Rewrite_MovesAWrongStageTagInPlaceAndDropsOneFromAnOutCase()
    {
        const string Suite = """
            tests:
              - name: sto-001-a
                tags: [STO-001, p0, local-fs, gate, existing, cover, active, stage-h4]
                steps:
                  - action: engine.build
              - name: sto-002-b
                tags: [STO-002, p0, local-fs, gate, existing, out, pending, stage-h1]
                steps:
                  - action: engine.build
            """;
        var errors = new List<string>();

        var rewritten = LedgerRules.Rewrite(LedgerSuite.Parse("s", Suite), StageLedger.Parse(Stages), errors);

        errors.Should().BeEmpty();
        rewritten.Should().Be(Suite
            .Replace("cover, active, stage-h4]", "cover, active, stage-h1]", StringComparison.Ordinal)
            .Replace("out, pending, stage-h1]", "out, pending]", StringComparison.Ordinal));
    }

    [TestMethod]
    public void Derive_FollowsTheLatestProvider()
    {
        var ledger = StageLedger.Parse(Stages);

        Derive(ledger, "cover", "gate", "engine.build", "golden.compare", "cli.run").Should().Be("stage-h3");
        Derive(ledger, "merge", "ci-only", "engine.build", "engine.eval").Should().Be("stage-h5", "a ci-only case is no earlier than H5 (HC-21)");
        Derive(ledger, "cover", "gate", "core.noop", "wait").Should().Be("stage-h0");
        Derive(ledger, "defer", "gate", "cli.run").Should().BeNull("Defer and Out cases get no stage tag");
        Derive(ledger, "cover", "gate", "fixture.copy\n        from: testdata/integration/authz").Should().Be("stage-h6");
        LedgerRules.Derive(Case("TST-001", "cover", "gate", "cli.run"), ledger).StageId.Should().Be("stage-pg-19");
        LedgerRules.Derive(Case("STO-001", "cover", "gate", "server.start"), ledger).Errors
            .Should().ContainSingle(e => e.Contains("server.start", StringComparison.Ordinal));
    }

    [TestMethod]
    public void Preflight_ExemptsOnlyTheStageUnderClosure()
    {
        var suites = new[] { LedgerSuite.Parse("s", Suite(("STO-001", "cover", "gate", ["host.start", "cli.run", "conformance.run"], "stage-h4"))) };
        var ledger = StageLedger.Parse(Stages);

        var assumed = LedgerReport.Preflight(suites, ledger, "stage-h4", assumeClosed: true, AllImplemented);
        var committed = LedgerReport.Preflight(suites, ledger, "stage-h4", assumeClosed: false, AllImplemented);

        assumed.Should().ContainSingle().Which.Should().Match<PreflightViolation>(v =>
            v.Action == "conformance.run" && v.Reason == PreflightViolation.ProviderOpen && v.Provider == "stage-h2");
        committed.Select(v => (v.Action, v.Provider)).Should().BeEquivalentTo([("conformance.run", "stage-h2"), ("host.start", "stage-h4")]);
        LedgerReport.Preflight(suites, ledger, "stage-h4", true, new HashSet<string>(["case.begin", "cli.run", "conformance.run"]))
            .Should().Contain(v => v.Action == "host.start" && v.Reason == PreflightViolation.NotImplemented);
    }

    [TestMethod]
    public void Preflight_CountsRuntimeActionsAsImplementedButKeepsProviderAndUnknownChecks()
    {
        var suites = new[] { LedgerSuite.Parse("s", Suite(("STO-001", "cover", "gate", ["engine.build", "core.noop", "wait"], "stage-h1"))) };
        var implemented = new HashSet<string>(["case.begin", "engine.build"], StringComparer.Ordinal);

        LedgerReport.RuntimeActions.Should().Contain(["core.noop", "core.set", "wait"]).And.NotContain("case.begin");
        LedgerReport.Preflight(suites, StageLedger.Parse(Stages), "stage-h1", false, implemented)
            .Should().BeEmpty("core.* and wait are implemented by the runtime and H0 is closed");
        LedgerReport.Preflight(suites, StageLedger.Parse(WithStatus(Stages, "stage-h0", "open")), "stage-h1", false, implemented)
            .Select(v => (v.Action, v.Reason, v.Provider))
            .Should().BeEquivalentTo([
                ("case.begin", PreflightViolation.ProviderOpen, "stage-h0"),
                ("core.noop", PreflightViolation.ProviderOpen, "stage-h0"),
                ("wait", PreflightViolation.ProviderOpen, "stage-h0"),
            ]);

        var unknown = new[] { LedgerSuite.Parse("s", Suite(("STO-001", "cover", "gate", ["core.bogus", "nope.run"], "stage-h1"))) };
        LedgerReport.Preflight(unknown, StageLedger.Parse(Stages), "stage-h1", false, implemented)
            .Select(v => (v.Action, v.Reason))
            .Should().BeEquivalentTo([
                ("core.bogus", PreflightViolation.NotImplemented),
                ("nope.run", PreflightViolation.NotImplemented),
                ("nope.run", PreflightViolation.NoProvider),
            ]);
    }

    [TestMethod]
    public void SuiteSetupTeardownAndMetaSteps_AreDependenciesOfEveryCase()
    {
        const string Suite = """
            suite: s
            metaSteps:
              - name: start-host
                steps:
                  - action: host.request
            setup:
              - action: cli.run
            beforeEach:
              - action: case.begin
            teardown:
              - action: core.noop
            tests:
              - name: sto-001-x
                tags: [STO-001, p0, in-process, gate, existing, cover, pending, stage-h1]
                steps:
                  - action: engine.build
              - name: sto-002-x
                tags: [STO-002, p0, in-process, gate, existing, cover, pending, stage-h3]
                steps:
                  - meta: start-host
            """;
        var ledger = StageLedger.Parse(WithStatus(Stages, "stage-h3", "open"));
        var suites = new[] { LedgerSuite.Parse("s", Suite) };
        var first = suites[0].Cases[0];

        first.AllActions.Should().BeEquivalentTo(["cli.run", "case.begin", "core.noop", "engine.build"]);
        suites[0].Cases[1].Actions.Should().Equal("host.request");
        LedgerRules.Derive(first, ledger).StageId.Should().Be("stage-h3", "the suite setup runs cli.run before the case");
        LedgerRules.Derive(suites[0].Cases[1], ledger).StageId.Should().Be("stage-h4", "the meta step runs host.request");
        LedgerReport.Preflight(suites, ledger, "stage-h1", false, AllImplemented.Union(["engine.build"]).ToHashSet())
            .Should().ContainSingle().Which.Should().Match<PreflightViolation>(v =>
                v.Action == "cli.run" && v.Reason == PreflightViolation.ProviderOpen && v.Provider == "stage-h3");
        LedgerReport.Check(suites, ledger).Should().Contain(e => e.Contains("tagged stage-h1 but derives stage-h3", StringComparison.Ordinal));

        var undefined = Suite.Replace("- meta: start-host", "- meta: missing", StringComparison.Ordinal);
        FluentActions.Invoking(() => LedgerSuite.Parse("s", undefined))
            .Should().Throw<FormatException>().WithMessage("*meta step 'missing' is not defined*");
    }

    [TestMethod]
    public void Check_ReportsActionsAndCatalogIdsClaimedByTwoStages()
    {
        const string SecondProduct = """

              - id: stage-pg-20
                kind: product
                status: open
                closedIn: null
                needs: [stage-h3]
                owes: 0
                cases: [CLI-009, TST-001]
            """;
        var stages = Stages
            .Replace("engine.build, engine.eval, engine.inspect]", "engine.*]", StringComparison.Ordinal)
            .Replace("provides: [host.start, host.request]", "provides: [host.start, host.request, engine.evalMany]", StringComparison.Ordinal)
            + SecondProduct;

        LedgerReport.Check([], StageLedger.Parse(Stages)).Should().BeEmpty();
        LedgerReport.Check([], StageLedger.Parse(stages)).Should().BeEquivalentTo([
            "stages.yaml: 'engine.evalMany' is provided by both stage-h1 and stage-h4; HC-26 needs one provider stage per action",
            "stages.yaml: TST-001 is listed under more than one product stage: stage-pg-19, stage-pg-20",
        ]);
    }

    [TestMethod]
    public void Command_ReportAssumeClosed_ExitsWithTheViolations()
    {
        var directory = Directory.CreateTempSubdirectory("opanet-ledger-");
        try
        {
            var suites = Directory.CreateDirectory(Path.Combine(directory.FullName, "suites"));
            File.WriteAllText(Path.Combine(suites.FullName, "01-s.yml"), Suite(("STO-001", "cover", "gate", ["host.start", "cli.run"], "stage-h4")));
            var stages = Path.Combine(directory.FullName, "stages.yaml");
            File.WriteAllText(stages, Stages);
            string[] args = ["report", "--suites", suites.FullName, "--stages", stages, "--stage", "stage-h4"];

            var output = new StringWriter();
            var assumed = LedgerCommand.Run([.. args, "--assume-closed"], output, new StringWriter(), AllImplemented);
            var committed = LedgerCommand.Run(args, new StringWriter(), new StringWriter(), AllImplemented);

            assumed.Should().Be(LedgerCommand.Success, output.ToString());
            committed.Should().Be(LedgerCommand.Violations);
            LedgerCommand.Run(["report", "--assume-closed", "--suites", suites.FullName, "--stages", stages], TextWriter.Null, TextWriter.Null)
                .Should().Be(LedgerCommand.Violations, "--assume-closed needs --stage");
            LedgerCommand.Run(["bogus"], TextWriter.Null, TextWriter.Null).Should().Be(LedgerCommand.Usage);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void Owes_IsRewrittenInPlace()
    {
        var ledger = StageLedger.Parse(Stages);

        var text = ledger.WithOwes(new Dictionary<string, int> { ["stage-h4"] = 40, ["stage-pg-19"] = 21 });

        var reread = StageLedger.Parse(text);
        reread.Find("stage-h4")!.Owes.Should().Be(40);
        reread.Find("stage-pg-19")!.Owes.Should().Be(21);
        reread.Stages.Where(s => s.Id is not ("stage-h4" or "stage-pg-19")).Should().OnlyContain(s => s.Owes == 0);
        text.Replace("owes: 40 #", "owes: 0 #", StringComparison.Ordinal).Replace("owes: 21", "owes: 0", StringComparison.Ordinal)
            .Should().Be(Stages, "only the owes scalars change");
    }

    [TestMethod]
    public void CommittedSuites_CarryWellFormedLedgerTags()
    {
        var (suites, ledger) = LoadRepository();

        suites.Should().HaveCount(30);
        suites.Sum(s => s.Cases.Count).Should().Be(691);
        foreach (var testCase in suites.SelectMany(s => s.Cases))
        {
            var tags = testCase.Tags;
            tags.Validate(testCase.Name, requireLedgerTags: true).Should().BeEmpty($"{testCase.Suite}/{testCase.Name}");
            tags.Switches.Should().Equal([TagSet.Pending], $"{testCase.Name} is not switched on before its stage closes");
            tags.Stages.Should().HaveCount(tags.OwesStage ? 1 : 0, testCase.Name);
        }

        LedgerReport.Check(suites, ledger).Should().BeEmpty("ledger check passes on the committed tree");
    }

    [TestMethod]
    public void OwedCounts_MirrorTheSourcePlanLedger()
    {
        var (suites, ledger) = LoadRepository();
        var counts = LedgerReport.StageCounts(suites);
        var table = LoadSourcePlanTable71();

        ledger.Stages.Should().OnlyContain(s => s.Owes == counts.GetValueOrDefault(s.Id), "owes equals the tag-derived count");

        var all = suites.SelectMany(s => s.Cases).ToArray();
        foreach (var (cases, stage) in ReconciledMoves)
        {
            all.Where(c => cases.Contains(c.Tags.CatalogId)).Select(c => c.Tags.Stages.Single())
                .Should().Equal(Enumerable.Repeat(stage, cases.Length), $"{string.Join("/", cases)} derive {stage} (A-6)");
        }

        var rows = LedgerReport.Count(suites);
        table.Select(r => r.Suite).Should().Equal([.. rows.Select(r => r.Suite), TotalRow], "table 7.1 has one row per suite, in suite order, then the total");
        foreach (var (suite, cells) in table)
        {
            cells[^1].Should().Be(cells[..^1].Sum(), $"the 7.1 {suite} row adds up to its Total cell");
        }

        var totals = table[^1].Cells;
        for (var c = 0; c < totals.Length; c++)
        {
            totals[c].Should().Be(table.SkipLast(1).Sum(r => r.Cells[c]), $"the 7.1 total row adds up column {c + 1}");
        }

        for (var i = 0; i < rows.Count; i++)
        {
            var columns = rows[i].Columns;
            int[] actual =
            [
                .. Enumerable.Range(1, 6).Select(h => columns.GetValueOrDefault($"stage-h{h}")),
                columns.Where(c => c.Key.StartsWith("stage-pg-", StringComparison.Ordinal)).Sum(c => c.Value),
                columns.GetValueOrDefault(LedgerReport.Defer),
                columns.GetValueOrDefault(LedgerReport.Out),
            ];
            actual.Should().Equal(table[i].Cells[..^1], $"{rows[i].Suite} matches table 7.1");
        }

        Enumerable.Range(1, 6).Select(h => counts.GetValueOrDefault($"stage-h{h}")).Should().Equal(totals[..6], "stages.yaml owes the 7.1 harness totals");
        counts.Where(c => c.Key.StartsWith("stage-pg-", StringComparison.Ordinal)).Sum(c => c.Value)
            .Should().Be(totals[6], "the product stages owe the 7.1 product total");
    }

    /// <summary>
    /// Reads table 7.1 of docs/test-scenarios/implementation.md: per suite row (named by its suite link) and the total
    /// row, the H1 to H6, product, Defer, Out and Total cells.
    /// </summary>
    private static List<(string Suite, int[] Cells)> LoadSourcePlanTable71()
    {
        var root = AcceptanceRun.FindRepositoryRoot(AppContext.BaseDirectory);
        var lines = File.ReadAllLines(Path.Combine(root, "docs", "test-scenarios", "implementation.md"));
        var start = Array.FindIndex(lines, l => l.StartsWith("### 7.1 ", StringComparison.Ordinal));
        start.Should().BeGreaterThanOrEqualTo(0, "the source plan has a section 7.1");

        var rows = new List<(string, int[])>();
        for (var i = start + 1; i < lines.Length && !lines[i].StartsWith('#'); i++)
        {
            var line = lines[i].Trim();
            if (!line.StartsWith("| [", StringComparison.Ordinal) && !line.StartsWith("| **Total**", StringComparison.Ordinal))
            {
                continue;
            }

            var cells = line.Trim('|').Split('|').Select(c => c.Trim().Trim('*')).ToArray();
            var suite = cells[0] == TotalRow
                ? TotalRow
                : Path.GetFileNameWithoutExtension(cells[0][(cells[0].IndexOf("](", StringComparison.Ordinal) + 2)..^1]);
            rows.Add((suite, [.. cells[1..].Select(c => int.Parse(c, System.Globalization.CultureInfo.InvariantCulture))]));
        }

        rows.Should().OnlyContain(r => r.Item2.Length == 10, "each 7.1 row has nine count columns and a total");
        return rows;
    }

    private static string? Derive(StageLedger ledger, string vote, string gating, params string[] actions) =>
        LedgerRules.Derive(Case("STO-001", vote, gating, actions), ledger).StageId;

    /// <summary>Returns <paramref name="stages"/> with the <c>status</c> of <paramref name="stageId"/> replaced.</summary>
    private static string WithStatus(string stages, string stageId, string status)
    {
        var lines = stages.Split('\n');
        var start = Array.FindIndex(lines, l => l.TrimEnd('\r').EndsWith($"- id: {stageId}", StringComparison.Ordinal));
        var line = Array.FindIndex(lines, start, l => l.TrimStart().StartsWith("status:", StringComparison.Ordinal));
        lines[line] = lines[line][..(lines[line].IndexOf("status:", StringComparison.Ordinal) + "status: ".Length)]
            + status + (lines[line].EndsWith('\r') ? "\r" : string.Empty);
        return string.Join('\n', lines);
    }

    private static LedgerCase Case(string id, string vote, string gating, params string[] actions) =>
        LedgerSuite.Parse("s", Suite((id, vote, gating, actions, null))).Cases[0];

    private static string Suite(params (string Id, string Vote, string Gating, string[] Actions, string? Stage)[] cases)
    {
        var text = new System.Text.StringBuilder("suite: s\nbeforeEach:\n  - action: case.begin\ntests:\n");
        foreach (var (id, vote, gating, actions, stage) in cases)
        {
            text.Append($"  - name: {id.ToLowerInvariant()}-x\n");
            text.Append($"    tags: [{id}, p0, in-process, {gating}, existing, {vote}{(stage is null ? string.Empty : $", pending, {stage}")}]\n");
            text.Append("    steps:\n");
            foreach (var action in actions)
            {
                text.Append($"      - action: {action}\n");
            }
        }

        return text.ToString();
    }

    private static (LedgerSuite[] Suites, StageLedger Ledger) LoadRepository()
    {
        var root = AcceptanceRun.FindRepositoryRoot(AppContext.BaseDirectory);
        var bdd = Path.Combine(root, "tests", "bdd");
        var suites = Directory.GetFiles(Path.Combine(bdd, "suites"), "*.yml")
            .Order(StringComparer.Ordinal)
            .Select(LedgerSuite.Load)
            .ToArray();
        return (suites, StageLedger.Load(Path.Combine(bdd, "stages.yaml")));
    }
}
