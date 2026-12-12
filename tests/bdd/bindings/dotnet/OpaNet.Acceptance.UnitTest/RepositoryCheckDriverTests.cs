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

    private const string AnyAddress = "System.Net.IPAddress" + ".Any";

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
    public void Checkout_PassesTestHygieneWorkflowGuardExclusionsAndParityMap()
    {
        var checks = new[]
        {
            "check: testHygiene",
            "check: testHygiene\nargs: { rule: no-skip-for-missing-dependency }",
            "check: testHygiene\nargs: { rule: loopback-only, scope: gate }",
            "check: workflowGuard",
            "check: workflowGuard\nargs: { workflow: build.yml, os: ubuntu-latest, configurations: [Debug, Release], docker: false, opaOnPath: false, networkAfterRestore: false }",
            "check: workflowGuard\nargs: { workflow: build.yml, os: windows-latest, configurations: [Debug, Release] }",
            "check: exclusions",
            "check: parityMap",
            "check: packages\nargs: { targetFrameworkAttribute: '.NETCoreApp,Version=v10.0', forbiddenOutput: net462 }",
        };
        foreach (var yaml in checks)
        {
            var capture = Check(RepoPath.Root, yaml);
            capture.Value("findingCount").Should().Be(0L, $"'{yaml}' should pass on the checkout, but found {string.Join("; ", Findings(capture).Select(Describe))}");
            capture.Value("ok").Should().Be(true);
        }
    }

    [TestMethod]
    public void TestHygiene_Test_IgnoresAClassNamedOnlyInACommentOrLiteral()
    {
        using var tree = new TempDirFixture();
        tree.WriteFile("tests/Demo/Demo.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        tree.WriteFile("tests/Demo/Mentions.cs", "namespace Demo;\n\n// class FuzzRegressionTests is planned\npublic static class Mentions\n{\n    public const string Text = \"class FuzzRegressionTests\";\n    public const string Raw = @\"record FuzzRegressionTests\";\n}\n");

        var capture = Check(tree.Path, "check: testHygiene\nargs: { test: FuzzRegressionTests }");

        capture.Value("findingCount").Should().Be(1L);
        Findings(capture).Single().Value("class").Should().Be("FuzzRegressionTests");
    }

    [TestMethod]
    public void TestHygiene_RequireMeta_ChecksDotFilesToo()
    {
        using var tree = new TempDirFixture();
        tree.WriteFile("testdata/fuzz/json/regressions/.x.json", "{}");
        tree.WriteFile("testdata/fuzz/json/regressions/.y.json", "{}");
        tree.WriteFile("testdata/fuzz/json/regressions/.y.json.meta.json", "{}");

        var capture = Check(tree.Path, "check: testHygiene\nargs: { requireMeta: 'testdata/fuzz/*/regressions/*' }");

        Findings(capture).Select(f => f.Value("file")).Should().Equal("testdata/fuzz/json/regressions/.x.json");
    }

    [TestMethod]
    public void TestHygiene_NoSkipForMissingDependency_FlagsDependencySkipsOnly()
    {
        using var tree = new TempDirFixture();
        tree.WriteFile("tests/Demo/Demo.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        tree.WriteFile("tests/Demo/Skips.cs", string.Join('\n',
            "namespace Demo;",                                                     // 1
            "public sealed class Skips",                                           // 2
            "{",                                                                   // 3
            "    public void NeedsOpa()",                                          // 4
            "    {",                                                               // 5
            "        if (!System.IO.File.Exists(OpaPath))",                        // 6
            "        {",                                                           // 7
            "            Assert.Inconclusive(\"opa is not on PATH\");",            // 8
            "        }",                                                           // 9
            "    }",                                                               // 10
            "",                                                                    // 11
            "    [Ignore(\"needs docker\")]",                                      // 12
            "    public void NeedsDocker() { }",                                   // 13
            "    // Assert.Inconclusive(\"docker is missing\") in a comment is no skip.", // 14
            "",                                                                    // 15
            "    public void Excluded(Outcome outcome)",                           // 16
            "    {",                                                               // 17
            "        var reason = outcome.Message;",                               // 18
            "        Assert.Inconclusive(outcome.Message);",                       // 19
            "    }",                                                               // 20
            "}"));

        var narrowed = Check(tree.Path, "check: testHygiene\nargs: { rule: no-skip-for-missing-dependency }");
        var full = Check(tree.Path, "check: testHygiene");

        Findings(narrowed).Select(f => (f.Value("line"), f.Value("rule"))).Should().Equal(
            (8L, RepositoryCheckDriver.NoSkipForMissingDependency),
            (12L, RepositoryCheckDriver.NoSkipForMissingDependency));
        full.Value("findingCount").Should().Be(2L);
    }

    [TestMethod]
    public void TestHygiene_ScopeGate_LeavesOutTheClassesTheGateFiltersOff()
    {
        using var tree = new TempDirFixture();
        tree.WriteFile("tests/Demo/Demo.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        var bind = $"    public static object Bind() => new System.Net.IPEndPoint({AnyAddress}, 0);\n";
        tree.WriteFile("tests/Demo/CiOnly.cs", "namespace Demo;\n\n[TestCategory(\"ci-only\")]\npublic static class CiOnly\n{\n" + bind + "}\n");
        tree.WriteFile("tests/Demo/Gate.cs", "namespace Demo;\n\npublic static class Gate\n{\n" + bind + "}\n");

        var gate = Check(tree.Path, "check: testHygiene\nargs: { rule: loopback-only, scope: gate }");
        var tests = Check(tree.Path, "check: testHygiene\nargs: { rule: loopback-only }");

        Findings(gate).Select(f => f.Value("file")).Should().Equal("tests/Demo/Gate.cs");
        Findings(tests).Select(f => f.Value("file")).Should().Equal("tests/Demo/CiOnly.cs", "tests/Demo/Gate.cs");
        var act = () => Check(tree.Path, "check: testHygiene\nargs: { scope: nightly }");
        act.Should().Throw<ActionException>().Which.Message.Should().Contain("unknown scope 'nightly'");
    }

    [TestMethod]
    public void TestHygiene_ScopeGate_LeavesOutOnlyTheAttributedClass_AndIgnoresACategoryNamedInAComment()
    {
        using var tree = new TempDirFixture();
        tree.WriteFile("tests/Demo/Demo.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        var bind = $"    public static object Bind() => new System.Net.IPEndPoint({AnyAddress}, 0);\n";
        tree.WriteFile("tests/Demo/Documented.cs", "namespace Demo;\n\n/// <remarks>Not <c>[TestCategory(\"ci-only\")]</c>.</remarks>\npublic static class Documented\n{\n" + bind + "}\n");
        tree.WriteFile("tests/Demo/Mixed.cs", "namespace Demo;\n\n[TestCategory(\"ci-only\")]\npublic static class CiOnly\n{\n" + bind + "}\n\npublic static class Gate\n{\n" + bind + "}\n");

        var gate = Check(tree.Path, "check: testHygiene\nargs: { rule: loopback-only, scope: gate }");
        var tests = Check(tree.Path, "check: testHygiene\nargs: { rule: loopback-only }");

        Findings(gate).Select(f => (f.Value("file"), f.Value("line"))).Should().Equal(("tests/Demo/Documented.cs", 6L), ("tests/Demo/Mixed.cs", 11L));
        Findings(tests).Select(f => (f.Value("file"), f.Value("line"))).Should().Equal(("tests/Demo/Documented.cs", 6L), ("tests/Demo/Mixed.cs", 6L), ("tests/Demo/Mixed.cs", 11L));
        Findings(gate).Select(f => f.Value("text")).Should().AllSatisfy(t => ((string)t!).Should().StartWith("public static object Bind()"));
    }

    [TestMethod]
    public void WorkflowGuard_AbsentEmptyOrIncompleteWorkflowTree_IsAFinding()
    {
        using var absent = new TempDirFixture();
        using var empty = new TempDirFixture();
        Directory.CreateDirectory(Path.Combine(empty.Path, ".github", "workflows"));
        using var incomplete = new TempDirFixture();
        incomplete.WriteFile(".github/workflows/build.yml", "jobs: {}\n");

        foreach (var root in new[] { absent.Path, empty.Path })
        {
            Findings(Check(root, "check: workflowGuard")).Select(f => (f.Value("workflow"), f.Value("message"))).Should().Equal(
                (".github/workflows", "the folder holds no workflow (*.yml)"),
                (".github/workflows/build.yml", "the workflow is missing"),
                (".github/workflows/release.yml", "the workflow is missing"));
        }

        var capture = Check(incomplete.Path, "check: workflowGuard");
        capture.Value("ok").Should().Be(false);
        Findings(capture).Should().ContainSingle(f => (string)f.Value("message")! == "the workflow is missing")
            .Which.Value("workflow").Should().Be(".github/workflows/release.yml");
    }

    [TestMethod]
    public void WorkflowGuard_Cpt001Args_FlagDockerOpaAndNetworkAfterRestore()
    {
        using var tree = new TempDirFixture();
        tree.WriteFile(".github/workflows/build.yml", string.Join('\n',
            "jobs:",
            "  build-and-test:",
            "    runs-on: ${{ matrix.os }}",
            "    services:",
            "      registry: { image: registry:2 }",
            "    strategy:",
            "      matrix:",
            "        os: [ubuntu-latest]",
            "        configuration: [Debug, Release]",
            "    steps:",
            "      - name: Setup opa",
            "        uses: open-policy-agent/setup-opa@v2",
            "      - name: Restore",
            "        run: dotnet restore OpaNet.sln",
            "      - name: Designer",
            "        run: npm ci",
            "      - name: Test",
            "        run: dotnet test OpaNet.sln -c Release",
            "      - name: Pack",
            "        run: curl -O https://example.invalid/after-the-test-run",
            ""));

        var capture = Check(tree.Path, "check: workflowGuard\nargs: { workflow: build.yml, os: ubuntu-latest, configurations: [Debug, Release], docker: false, opaOnPath: false, networkAfterRestore: false }");

        var rules = Findings(capture).Select(f => (string)f.Value("message")!).Where(m => m.EndsWith("(rule: docker)", StringComparison.Ordinal) || m.EndsWith("(rule: opaOnPath)", StringComparison.Ordinal) || m.EndsWith("(rule: networkAfterRestore)", StringComparison.Ordinal) || m.EndsWith("(rule: leg)", StringComparison.Ordinal)).ToList();
        rules.Should().HaveCount(4);
        rules.Should().ContainSingle(m => m.EndsWith("uses docker (rule: docker)", StringComparison.Ordinal));
        rules.Should().ContainSingle(m => m.EndsWith("installs or runs opa (rule: opaOnPath)", StringComparison.Ordinal));
        rules.Should().ContainSingle(m => m.StartsWith("step 'Designer'", StringComparison.Ordinal) && m.Contains("npm ci", StringComparison.Ordinal));
        rules.Should().ContainSingle(m => m.StartsWith("step 'Test'", StringComparison.Ordinal) && m.Contains("dotnet test", StringComparison.Ordinal));
    }

    [TestMethod]
    public void WorkflowGuard_JobArgs_CheckLegSdkAndArtifact_AndAMissingJob()
    {
        using var tree = new TempDirFixture();
        tree.WriteFile(".github/workflows/matrix.yml", string.Join('\n',
            "jobs:",
            "  platform-matrix:",
            "    strategy:",
            "      matrix:",
            "        leg: [linux-x64, win-x64]",
            "    steps:",
            "      - name: Setup .NET SDK",
            "        uses: actions/setup-dotnet@v4",
            "        with:",
            "          global-json-file: global.json",
            "      - name: Upload",
            "        uses: actions/upload-artifact@v4",
            "        with:",
            "          name: vulnerability-report",
            ""));

        var pass = Check(tree.Path, "check: workflowGuard\nargs: { workflow: matrix.yml, job: platform-matrix, leg: win-x64, sdk: global.json, artifact: vulnerability-report }");
        var fail = Check(tree.Path, "check: workflowGuard\nargs: { workflow: matrix.yml, job: platform-matrix, leg: osx-arm64, sdk: other.json, artifact: sbom }");
        var missing = Check(tree.Path, "check: workflowGuard\nargs: { workflow: matrix.yml, job: dependency-audit }");

        pass.Value("findingCount").Should().Be(0L, string.Join("; ", Findings(pass).Select(Describe)));
        Findings(fail).Select(f => (string)f.Value("message")!).Should().Equal(
            "the 'platform-matrix' job has no leg 'osx-arm64' (rule: leg)",
            "the 'platform-matrix' job does not pin the SDK with global-json-file: other.json (rule: sdk)",
            "the 'platform-matrix' job uploads no artifact 'sbom' (rule: artifact)");
        Findings(missing).Single().Value("message").Should().Be("matrix.yml defines no job 'dependency-audit'");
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
        var noArgs = () => Handler("check: apiBaseline");

        act.Should().Throw<ActionException>().Which.Message.Should().Contain(RepositoryCheckDriver.SnapshotModeMessage);
        noArgs.Should().Throw<ActionException>().Which.Message.Should().Contain(RepositoryCheckDriver.SnapshotModeMessage);
    }

    [TestMethod]
    public void UnimplementedCheckOrArgument_FailsTheStep()
    {
        var check = () => Handler("check: catalogSync");
        var argument = () => Handler("check: exclusions\nargs: { strict: true }");

        check.Should().Throw<ActionException>().Which.Message.Should().Contain("check 'catalogSync' is not implemented by the harness yet");
        argument.Should().Throw<ActionException>().Which.Message.Should().Contain("args.strict is not supported");
    }

    internal static OrderedMap Check(string root, string yaml)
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

    internal static List<OrderedMap> Findings(OrderedMap capture) => ((IList)capture.Value("findings")!).Cast<OrderedMap>().ToList();

    internal static string Describe(OrderedMap finding) => string.Join(", ", finding.Keys.Select(k => $"{k}={finding.Value(k)}"));
}
