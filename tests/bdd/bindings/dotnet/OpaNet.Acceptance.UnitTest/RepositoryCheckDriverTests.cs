// -----------------------------------------------------------------------
// <copyright file="RepositoryCheckDriverTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Collections;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Support;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 6.6: <c>repo.check</c> over a temp tree standing in for the repository (service:local-fs), over the checkout
/// (service:repo-tree, read-only) and, for <c>apiBaseline</c>, over the assemblies loaded in the test process.
/// </summary>
[TestClass]
public sealed class RepositoryCheckDriverTests
{
    // Split so the hygiene scan of this file does not see the call it injects.
    private const string RealClockCall = "DateTime" + ".Now";

    [TestMethod]
    public void TestHygiene_InjectedRealClock_IsOneFindingWithFileAndLine()
    {
        using var tree = new TempDirFixture();
        tree.WriteFile("tests/Demo/Demo.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        tree.WriteFile("tests/Demo/Clock.cs", $"namespace Demo;\n\nusing System;\n\npublic static class Clock\n{{\n    public static DateTime Read() => {RealClockCall};\n}}\n");

        var capture = Check(tree.Path, "check: testHygiene");

        capture.Keys.Should().Equal(CaptureBuilder.For("repo.check").Keys);
        capture.Value("ok").Should().Be(false);
        capture.Value("findingCount").Should().Be(1L);
        var finding = Findings(capture).Single();
        finding.Value("file").Should().Be("tests/Demo/Clock.cs");
        finding.Value("line").Should().Be(7L);
        finding.Value("rule").Should().Be(HygieneRules.RealClock);
    }

    [TestMethod]
    public void TestHygiene_RuleNarrowsTheScan_AndLoopbackOnlyIsAnAlias()
    {
        using var tree = new TempDirFixture();
        tree.WriteFile("tests/Demo/Demo.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        tree.WriteFile("tests/Demo/Clock.cs", $"namespace Demo;\n\npublic static class Clock\n{{\n    public static System.DateTime Read() => System.{RealClockCall};\n}}\n");

        Check(tree.Path, "check: testHygiene\nargs: { rule: loopback-only }").Value("findingCount").Should().Be(0L);
        Check(tree.Path, "check: testHygiene\nargs: { rule: real-clock }").Value("findingCount").Should().Be(1L);
        var act = () => Check(tree.Path, "check: testHygiene\nargs: { rule: no-such-rule }");
        act.Should().Throw<ActionException>().Which.Message.Should().Contain("unknown rule 'no-such-rule'");
    }

    [TestMethod]
    public void TestHygiene_RequireMeta_NamesTheInputWithoutMeta()
    {
        using var tree = new TempDirFixture();
        tree.WriteFile("testdata/fuzz/json/regressions/x.json", "{}");
        tree.WriteFile("testdata/fuzz/json/regressions/y.json", "{}");
        tree.WriteFile("testdata/fuzz/json/regressions/y.json.meta.json", "{}");
        tree.WriteFile("testdata/fuzz/json/corpus/z.json", "{}");

        var capture = Check(tree.Path, "check: testHygiene\nargs: { requireMeta: 'testdata/fuzz/*/regressions/*' }");

        capture.Value("findingCount").Should().Be(1L);
        var finding = Findings(capture).Single();
        finding.Value("file").Should().Be("testdata/fuzz/json/regressions/x.json");
        ((string)finding.Value("message")!).Should().Contain("x.json.meta.json");
    }

    [TestMethod]
    public void TestHygiene_Test_NamesAMissingClass_AndFindsADeclaredOne()
    {
        using var tree = new TempDirFixture();
        tree.WriteFile("tests/Demo/Demo.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        tree.WriteFile("tests/Demo/FuzzRegressionTests.cs", "namespace Demo;\n\npublic sealed class FuzzRegressionTests\n{\n}\n");

        Check(tree.Path, "check: testHygiene\nargs: { test: FuzzRegressionTests }").Value("findingCount").Should().Be(0L);
        var capture = Check(tree.Path, "check: testHygiene\nargs: { test: FuzzRegression }");
        capture.Value("findingCount").Should().Be(1L);
        Findings(capture).Single().Value("class").Should().Be("FuzzRegression");
    }

    [TestMethod]
    public void Exclusions_EntryWithoutFollowUpOrOwner_AndADuplicate_AreFindings()
    {
        using var tree = new TempDirFixture();
        tree.WriteFile(RepositoryCheckDriver.ExclusionsPath, """
            [
              { "case": "a/b.yaml#one", "reason": "needs 4.6-FU-1", "owner": "runtime" },
              { "case": "a/b.yaml#two", "reason": "someday", "owner": "" },
              { "case": "a/b.yaml#one", "reason": "needs 4.6-FU-2", "owner": "runtime" }
            ]
            """);

        var capture = Check(tree.Path, "check: exclusions");

        Findings(capture).Select(f => (f.Value("case"), f.Value("message"))).Should().Equal(
            ("a/b.yaml#two", "the reason cites no follow-up such as 4.6-FU-<n>"),
            ("a/b.yaml#two", "the exclusion has no owner"),
            ("a/b.yaml#one", "the case is listed more than once"));
    }

    [TestMethod]
    public void WorkflowGuard_UngatedPush_IsAFindingNamingTheWorkflow()
    {
        using var tree = new TempDirFixture();
        tree.WriteFile(".github/workflows/release.yml", "jobs:\n  publish:\n    steps:\n      - name: Push\n        run: dotnet nuget push ./packages/*.nupkg\n");

        var capture = Check(tree.Path, "check: workflowGuard\nargs: { workflow: release.yml }");

        capture.Value("ok").Should().Be(false);
        Findings(capture).Should().Contain(f => (string)f.Value("workflow")! == ".github/workflows/release.yml"
            && ((string)f.Value("message")!).Contains("(rule: publish gate)", StringComparison.Ordinal));
    }

    [TestMethod]
    public void Checkout_PassesTestHygieneWorkflowGuardAndExclusions()
    {
        foreach (var yaml in new[] { "check: testHygiene", "check: workflowGuard", "check: workflowGuard\nargs: { workflow: build.yml, os: windows-latest, configurations: [Debug, Release] }", "check: exclusions" })
        {
            var capture = Check(RepoPath.Root, yaml);
            capture.Value("findingCount").Should().Be(0L, $"'{yaml}' should pass on the checkout, but found {string.Join("; ", Findings(capture).Select(Describe))}");
            capture.Value("ok").Should().Be(true);
        }
    }

    [TestMethod]
    public void WorkflowGuard_LegMissingFromTheMatrix_IsAFinding()
    {
        var capture = Check(RepoPath.Root, "check: workflowGuard\nargs: { workflow: build.yml, os: macos-latest }");

        Findings(capture).Select(f => (string)f.Value("message")!).Should().ContainSingle().Which.Should().Contain("no os 'macos-latest'");
    }

    [TestMethod]
    public void ApiBaseline_MemoryStream_ImplementsIDisposable()
    {
        var capture = Handler("check: apiBaseline\nargs: { types: [System.IO.MemoryStream], mustNotImplement: [System.IDisposable] }");

        capture.Value("ok").Should().Be(false);
        capture.Value("findingCount").Should().Be(1L);
        var finding = Findings(capture).Single();
        finding.Value("type").Should().Be("System.IO.MemoryStream");
        finding.Value("interface").Should().Be("System.IDisposable");
    }

    [TestMethod]
    public void ApiBaseline_FacadeTypesPass_AndAnUnknownNameIsAFinding()
    {
        var facade = Handler("check: apiBaseline\nargs: { types: [OpaNet.Rego.RegoEngine, OpaNet.Rego.PreparedQuery], mustNotImplement: [System.IDisposable, System.IAsyncDisposable] }");
        var unknown = Handler("check: apiBaseline\nargs: { types: [OpaNet.Rego.NoSuchType], mustNotImplement: [System.IDisposable] }");

        facade.Value("ok").Should().Be(true);
        facade.Value("findingCount").Should().Be(0L);
        unknown.Value("findingCount").Should().Be(1L);
        Findings(unknown).Single().Value("name").Should().Be("OpaNet.Rego.NoSuchType");
    }

    [TestMethod]
    public void ApiBaseline_SnapshotMode_FailsNamingPg40()
    {
        var act = () => Handler("check: apiBaseline\nargs: { snapshots: testdata/api, simulate: removeMember }");

        act.Should().Throw<ActionException>().Which.Message.Should().Contain(RepositoryCheckDriver.SnapshotModeMessage);
    }

    [TestMethod]
    public void UnimplementedCheckOrArgument_FailsTheStep()
    {
        var check = () => Handler("check: catalogSync");
        var argument = () => Handler("check: exclusions\nargs: { strict: true }");

        check.Should().Throw<ActionException>().Which.Message.Should().Contain("check 'catalogSync' is not implemented by the harness yet");
        argument.Should().Throw<ActionException>().Which.Message.Should().Contain("args.strict is not supported");
    }

    private static OrderedMap Check(string root, string yaml)
    {
        var run = FakeActionRequest.NewRun();
        var request = FakeActionRequest.For("repo.check", yaml, run);
        var context = run.Begin(CaseKey.From(request));
        return new RepositoryCheckDriver(context, ServiceSeams.Default(), root).Check(StepReader.For(request));
    }

    private static OrderedMap Handler(string yaml)
    {
        var run = FakeActionRequest.NewRun();
        var request = FakeActionRequest.For("repo.check", yaml, run);
        run.Begin(CaseKey.From(request));
        return (OrderedMap)OpaNetActions.RepositoryCheck(request)!;
    }

    private static List<OrderedMap> Findings(OrderedMap capture) => ((IList)capture.Value("findings")!).Cast<OrderedMap>().ToList();

    private static string Describe(OrderedMap finding) => string.Join(", ", finding.Keys.Select(k => $"{k}={finding.Value(k)}"));
}
