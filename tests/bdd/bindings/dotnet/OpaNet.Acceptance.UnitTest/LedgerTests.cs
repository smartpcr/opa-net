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
using OpaNet.TestFixtures;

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

    /// <summary>The name suffix of the out case that holds the gated part of a split case (ID-10).</summary>
    private const string SplitOutSuffix = "-scope-gated";

    /// <summary>
    /// The cases whose rule-derived stage corrected the first version of table 7.1 in H0 (A-6), as (case ids, stage).
    /// The table now records the corrected stages; these pin each correction to its cause.
    /// </summary>
    private static readonly (string[] Cases, string Stage)[] ReconciledMoves =
    [
        (["DEP-010", "DEP-017"], "stage-h3"), // was one H3 and one H6; both use only H1/H3 actions and no integration fixture
        (["AUTH-013", "AUTH-014"], "stage-pg-06"), // was H2, then H6 (both copy testdata/integration/authz); HC-23 (Stage 7.4, D-49 (b) answer A): the authz workload's regex.match is not a builtin yet
        (["FUZ-005"], "stage-h3"), // was H5; bundle.write/bundle.read only, gate and in-process
        (["SEC-027"], "stage-pg-17"), // HC-23 (Stage 2.4, D-17 (d)): no facade TimeProvider seam
        (["CMP-014"], "stage-pg-06"), // HC-23 (Stage 2.4): no glob.match builtin
        (["EVA-007"], "stage-pg-14"), // HC-23 (Stage 2.4): conflict error lacks upstream's value listing
        (["BLT-016"], "stage-pg-04"), // HC-23 (Stage 3.5): no base64.is_valid builtin
        (["REGO-026"], "stage-pg-07"), // HC-23 (Stage 3.5): no units.parse_bytes builtin
        (["REGO-023"], "stage-pg-14"), // HC-23 (Stage 3.5): the evaluator does not narrow candidates by the rule index
        (["CMP-020"], "stage-pg-21"), // HC-23 (Stage 3.5, D-29 (c)): template strings rejected with OpaNet's text
        (["CMP-006"], "stage-pg-20"), // HC-23 (Stage 4.4, D-29 (b5)): check --format json has no structured type-error details
    ];

    private static readonly IReadOnlySet<string> AllImplemented =
        new HashSet<string>(["case.begin", "case.end", "host.start", "cli.run", "conformance.run"], StringComparer.Ordinal);

    /// <summary>
    /// The 17 Cover/Merge cases split in H0 (ID-10, IS-H0-5, PF-4.0) and the stage each in-scope remainder owes
    /// (tech-spec 3.3): the harness stage its remaining actions derive, or PG-21 for the two signing remainders
    /// (BND-026, SEC-015).
    /// Stage 4.4 moved three H3 remainders under HC-23 to the product stage that owns the missing feature: BND-010 to
    /// PG-21 (D-23 (a): <c>opanet build</c> has no <c>--revision</c>), OBS-019 to PG-18 (D-36: <c>opanet eval</c> has no
    /// <c>--explain</c>) and CMP-024 to PG-17 (D-36: the evaluation options cannot disable optimisations).
    /// Stage 5.6 moved the H4 remainder DEP-016 to PG-18 (<c>opanet eval</c> has no <c>-I/--stdin-input</c>).
    /// WASM-013, the 18th mixed case, had nothing in scope left and went back to the vote as one out case.
    /// </summary>
    private static readonly (string Id, string Stage)[] SplitCases =
    [
        ("POL-006", "stage-h1"), ("POL-007", "stage-h1"), ("POL-012", "stage-h1"), ("SDK-014", "stage-h1"),
        ("DAT-017", "stage-h3"), ("OBS-019", "stage-pg-18"), ("CMP-024", "stage-pg-17"), ("BND-010", "stage-pg-21"),
        ("POL-001", "stage-h4"), ("POL-002", "stage-h4"), ("POL-004", "stage-h4"), ("POL-005", "stage-h4"),
        ("POL-010", "stage-h4"), ("POL-011", "stage-h4"), ("DEP-016", "stage-pg-18"),
        ("BND-026", "stage-pg-21"), ("SEC-015", "stage-pg-21"),
    ];

    /// <summary>The scope-gated product stages whose cases were split; they owe and switch on nothing after H0.</summary>
    private static readonly string[] SplitProductStages = ["stage-pg-25", "stage-pg-28", "stage-pg-29", "stage-pg-32"];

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

    // Stage 7.4 (D-49 (b) answer A): a case moved to a product stage derives that stage from its catalog id, so the
    // harness stage vendoring the fixtures it copies must be a declared need, or --reopen cannot see the dependency.
    [TestMethod]
    public void Check_ReportsAProductStageThatDoesNotNeedTheStageVendoringItsFixtures()
    {
        var suites = new[]
        {
            LedgerSuite.Parse("s", Suite(("TST-001", "cover", "gate", ["fixture.copy\n        from: testdata/integration/authz"], "stage-pg-19"))),
        };
        static IEnumerable<string> FixtureErrors(IReadOnlyList<LedgerSuite> suites, string stages) =>
            LedgerReport.Check(suites, StageLedger.Parse(stages)).Where(e => e.Contains("vendors", StringComparison.Ordinal));

        var needing = Stages.ReplaceLineEndings("\n")
            .Replace("needs: [stage-h3]\n    owes: 0\n    cases:", "needs: [stage-h3, stage-h6]\n    owes: 0\n    cases:", StringComparison.Ordinal);

        FixtureErrors(suites, Stages).Should().Equal(
            "s: tst-001-x: uses testdata/integration/, which stage-h6 vendors, but stage-pg-19 does not need stage-h6");
        StageLedger.Parse(needing).Find("stage-pg-19")!.Needs.Should().Equal("stage-h3", "stage-h6");
        FixtureErrors(suites, needing).Should().BeEmpty();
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
        suites.Sum(s => s.Cases.Count).Should().Be(708);
        foreach (var testCase in suites.SelectMany(s => s.Cases))
        {
            var tags = testCase.Tags;
            tags.Validate(testCase.Name, requireLedgerTags: true).Should().BeEmpty($"{testCase.Suite}/{testCase.Name}");
            var closed = tags.Stages.Count == 1 && ledger.Find(tags.Stages[0])?.IsClosed == true;
            tags.Switches.Should().Equal([closed ? TagSet.Active : TagSet.Pending], $"{testCase.Name} is switched on exactly when its stage closes");
            tags.Stages.Should().HaveCount(tags.OwesStage ? 1 : 0, testCase.Name);
        }

        LedgerReport.Check(suites, ledger).Should().BeEmpty("ledger check passes on the committed tree");
    }

    [TestMethod]
    public void StageH2GoldenCompareNames_ResolveInTheEmbeddedGoldenSet()
    {
        var root = AcceptanceRun.FindRepositoryRoot(AppContext.BaseDirectory);
        var refs = Directory.GetFiles(Path.Combine(root, "tests", "bdd", "suites"), "*.yml")
            .Order(StringComparer.Ordinal)
            .Select(path => GuardSuite.Parse(Path.GetFileNameWithoutExtension(path), File.ReadAllText(path)))
            .SelectMany(suite => GuardRules.GoldenCompareRefs(suite, c => c.Tags.Stages.Contains("stage-h2", StringComparer.Ordinal)))
            .ToArray();
        var assembly = typeof(LedgerTests).Assembly;
        var sidecars = assembly.GetManifestResourceNames().ToHashSet(StringComparer.Ordinal);
        var sets = new Dictionary<string, GoldenSet>(StringComparer.Ordinal);
        var missing = new List<string>();

        foreach (var golden in refs)
        {
            var where = $"{golden.Case.Suite}: {golden.Case.Name}: {golden.Step}: golden.compare kind '{golden.Kind}' name '{golden.Name}'";
            if (!sidecars.Contains($"{EmbeddedCorpus.GoldensPrefix}{golden.Kind}.meta.json"))
            {
                missing.Add($"{where}: no embedded {golden.Kind}.meta.json");
                continue;
            }

            if (!sets.TryGetValue(golden.Kind, out var set))
            {
                set = sets[golden.Kind] = GoldenSet.Load(assembly, golden.Kind);
                set.AssertNotStale();
            }

            if (!set.Goldens.ContainsKey(golden.Name) || set.Sidecar.InputsOf(golden.Name) is null)
            {
                missing.Add($"{where}: not in the embedded {golden.Kind} goldens");
            }
        }

        refs.Select(r => r.Kind).Distinct().Should().BeEquivalentTo(["parse", "fmt"], "the stage-h2 cases compare these kinds (CMP-020's capabilities compare moved to stage-pg-21)");
        missing.Should().BeEmpty("every golden a stage-h2 case compares is committed (Stage 3.4)");
    }

    [TestMethod]
    public void CliGoldenPending_RowsNameASuiteCaseOfAnOpenStage()
    {
        var (suites, ledger) = LoadRepository();
        var root = AcceptanceRun.FindRepositoryRoot(AppContext.BaseDirectory);
        var pending = File.ReadAllText(Path.Combine(root, "tests", "OpaNet.Cli.Tests", "cli-golden-pending.json"));
        var cases = suites.SelectMany(s => s.Cases)
            .GroupBy(c => c.Name, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlySet<string>)g.SelectMany(c => c.Tags.Stages).ToHashSet(StringComparer.Ordinal),
                StringComparer.Ordinal);

        CliGoldenPendingProblems(pending, cases, ledger).Should()
            .BeEmpty("a closing candidate cannot close a stage a cli-golden-pending.json row still names (D-31 (b))");

        var fixtureCases = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal)
        {
            ["par-009-parse-reserved-keywords"] = new HashSet<string>(["stage-h2"], StringComparer.Ordinal),
            ["par-010-closed"] = new HashSet<string>(["stage-h1"], StringComparer.Ordinal),
            ["par-011-unknown"] = new HashSet<string>(["stage-pg-99"], StringComparer.Ordinal),
        };
        var fixture = """
            {"pending": [
              {"golden": "open.json", "case": "par-009-parse-reserved-keywords", "stage": "stage-h2", "reason": "r"},
              {"golden": "unknown-case.json", "case": "par-999-no-such-case", "stage": "stage-h2", "reason": "r"},
              {"golden": "closed-stage.json", "case": "par-010-closed", "stage": "stage-h1", "reason": "r"},
              {"golden": "unknown-stage.json", "case": "par-011-unknown", "stage": "stage-pg-99", "reason": "r"},
              {"golden": "foreign-stage.json", "case": "par-009-parse-reserved-keywords", "stage": "stage-h4", "reason": "r"}
            ]}
            """;

        CliGoldenPendingProblems(fixture, fixtureCases, StageLedger.Parse(Stages)).Should().Equal(
            "unknown-case.json: case 'par-999-no-such-case' is not a case name in tests/bdd/suites",
            "closed-stage.json: stage 'stage-h1' is closed",
            "unknown-stage.json: stage 'stage-pg-99' is not in tests/bdd/stages.yaml",
            "foreign-stage.json: stage 'stage-h4' is not a stage tag of case 'par-009-parse-reserved-keywords'");
        CliGoldenPendingProblems("""{"pending": []}""", fixtureCases, StageLedger.Parse(Stages)).Should().BeEmpty("an empty list is valid (D-31 (d))");
    }

    [TestMethod]
    public void GoldenCompareRefs_ExpandRowsAndMetaSteps()
    {
        const string text = """
            suite: s
            metaSteps:
              - name: compare-fmt
                params:
                  - name: golden
                steps:
                  - action: golden.compare
                    kind: fmt
                    name: ${param.golden}
            tests:
              - name: sto-001-x
                tags: [STO-001, p0, in-process, gate, existing, cover, pending, stage-h2]
                examples:
                  - golden: a.json
                  - golden: b.json
                steps:
                  - action: golden.compare
                    kind: parse
                    name: ${row.golden}
                  - meta: compare-fmt
                    with:
                      golden: c.rego
              - name: sto-002-x
                tags: [STO-002, p0, in-process, gate, existing, cover, pending, stage-h3]
                steps:
                  - action: golden.compare
                    kind: cli
                    name: d.json
            """;
        var suite = GuardSuite.Parse("s", text);

        var refs = GuardRules.GoldenCompareRefs(suite, c => c.Tags.Stages.Contains("stage-h2", StringComparer.Ordinal));

        refs.Select(r => (r.Step, r.Kind, r.Name)).Should().Equal(
            ("steps[0]", "parse", "a.json"),
            ("steps[1] > meta compare-fmt steps[0]", "fmt", "c.rego"),
            ("steps[0]", "parse", "b.json"));
        refs.Should().OnlyContain(r => r.Case.Name == "sto-001-x");
    }

    [TestMethod]
    public void SplitRemainders_UseNoOutOfScopeActionAndOweTheirStage()
    {
        var (suites, ledger) = LoadRepository();
        var all = suites.SelectMany(s => s.Cases).ToArray();

        foreach (var (id, stage) in SplitCases)
        {
            var remainder = all.Should().ContainSingle(c => c.Tags.CatalogId == id && !c.Name.EndsWith(SplitOutSuffix, StringComparison.Ordinal), id)
                .Subject;
            remainder.Tags.Vote.Should().BeOneOf(["cover", "merge"], $"{id}'s remainder keeps its vote");
            remainder.AllActions.Should().NotContain(a => IsOutOfScopeAction(a), $"{id}'s remainder holds no gated step (IS-H0-5)");
            remainder.Tags.Coverage.Should().NotContain("scope-gated", $"{id}'s gated part moved to its out case");
            remainder.Tags.Stages.Should().Equal([stage], $"{id}'s remainder carries exactly the tech-spec 3.3 stage");
            LedgerRules.Derive(remainder, ledger).StageId.Should().Be(stage, $"{id}'s stage is the rule-derived one");
        }

        ledger.Stages.Where(s => SplitProductStages.Contains(s.Id)).Should()
            .HaveCount(SplitProductStages.Length).And
            .OnlyContain(s => s.Owes == 0 && s.Cases.Count == 0, "the scope-gated product stages own no remainder");
        ledger.Stages.Single(s => s.Id == "stage-pg-21").Cases.Should().Contain(["BND-026", "SEC-015"]);
    }

    [TestMethod]
    public void SplitOutCases_AreOutUnstagedPendingAndSkipFirst()
    {
        var (suites, _) = LoadRepository();
        var all = suites.SelectMany(s => s.Cases).ToArray();
        var created = all.Where(c => c.Name.EndsWith(SplitOutSuffix, StringComparison.Ordinal)).ToArray();

        created.Select(c => c.Tags.CatalogId).Should().BeEquivalentTo(SplitCases.Select(s => s.Id), "the split created one out case per split id");
        foreach (var gated in created)
        {
            var remainderName = gated.Name[..^SplitOutSuffix.Length];
            all.Should().ContainSingle(c => c.Name == remainderName && c.Suite == gated.Suite, $"{gated.Name} follows its remainder");
            gated.Tags.Vote.Should().Be(LedgerReport.Out, gated.Name);
            gated.Tags.Stages.Should().BeEmpty($"{gated.Name} is owed by no stage");
            gated.Tags.Switches.Should().Equal([TagSet.Pending], gated.Name);
            gated.Tags.Coverage.Should().Contain("scope-gated", gated.Name);
            gated.Actions.Should().NotBeEmpty().And.StartWith(["core.skip"], $"{gated.Name} skips first, citing ID-10");
            gated.Actions.Should().OnlyContain(a => a.StartsWith("core.", StringComparison.Ordinal), $"{gated.Name} only skips and narrates");
        }
    }

    [TestMethod]
    public void SplitLedgerTotals_MatchStagesYaml()
    {
        var (suites, ledger) = LoadRepository();
        var counts = LedgerReport.StageCounts(suites);
        var votes = suites.SelectMany(s => s.Cases).GroupBy(c => c.Tags.Vote).ToDictionary(g => g.Key!, g => g.Count());

        var harness = ledger.Stages.Where(s => s.IsHarness).ToArray();
        harness.Sum(s => s.Owes).Should().Be(183, "205 after the split (tech-spec 3.3), less the three Stage 2.4, four Stage 3.5, seven Stage 4.4, five Stage 5.6, one Stage 6.9 and two Stage 7.4 HC-23 moves");
        harness.Sum(s => counts.GetValueOrDefault(s.Id)).Should().Be(183, "183 cases carry a harness stage tag");
        ledger.Stages.Where(s => !s.IsHarness).Sum(s => s.Owes).Should().Be(148, "the product stages owe 126 cases plus the 22 HC-23 moves (moves 21 and 22 by answer A to h6-hc23-escalation, D-49 (b))");
        ledger.Stages.Should().OnlyContain(s => s.Owes == counts.GetValueOrDefault(s.Id), "every stage owes its tag count");
        votes.GetValueOrDefault(LedgerReport.Defer).Should().Be(72);
        votes.GetValueOrDefault(LedgerReport.Out).Should().Be(305, "287 Out cases, the 17 split-off parts and WASM-013");
        var wasm013 = suites.SelectMany(s => s.Cases).Where(c => c.Tags.CatalogId == "WASM-013").Should()
            .ContainSingle("WASM-013 is not split: nothing in scope remains (ID-10)").Subject;
        wasm013.Tags.Vote.Should().Be(LedgerReport.Out, "WASM-013 went back to the vote as out");
        wasm013.Tags.Stages.Should().BeEmpty("no stage owes WASM-013");
        LedgerReport.Check(suites, ledger).Should().BeEmpty("ledger check passes after the split");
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

    private static bool IsOutOfScopeAction(string action) =>
        action.StartsWith("server.", StringComparison.Ordinal)
        || action.StartsWith("container.", StringComparison.Ordinal)
        || string.Equals(action, "load.run", StringComparison.Ordinal);

    private static string? Derive(StageLedger ledger, string vote, string gating, params string[] actions) =>
        LedgerRules.Derive(Case("STO-001", vote, gating, actions), ledger).StageId;

    /// <summary>
    /// The rows of <c>cli-golden-pending.json</c> whose <c>case</c> is not a suite case name, whose <c>stage</c> is
    /// missing from <paramref name="ledger"/> or closed, or whose <c>stage</c> is not among the case's stage tags in
    /// <paramref name="caseStages"/>, each problem starting with the row's golden (D-31 (b)).
    /// </summary>
    private static List<string> CliGoldenPendingProblems(
        string pendingJson, IReadOnlyDictionary<string, IReadOnlySet<string>> caseStages, StageLedger ledger)
    {
        var stages = ledger.Stages.ToDictionary(s => s.Id, StringComparer.Ordinal);
        var problems = new List<string>();
        using var document = System.Text.Json.JsonDocument.Parse(pendingJson);
        foreach (var row in document.RootElement.GetProperty("pending").EnumerateArray())
        {
            var golden = row.GetProperty("golden").GetString();
            var caseName = row.GetProperty("case").GetString();
            var stage = row.GetProperty("stage").GetString();
            IReadOnlySet<string>? tagged = null;
            if (caseName is null || !caseStages.TryGetValue(caseName, out tagged))
            {
                problems.Add($"{golden}: case '{caseName}' is not a case name in tests/bdd/suites");
            }

            if (stage is null || !stages.TryGetValue(stage, out var entry))
            {
                problems.Add($"{golden}: stage '{stage}' is not in tests/bdd/stages.yaml");
            }
            else if (entry.IsClosed)
            {
                problems.Add($"{golden}: stage '{stage}' is closed");
            }

            if (tagged is not null && (stage is null || !tagged.Contains(stage)))
            {
                problems.Add($"{golden}: stage '{stage}' is not a stage tag of case '{caseName}'");
            }
        }

        return problems;
    }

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
