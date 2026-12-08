// -----------------------------------------------------------------------
// <copyright file="LedgerActivationTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Security.Cryptography;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Ledger;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 1.8, Ledger Case Activation: <c>LedgerRules.Activate</c>, <c>StageLedger.WithClosed</c> and
/// <c>suiterun ledger apply --activate</c>. Every command-level test runs in a <see cref="TempDirFixture"/> copy of a
/// minimal synthetic repository with an injected implemented-action set, so none depends on the handlers the checkout
/// implements.
/// </summary>
[TestClass]
public sealed class LedgerActivationTests
{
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
            status: open
            closedIn: null # set by apply --activate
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

    private static readonly IReadOnlySet<string> EngineEval = new HashSet<string>(["engine.eval"], StringComparer.Ordinal);

    [TestMethod]
    public void Activate_FlipsOnlyTheStagesSwitchTags()
    {
        var input = string.Join(
            "\r\n",
            "# leading comment, kept",
            "suite: sample",
            "tests:",
            "  - name: sto-001-first # trailing comment",
            "    tags: [STO-001, p0, E2E-P1-01, local-fs, gate, existing,",
            "      cover, pending, stage-h1]   # wrapped flow sequence",
            "    steps:",
            "      - action: engine.build",
            "  - name: sto-002-second",
            "    tags: [STO-002, p1, in-process, gate, new, cover, pending, stage-h1]",
            "    steps:",
            "      - action: engine.eval",
            "  - name: sto-003-third",
            "    tags: [STO-003, p1, golden, gate, new, cover, pending, stage-h2] # other stage",
            "    steps:",
            "      - action: conformance.run",
            "  - name: sto-004-fourth",
            "    tags: [STO-004, p2, in-process, gate, existing, out, pending]",
            "    steps:",
            "      - action: engine.eval",
            string.Empty);
        var suite = LedgerSuite.Parse("sample", input);
        var first = suite.Cases[0].TagsSpan;
        var second = suite.Cases[1].TagsSpan;
        var errors = new List<string>();

        var activated = LedgerRules.Activate(suite, "stage-h1", errors);

        errors.Should().BeEmpty();
        static string Flip(string span) => span.Replace("pending", "active", StringComparison.Ordinal);
        var expected = string.Concat(
            input[..first.Start],
            Flip(input[first.Start..first.End]),
            input[first.End..second.Start],
            Flip(input[second.Start..second.End]),
            input[second.End..]);
        activated.Should().Be(expected, "only the two stage-h1 tags spans change");
        var reparsed = LedgerSuite.Parse("sample", activated);
        reparsed.Cases.Select(c => c.Tags.Switches.Single()).Should().Equal("active", "active", "pending", "pending");

        // Idempotence: a second run leaves the text byte-equal.
        LedgerRules.Activate(reparsed, "stage-h1", errors).Should().Be(activated);
        errors.Should().BeEmpty();
    }

    [TestMethod]
    public void Activate_ReportsAMalformedCaseOfTheStageAndLeavesItAlone()
    {
        const string Input = """
            tests:
              - name: sto-001-a
                tags: [STO-001, p0, in-process, gate, existing, cover, pending, active, stage-h1]
                steps:
                  - action: engine.eval
            """;
        var errors = new List<string>();

        LedgerRules.Activate(LedgerSuite.Parse("s", Input), "stage-h1", errors).Should().Be(Input);
        errors.Should().ContainSingle(e => e.Contains("sto-001-a", StringComparison.Ordinal) && e.Contains("switch tag", StringComparison.Ordinal));
    }

    [TestMethod]
    public void WithClosed_WritesOnlyTheStageEntry()
    {
        var input = RepoStages.ReplaceLineEndings("\r\n");
        var ledger = StageLedger.Parse(input);

        var closed = ledger.WithClosed("stage-h1", "pr-123");

        var entry = input.IndexOf("- id: stage-h1", StringComparison.Ordinal);
        var status = input.IndexOf("status: open", entry, StringComparison.Ordinal) + "status: ".Length;
        var closedIn = input.IndexOf("closedIn: null", entry, StringComparison.Ordinal) + "closedIn: ".Length;
        closed.Should().Be(string.Concat(
            input[..status],
            "closed",
            input[(status + "open".Length)..closedIn],
            "pr-123",
            input[(closedIn + "null".Length)..]));
        var reparsed = StageLedger.Parse(closed);
        reparsed.Find("stage-h1").Should().Match<StageEntry>(s => s.IsClosed && s.ClosedIn == "pr-123");
        reparsed.Find("stage-h2").Should().Match<StageEntry>(s => !s.IsClosed && s.ClosedIn == null);

        reparsed.WithClosed("stage-h1", "pr-123").Should().Be(closed, "repeating the same closure changes nothing");
        FluentActions.Invoking(() => reparsed.WithClosed("stage-h1", "pr-124"))
            .Should().Throw<InvalidOperationException>().WithMessage("*already closed in pr-123*");
        FluentActions.Invoking(() => reparsed.WithClosed("stage-h1", "123"))
            .Should().Throw<InvalidOperationException>().WithMessage("*pr-<number>*");
        FluentActions.Invoking(() => ledger.WithClosed("stage-h2", "pr-"))
            .Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => ledger.WithClosed("stage-h99", "pr-1"))
            .Should().Throw<InvalidOperationException>().WithMessage("*stage-h99*");
        FluentActions.Invoking(() => StageLedger.Parse(input.Replace("closedIn: null #", "closedIn: pr-12 #", StringComparison.Ordinal))
                .WithClosed("stage-h1", "pr-12"))
            .Should().Throw<InvalidOperationException>("an open stage that already records a closedIn is inconsistent");
    }

    [TestMethod]
    public void Command_PreflightViolationRefusesActivationAndWritesNothing()
    {
        using var repo = CreateRepository();
        var before = Hashes(repo);
        var output = new StringWriter();
        var error = new StringWriter();

        var exit = LedgerCommand.Run(
            ["apply", "--activate", "stage-h4", "--closed-in", "pr-7", "--repo", repo.Path],
            output,
            error,
            new HashSet<string>(["engine.eval", "conformance.run"], StringComparer.Ordinal));

        exit.Should().Be(LedgerCommand.Violations, output.ToString());
        error.ToString().Should().Contain("HC-26 preflight of stage-h4 (1 case(s), 1 would activate)")
            .And.Contain("host.start").And.Contain("nothing written");
        Hashes(repo).Should().Equal(before);
    }

    [TestMethod]
    public void Command_SuccessfulActivationPassesLedgerCheck()
    {
        using var repo = CreateRepository();
        var output = new StringWriter();
        var error = new StringWriter();

        var exit = LedgerCommand.Run(["apply", "--activate", "stage-h1", "--closed-in", "pr-9", "--repo", repo.Path], output, error, EngineEval);

        exit.Should().Be(LedgerCommand.Success, error.ToString());
        output.ToString().Should().Contain("activated STO-001 (01-a/sto-001-first)")
            .And.Contain("activated STO-002 (01-a/sto-002-second)")
            .And.Contain("ledger apply --activate stage-h1: 2 case(s) activated, stage closed in pr-9");
        var ledger = StageLedger.Load(StagesPath(repo));
        ledger.Find("stage-h1").Should().Match<StageEntry>(s => s.IsClosed && s.ClosedIn == "pr-9");
        LedgerSuite.Load(repo.Combine(Path.Combine("tests", "bdd", "suites", "01-a.yml"))).Cases
            .Select(c => c.Tags.Switches.Single()).Should().Equal("active", "active", "pending", "pending");
        File.ReadAllText(repo.Combine(Path.Combine("tests", "bdd", "suites", "02-b.yml"))).Should().Be(RepoSuiteB.ReplaceLineEndings("\n"));

        var check = new StringWriter();
        LedgerCommand.Run(["check", "--repo", repo.Path], TextWriter.Null, check, EngineEval)
            .Should().Be(LedgerCommand.Success, check.ToString());
    }

    [TestMethod]
    public void Command_UsageErrorsAreRejectedAndWriteNothing()
    {
        using var repo = CreateRepository();
        var before = Hashes(repo);
        var suiteFile = repo.Combine(Path.Combine("tests", "bdd", "suites", "01-a.yml"));
        (string[] Args, string Problem)[] cases =
        [
            (["apply", "--activate", "stage-h1"], "needs --closed-in"),
            (["apply", "--activate", "stage-h99", "--closed-in", "pr-9"], "stage-h99"),
            (["apply", "--activate", "stage-h1", "--closed-in", "pr-9", suiteFile], "takes no suite files"),
            (["apply", "--activate", "stage-h1", "--closed-in", "123"], "must be pr-<number>"),
            (["apply", "--activate", "stage-h1", "--closed-in", "pr-9", "--stage", "stage-h1"], "--stage"),
            (["apply", "--closed-in", "pr-9"], "needs --activate"),
            (["check", "--activate", "stage-h1", "--closed-in", "pr-9"], "'apply' only"),
        ];

        foreach (var (args, problem) in cases)
        {
            var error = new StringWriter();
            LedgerCommand.Run([.. args, "--repo", repo.Path], TextWriter.Null, error, EngineEval)
                .Should().Be(LedgerCommand.Usage, string.Join(' ', args));
            error.ToString().Should().Contain(problem, string.Join(' ', args));
        }

        Hashes(repo).Should().Equal(before);
    }

    [TestMethod]
    public void Command_RerunWithTheSameClosureIsANoOpAndADifferentOneIsRefused()
    {
        using var repo = CreateRepository();
        string[] args = ["apply", "--activate", "stage-h1", "--closed-in", "pr-9", "--repo", repo.Path];
        LedgerCommand.Run(args, TextWriter.Null, TextWriter.Null, EngineEval).Should().Be(LedgerCommand.Success);
        var closed = Hashes(repo);

        var output = new StringWriter();
        LedgerCommand.Run(args, output, TextWriter.Null, EngineEval).Should().Be(LedgerCommand.Success);
        output.ToString().Should().Contain("ledger apply --activate stage-h1: 0 case(s) activated, stage already closed in pr-9");
        Hashes(repo).Should().Equal(closed);

        var error = new StringWriter();
        LedgerCommand.Run(["apply", "--activate", "stage-h1", "--closed-in", "pr-10", "--repo", repo.Path], TextWriter.Null, error, EngineEval)
            .Should().Be(LedgerCommand.Violations);
        error.ToString().Should().Contain("pr-9");
        Hashes(repo).Should().Equal(closed);

        // After a rebase brings in another pending case of the closed stage, the same command switches on that case only.
        var suiteB = repo.Combine(Path.Combine("tests", "bdd", "suites", "02-b.yml"));
        File.WriteAllText(suiteB, (RepoSuiteB + """
              - name: sto-006-late
                tags: [STO-006, p1, in-process, gate, new, cover, pending, stage-h1]
                steps:
                  - action: engine.eval

            """).ReplaceLineEndings("\n"));
        var stages = StagesPath(repo);
        File.WriteAllText(stages, File.ReadAllText(stages).Replace("owes: 2", "owes: 3", StringComparison.Ordinal));
        var stagesHash = Hashes(repo)[StagesKey];
        output = new StringWriter();

        LedgerCommand.Run(args, output, TextWriter.Null, EngineEval).Should().Be(LedgerCommand.Success);

        output.ToString().Should().Contain("activated STO-006 (02-b/sto-006-late)")
            .And.Contain("1 case(s) activated, stage already closed in pr-9")
            .And.NotContain("sto-001-first");
        Hashes(repo)[StagesKey].Should().Be(stagesHash, "the stage was already closed in pr-9");
    }

    [TestMethod]
    public void Command_DryRunReportsButWritesNothing()
    {
        using var repo = CreateRepository();
        var before = Hashes(repo);
        string[] args = ["apply", "--activate", "stage-h1", "--closed-in", "pr-3", "--dry-run", "--repo", repo.Path];
        var output = new StringWriter();

        LedgerCommand.Run(args, output, TextWriter.Null, EngineEval).Should().Be(LedgerCommand.Success);

        output.ToString().Should().Contain("would activate STO-001 (01-a/sto-001-first)")
            .And.Contain("would activate STO-002 (01-a/sto-002-second)")
            .And.Contain("would close stage-h1")
            .And.Contain("2 case(s) activated, stage closed in pr-3 (dry run, nothing written)");
        Hashes(repo).Should().Equal(before);

        var error = new StringWriter();
        LedgerCommand.Run(args, TextWriter.Null, error, new HashSet<string>(StringComparer.Ordinal)).Should().Be(LedgerCommand.Violations);
        error.ToString().Should().Contain("engine.eval");
        Hashes(repo).Should().Equal(before);
    }

    [TestMethod]
    public void Command_ResultFailingLedgerCheckIsRefusedAndWritesNothing()
    {
        using var repo = CreateRepository(RepoStages.ReplaceLineEndings("\n").Replace("owes: 1\n    provides: [conformance.run]", "owes: 5\n    provides: [conformance.run]", StringComparison.Ordinal));
        var before = Hashes(repo);
        var error = new StringWriter();

        LedgerCommand.Run(["apply", "--activate", "stage-h1", "--closed-in", "pr-9", "--repo", repo.Path], TextWriter.Null, error, EngineEval)
            .Should().Be(LedgerCommand.Violations);

        error.ToString().Should().Contain("stage-h2 owes 5").And.Contain("nothing written");
        Hashes(repo).Should().Equal(before);
    }

    private static string StagesKey => Path.Combine("tests", "bdd", "stages.yaml");

    private static TempDirFixture CreateRepository(string stages = RepoStages)
    {
        var repo = new TempDirFixture();
        repo.WriteFile(StagesKey, stages.ReplaceLineEndings("\n"));
        repo.WriteFile(Path.Combine("tests", "bdd", "suites", "01-a.yml"), RepoSuiteA.ReplaceLineEndings("\n"));
        repo.WriteFile(Path.Combine("tests", "bdd", "suites", "02-b.yml"), RepoSuiteB.ReplaceLineEndings("\n"));
        return repo;
    }

    private static string StagesPath(TempDirFixture repo) => repo.Combine(StagesKey);

    private static Dictionary<string, string> Hashes(TempDirFixture repo) =>
        Directory.GetFiles(repo.Path, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .ToDictionary(
                f => Path.GetRelativePath(repo.Path, f),
                f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))),
                StringComparer.Ordinal);
}
