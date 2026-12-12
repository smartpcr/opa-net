// -----------------------------------------------------------------------
// <copyright file="fuzz-replay-targets-and-regression-corpusSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.packed_tool_fuzz_and_repository_actions_h5;

using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using FluentAssertions;
using Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;
using OpaNet.Fuzz;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>fuzz-replay-targets-and-regression-corpus.feature</c> (story harness:IMPLEMENT-E2E-USING-,
/// Phase "Packed Tool Fuzz and Repository Actions H5", Stage 6.4 Fuzz Replay Targets and Regression Corpus). The real
/// <c>case.*</c> and <c>fuzz.run</c> handlers and the stage's own checks (<c>FuzzRegressionTests.Check</c>,
/// <c>FuzzFixtureReferenceTests.Check</c>) run in-process through <see cref="AcceptanceBinding"/>, loaded from
/// <c>OpaNet.Acceptance.UnitTest</c>'s output folder; <c>fuzz.run</c> reaches <c>OpaNet.Fuzz</c> only through the
/// product bridge. The repo-tree scenarios read the checkout and never write it; the fake roots are
/// <see cref="TempDirFixture"/> directories.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed class FuzzReplayTargetsAndRegressionCorpusSteps : IDisposable
{
    private const string FeatureTitle = "packed_tool_fuzz_and_repository_actions_h5_fuzz_replay_targets_and_regression_corpus";

    private const string RegressionTestsType = "OpaNet.Acceptance.UnitTest.FuzzRegressionTests";

    private const string ReferenceTestsType = "OpaNet.Acceptance.UnitTest.FuzzFixtureReferenceTests";

    private const string Differential = "differential";

    private const string FuzzRoot = "testdata/fuzz";

    /// <summary>The <c>OpaNetActions</c> method behind each action these scenarios drive.</summary>
    private static readonly Dictionary<string, string> StageHandlers = new(StringComparer.Ordinal)
    {
        ["case.begin"] = "CaseBegin",
        ["case.end"] = "CaseEnd",
        ["fuzz.run"] = "FuzzRun",
    };

    private readonly IReqnrollOutputHelper output;
    private readonly List<(string Target, object Capture)> replays = [];
    private readonly List<string> suiteCases = [];

    private TempDirFixture? temp;
    private string? catalogText;
    private IReadOnlyList<string>? catalogTargets;
    private IReadOnlyList<string>? registry;
    private IReadOnlyList<string>? problems;
    private IReadOnlyDictionary<string, string>? fuzzTreeBefore;
    private IReadOnlyList<string>? fuz017Targets;
    private string? suiteText;
    private object? run;
    private string? caseName;

    public FuzzReplayTargetsAndRegressionCorpusSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    /// <summary>Safety net: a scenario that failed before <c>case.end</c> still ends its case; the fake root is deleted.</summary>
    [AfterScenario]
    public void EndOpenCases()
    {
        if (this.run is not null && this.caseName is not null && ((IDictionary)AcceptanceBinding.Get(this.run, "Cases")!).Count > 0)
        {
            try
            {
                this.Raw("case.end", string.Empty);
            }
            catch (Exception e) when (AcceptanceBinding.IsActionException(e))
            {
                this.output.WriteLine($"cleanup case.end of a failed scenario: {e.Message}");
            }
        }

        this.Dispose();
    }

    public void Dispose()
    {
        this.temp?.Dispose();
        this.temp = null;
    }

    // ---------------- Registry matches the catalog (in-process) ----------------

    [Given("the embedded copy of {string} in OpaNet.Acceptance.UnitTest")]
    public void GivenTheEmbeddedCatalog(string resource)
    {
        this.catalogText = EmbeddedResources.ReadText(AcceptanceBinding.Host, resource);
        this.catalogText.Should().Contain("name: fuzz.run", "the embedded catalog declares fuzz.run");
    }

    [When("the test compares the {string} {string} enum with the FuzzDriver registry")]
    public void WhenTheEnumIsComparedWithTheRegistry(string action, string parameter)
    {
        var root = Load(this.catalogText!);
        var entry = Maps(AcceptanceBinding.Call(root, "List", "actions")).Single(a => (string?)AcceptanceBinding.Call(a, "Text", "name") == action);
        var param = Maps(AcceptanceBinding.Call(entry, "List", "params")).Single(p => (string?)AcceptanceBinding.Call(p, "Text", "name") == parameter);
        this.catalogTargets = ((IEnumerable)AcceptanceBinding.Call(param, "List", "enum")!).Cast<object>().Select(o => (string)o).ToList();
        this.registry = ProductTargetNames();
        this.output.WriteLine($"catalog {action} {parameter} enum: {string.Join(", ", this.catalogTargets)}");
        this.output.WriteLine($"FuzzDriver registry (IProductHost.FuzzTargetNames): {string.Join(", ", this.registry)}");
    }

    [Then("they are equal apart from {string}, registered by Stage 6.5")]
    public void ThenTheyAreEqualApartFrom(string excluded)
    {
        this.catalogTargets.Should().Contain(excluded, "Stage 6.5 registers {0} in the catalog", excluded);
        this.registry.Should().Equal(this.catalogTargets!.Where(t => t != excluded), "the registry is the catalog's target enum, in order, without {0}", excluded);
    }

    [Then("the registry is OpaNet.Fuzz's FuzzTargets.Names, {int} targets in catalog order, none of them {string}")]
    public void ThenTheRegistryIsFuzzTargetsNames(int count, string excluded)
    {
        FuzzTargets.Names.Should().Equal(this.registry, "the product bridge reports FuzzTargets.Names unchanged");
        FuzzTargets.Names.Should().HaveCount(count).And.OnlyHaveUniqueItems();
        FuzzTargets.IsRegistered(excluded).Should().BeFalse("{0} is the FuzzDriver's own path, not an IFuzzTarget", excluded);
        foreach (var name in FuzzTargets.Names.Where(n => n != FuzzTargets.HostApi))
        {
            FuzzTargets.Create(name).Name.Should().Be(name, "FuzzTargets.Create builds the {0} target", name);
        }
    }

    // ---------------- FuzzRegressionTests' replay check over a fake root (service:local-fs) ----------------

    [Given("a TempDirFixture as a fake {string} root")]
    public void GivenAFakeRoot(string folder)
    {
        folder.Should().BeOneOf(FuzzRoot, "repository");
        this.temp = Environment.GetEnvironmentVariable(AcceptanceBinding.FsRootVariable) is { Length: > 0 } fsRoot ? new TempDirFixture(fsRoot) : new TempDirFixture();
        Directory.EnumerateFileSystemEntries(this.temp.Path).Should().BeEmpty("the fake root starts empty");
        Path.GetFullPath(this.temp.Path).Should().NotStartWith(Path.GetFullPath(AcceptanceBinding.RepoRoot) + Path.DirectorySeparatorChar, "the fake root is not the checkout");
    }

    [Given("the fake root holds {string} with {string} and no {string}")]
    public void GivenAnInputWithoutMeta(string relative, string text, string meta)
    {
        this.temp!.WriteFile(relative, text + "\n");
        File.Exists(this.temp.Combine(Path.Combine(Path.GetDirectoryName(relative)!, meta))).Should().BeFalse();
    }

    [Given("the fake root holds {string}, an input the parser rejects with {string}, and a {string} with expectedOutcome {string}")]
    public void GivenARejectedInput(string relative, string outcome, string metaSuffix, string expected)
    {
        const string Text = "package p\n\nr := {\n";
        Describe(FuzzTargets.Create("parser").Execute(Text, CancellationToken.None)).Should().Be(outcome, "the parser target rejects the unclosed object");
        this.temp!.WriteFile(relative, Text);
        this.temp.WriteFile(relative + metaSuffix, $"{{\"fixedIn\": \"#1\", \"expectedOutcome\": \"{expected}\"}}");
    }

    [Given("the fake root holds {string}, an input the parser accepts, and a {string} with expectedOutcome {string}")]
    public void GivenAnAcceptedInput(string relative, string metaSuffix, string expected)
    {
        const string Text = "package p\n\nr := 1\n";
        Describe(FuzzTargets.Create("parser").Execute(Text, CancellationToken.None)).Should().Be(expected, "the parser target accepts a valid module");
        this.temp!.WriteFile(relative, Text);
        this.temp.WriteFile(relative + metaSuffix, $"{{\"fixedIn\": \"#1\", \"expectedOutcome\": \"{expected}\"}}");
    }

    [When("FuzzRegressionTests' replay check runs with that root")]
    public void WhenTheReplayCheckRuns() => this.problems = RegressionCheck(this.temp!.Path);

    [Then("it fails with one problem naming {string} and {string}")]
    public void ThenOneProblemNamingTwo(string first, string second) => this.ThenOneProblemNaming(first, second);

    [Then("it fails with one problem naming {string}, {string} and {string}")]
    public void ThenOneProblemNamingThree(string first, string second, string third) => this.ThenOneProblemNaming(first, second, third);

    // ---------------- FuzzFixtureReferenceTests (service:repo-tree and service:local-fs) ----------------

    [Given("the checked-out suite {string} and {string}, whose working tree is read and never written")]
    public void GivenTheCheckedOutSuite(string suite, string folder)
    {
        var path = Path.Combine(AcceptanceBinding.RepoRoot, suite);
        File.Exists(path).Should().BeTrue("{0} is committed", suite);
        Directory.Exists(Path.Combine(AcceptanceBinding.RepoRoot, folder)).Should().BeTrue("{0} is committed", folder);
        ((string)AcceptanceBinding.Constant(ReferenceTestsType, "SuitePath")!).Should().Be(suite, "FuzzFixtureReferenceTests checks this suite");
        this.suiteText = File.ReadAllText(path);
        this.fuzzTreeBefore = Snapshot(Path.Combine(AcceptanceBinding.RepoRoot, folder));
    }

    [When("FuzzFixtureReferenceTests runs its reference check over the checkout with the registered fuzz targets")]
    public void WhenTheReferenceCheckRunsOverTheCheckout() =>
        this.problems = ReferenceCheck(this.suiteText!, AcceptanceBinding.RepoRoot, ProductTargetNames());

    [Then("it reports no problems")]
    public void ThenNoProblems() => this.problems.Should().NotBeNull().And.BeEmpty();

    [Then("the {string} references include FUZ-001's {string} {string} and FUZ-017's {string} {string}, and every {string} reference resolves in the checkout")]
    public void ThenTheOwedReferencesResolve(string tag, string fromKind, string seeds, string pathKind, string fuzzRoot, string prefix)
    {
        ((string)AcceptanceBinding.Constant(ReferenceTestsType, "StageTag")!).Should().Be(tag);
        var references = References(this.suiteText!);
        references.Should().Contain(r => r.Case == "fuz-001-fuzz-rego-parser" && r.Kind == fromKind && r.Path == seeds);
        references.Should().Contain(r => r.Case.StartsWith("fuz-017-", StringComparison.Ordinal) && r.Kind == pathKind && r.Path == fuzzRoot);
        foreach (var reference in references.Where(r => r.Kind != "requireMeta"))
        {
            reference.Path.Should().StartWith(prefix);
            var full = Path.Combine(AcceptanceBinding.RepoRoot, reference.Path);
            (File.Exists(full) || Directory.Exists(full)).Should().BeTrue("case {0} {1} ({2} {3}) names {4}", reference.Case, reference.Step, reference.Action, reference.Kind, reference.Path);
        }

        this.output.WriteLine($"{references.Count} stage-h5 testdata/ references, all resolved");
    }

    [Then("FUZ-017's {string} glob {string} matches inputs, each with a sibling {string}, in all {int} target directories")]
    public void ThenTheRequireMetaGlobCoversEveryTarget(string kind, string glob, string metaSuffix, int count)
    {
        References(this.suiteText!).Should().Contain(r => r.Case.StartsWith("fuz-017-", StringComparison.Ordinal) && r.Kind == kind && r.Path == glob);
        var targets = ProductTargetNames();
        targets.Should().HaveCount(count);
        foreach (var target in targets)
        {
            var inputs = RegressionInputs(target);
            inputs.Should().NotBeEmpty("{0} matches an input under {1}/{2}/", glob, FuzzRoot, target);
            inputs.Should().OnlyContain(i => File.Exists(i + metaSuffix), "every {0} regression input has its {1}", target, metaSuffix);
        }
    }

    [Given("in-memory suite text with a {string} case {string} whose {string} {string} is {string} at {string}")]
    public void GivenSuiteTextWithAMissingReference(string tag, string name, string action, string key, string path, string step)
    {
        step.Should().Be("steps[1]", "the copy follows the case's fixture.workspace step");
        this.suiteText = $"""
            tests:
              - name: {name}
                tags: [FUZ-901, gate, pending, {tag}]
                steps:
                  - action: fixture.workspace
                  - action: {action}
                    {key}: {path}

            """;
        this.suiteCases.Add(name);
    }

    [Given("the same suite text has a {string} case {string} whose {string} {string} is {string}")]
    public void GivenAnotherStageCase(string tag, string name, string action, string key, string path)
    {
        this.suiteText += $"""
              - name: {name}
                tags: [FUZ-902, gate, pending, {tag}]
                steps:
                  - action: {action}
                    {key}: {path}

            """;
        this.suiteCases.Add(name);
        References(this.suiteText).Select(r => r.Case).Should().NotContain(name, "only stage-h5 cases are checked");
    }

    [Given("a TempDirFixture as a fake repository root without {string}")]
    public void GivenAFakeRepositoryRoot(string path)
    {
        this.GivenAFakeRoot("repository");
        File.Exists(this.temp!.Combine(path)).Should().BeFalse();
    }

    [When("the reference check runs over that suite text and root")]
    public void WhenTheReferenceCheckRunsOverTheFakeRoot() =>
        this.problems = ReferenceCheck(this.suiteText!, this.temp!.Path, ["parser"]);

    [Then("no problem names the {string} case {string}")]
    public void ThenNoProblemNames(string tag, string name)
    {
        this.suiteCases.Should().Contain(name);
        this.problems.Should().NotContain(p => p.Contains(name, StringComparison.Ordinal), "{0} is not a stage-h5 case ({1})", name, tag);
    }

    // ---------------- Every committed regression replays clean (service:repo-tree) ----------------

    [Given("the checked-out {string} for the {int} targets FUZ-017 lists, whose working tree is read and never written")]
    public void GivenTheCommittedRegressions(string glob, int count)
    {
        glob.Should().Be(FuzzRoot + "/*/regressions/");
        var suite = Load(File.ReadAllText(Path.Combine(AcceptanceBinding.RepoRoot, (string)AcceptanceBinding.Constant(ReferenceTestsType, "SuitePath")!)));
        var fuz017 = Maps(AcceptanceBinding.Call(suite, "List", "tests"))
            .Single(t => ((string?)AcceptanceBinding.Call(t, "Text", "name"))?.StartsWith("fuz-017-", StringComparison.Ordinal) == true);
        var replay = Maps(AcceptanceBinding.Call(fuz017, "List", "steps")).Single(s => (string?)AcceptanceBinding.Call(s, "Text", "action") == "fuzz.run");
        this.fuz017Targets = Maps(AcceptanceBinding.Call(replay, "List", "table")).Select(row => (string)AcceptanceBinding.Call(row, "Text", "target")!).ToList();
        this.fuz017Targets.Should().HaveCount(count).And.BeEquivalentTo(FuzzTargets.Names, "FUZ-017 replays every registered target");
        foreach (var target in this.fuz017Targets)
        {
            RegressionInputs(target).Should().NotBeEmpty("{0}/{1}/regressions/ is committed", FuzzRoot, target);
        }

        this.fuzzTreeBefore = Snapshot(Path.Combine(AcceptanceBinding.RepoRoot, FuzzRoot));
    }

    [Given("an AcceptanceRun with case {string} begun through {string}")]
    public void GivenACaseBegun(string name, string action)
    {
        action.Should().Be("case.begin");
        var fsRoot = AcceptanceBinding.FsRootVariable;
        this.run = AcceptanceBinding.StartRun(variable => variable == fsRoot ? Environment.GetEnvironmentVariable(variable) : null);
        AcceptanceBinding.Get(this.run, "Journal").Should().BeNull("the scenario's fake cases are not acceptance cases");
        Path.GetFullPath((string)AcceptanceBinding.Get(this.run, "RepoRoot")!).Should().Be(Path.GetFullPath(AcceptanceBinding.RepoRoot), "fuzz.run replays the checkout's corpus");
        this.caseName = name;
        Value(this.Step(action, string.Empty), "case").Should().Be($"fake/{name}");
    }

    [When("{string} with {string} runs per target")]
    public void WhenFuzzRunReplaysPerTarget(string action, string replay)
    {
        action.Should().Be("fuzz.run");
        foreach (var target in this.fuz017Targets!)
        {
            var capture = this.Step(action, $"target: {target}\n{replay}");
            this.replays.Add((target, capture));
            this.output.WriteLine($"fuzz.run {target} replay: iterations={Value(capture, "iterations")}, crashes={Value(capture, "crashes")}, findings={Findings(capture).Count}");
        }
    }

    [Then("{int} captures report {string}, {string} and empty {string}, each replaying every committed input of its target")]
    public void ThenEveryReplayIsClean(int count, string crashes, string timeouts, string findings)
    {
        crashes.Should().Be("crashes: 0");
        timeouts.Should().Be("timeouts: 0");
        findings.Should().Be("findings");
        this.replays.Should().HaveCount(count);
        foreach (var (target, capture) in this.replays)
        {
            Value(capture, "iterations").Should().Be((long)RegressionInputs(target).Count, "{0} replays each committed input once", target);
            Value(capture, "crashes").Should().Be(0L, target);
            Value(capture, "timeouts").Should().Be(0L, target);
            Findings(capture).Should().BeEmpty("{0} replays clean", target);
        }
    }

    [Then("FuzzRegressionTests' replay check over the checkout reports every input at its recorded outcome")]
    public void ThenTheCommittedCorpusReplaysToItsOutcomes() =>
        RegressionCheck(Path.Combine(AcceptanceBinding.RepoRoot, FuzzRoot)).Should().BeEmpty("every committed input has a valid .meta.json and replays to its expectedOutcome");

    [Then("the checkout's {string} files are unchanged")]
    public void ThenTheFuzzTreeIsUnchanged(string folder)
    {
        this.fuzzTreeBefore.Should().NotBeNull();
        Snapshot(Path.Combine(AcceptanceBinding.RepoRoot, folder)).Should().BeEquivalentTo(this.fuzzTreeBefore, "the corpus is read, never written");
    }

    [Then("{string} reports no leaks")]
    public void ThenCaseEndReportsNoLeaks(string action)
    {
        action.Should().Be("case.end");
        var end = this.Step(action, string.Empty);
        ((IEnumerable)Value(end, "leaks")!).Cast<object>().Should().BeEmpty("nothing the case started is still running at case end (HC-11)");
        ((IDictionary)AcceptanceBinding.Get(this.run!, "Cases")!).Count.Should().Be(0, "every begun case has ended");
    }

    // ---------------- helpers ----------------

    private static IReadOnlyList<string> ProductTargetNames()
    {
        var host = ProductHost();
        return [.. (IEnumerable<string>)host.GetType().GetProperty("FuzzTargetNames")!.GetValue(host)!];
    }

    private static object ProductHost() =>
        AcceptanceBinding.Type("OpaNet.Acceptance.Product.ProductLoadContext").GetProperty("Host", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;

    private static IReadOnlyList<string> RegressionCheck(string fuzzRoot) =>
        [.. (IEnumerable<string>)InvokeInternal(RegressionTestsType, "Check", fuzzRoot, ProductHost())!];

    private static IReadOnlyList<string> ReferenceCheck(string suiteText, string repoRoot, IReadOnlyList<string> targets) =>
        [.. (IEnumerable<string>)InvokeInternal(ReferenceTestsType, "Check", suiteText, repoRoot, targets)!];

    private static List<(string Case, string Step, string Action, string Kind, string Path)> References(string suiteText) =>
        ((IEnumerable)InvokeInternal(ReferenceTestsType, "References", suiteText)!).Cast<ITuple>()
            .Select(t => ((string)t[0]!, (string)t[1]!, (string)t[2]!, (string)t[3]!, (string)t[4]!))
            .ToList();

    private static object? InvokeInternal(string typeName, string name, params object[] args)
    {
        var method = AcceptanceBinding.Type(typeName).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static)
            ?? throw new MissingMethodException(typeName, name);
        try
        {
            return method.Invoke(null, args);
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            throw;
        }
    }

    private static List<string> RegressionInputs(string target)
    {
        var folder = Path.Combine(AcceptanceBinding.RepoRoot, "testdata", "fuzz", target, "regressions");
        return !Directory.Exists(folder) ? [] :
            [.. Directory.EnumerateFiles(folder).Where(f => !f.EndsWith(".meta.json", StringComparison.OrdinalIgnoreCase))];
    }

    private static string Describe(FuzzResult result) => result.Kind switch
    {
        FuzzOutcomeKind.Ok => "ok",
        FuzzOutcomeKind.ExpectedError => $"error:{result.Code}",
        _ => result.ToString(),
    };

    private static object Load(string yaml) =>
        AcceptanceBinding.Get(AcceptanceBinding.CallStatic("Bdd.Suite.Model.SuiteDocument", "Load", yaml)!, "Value")!;

    private static IEnumerable<object> Maps(object? list) =>
        ((IEnumerable)list!).Cast<object>().Where(o => AcceptanceBinding.TypeName(o) == "Bdd.Suite.Model.OrderedMap");

    private static IReadOnlyDictionary<string, string> Snapshot(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).ToDictionary(
            f => Path.GetRelativePath(folder, f).Replace('\\', '/'),
            f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))),
            StringComparer.Ordinal);

    private static object? Value(object capture, string key) => AcceptanceBinding.Call(capture, "Value", key);

    private static IReadOnlyList<object> Findings(object capture) => ((IList)Value(capture, "findings")!).Cast<object>().ToList();

    private void ThenOneProblemNaming(params string[] fragments)
    {
        this.problems.Should().NotBeNull();
        this.output.WriteLine("problems: " + string.Join(" | ", this.problems!));
        var problem = this.problems.Should().ContainSingle().Subject;
        foreach (var fragment in fragments)
        {
            problem.Should().Contain(fragment);
        }
    }

    private object? Raw(string action, string yaml) =>
        AcceptanceBinding.CallStatic("OpaNet.Acceptance.OpaNetActions", StageHandlers[action], AcceptanceBinding.FakeRequest(action, yaml, this.run!, this.caseName!));

    /// <summary>Runs an implemented handler and checks its capture against the catalog (open shapes may omit keys).</summary>
    private object Step(string action, string yaml)
    {
        ((IEnumerable<string>)AcceptanceBinding.Type("OpaNet.Acceptance.OpaNetActions").GetProperty("Implemented")!.GetValue(null)!)
            .Should().Contain(action, "{0} is implemented, not a stub", action);
        var result = this.Raw(action, yaml)!;
        var problems = (IEnumerable<string>)AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "Check", action, result)!;
        problems.Where(p => action == "fuzz.run" || !p.Contains("missing key", StringComparison.Ordinal))
            .Should().BeEmpty("the {0} capture matches actions.catalog.yaml", action);
        return result;
    }
}
