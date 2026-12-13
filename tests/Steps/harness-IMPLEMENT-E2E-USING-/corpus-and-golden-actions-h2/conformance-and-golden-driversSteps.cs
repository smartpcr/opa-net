// -----------------------------------------------------------------------
// <copyright file="conformance-and-golden-driversSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.corpus_and_golden_actions_h2;

using System.Collections;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.engine_and_fixture_actions_h1;
using OpaNet.Conformance;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>conformance-and-golden-drivers.feature</c> (story harness:IMPLEMENT-E2E-USING-, Phase
/// "Corpus and Golden Actions H2", Stage 3.3 Conformance and Golden Drivers). The real <c>case.begin</c>,
/// <c>case.end</c>, <c>conformance.run</c>, <c>golden.compare</c> and <c>syntax.format</c> handlers run in-process through
/// <see cref="AcceptanceBinding"/>, loaded from <c>OpaNet.Acceptance.UnitTest</c>'s output folder, and every capture is
/// checked against the action catalog. The direct conformance run reflects over <c>OpaNet.Conformance.Core</c> as loaded
/// in the harness's <c>ProductLoadContext</c>, the same context <c>IProductHost</c> runs in; the goldens are the opa
/// 1.23.0 goldens embedded in this assembly and in <c>OpaNet.Acceptance</c> from the same committed files.
/// </summary>
[Binding]
[Scope(Feature = FeatureTitle)]
public sealed partial class ConformanceAndGoldenDriversSteps
{
    private const string FeatureTitle = "corpus_and_golden_actions_h2_conformance_and_golden_drivers";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly ScenarioContext scenarioContext;
    private readonly List<string> executedSteps = [];

    private object? run;
    private string? caseName;
    private bool caseOpen;

    private List<string> categories = [];
    private object? conformance;
    private Dictionary<string, string>? direct;
    private IReadOnlyDictionary<string, object>? exclusions;

    private string? goldenKind;
    private string? goldenName;
    private byte[]? golden;
    private string? actual;
    private int changedOffset;
    private string? formatted;
    private object? comparison;

    private Exception? failure;
    private string? failedAction;

    public ConformanceAndGoldenDriversSteps(ScenarioContext scenarioContext) => this.scenarioContext = scenarioContext;

    [AfterStep]
    public void RecordStep()
    {
        var step = this.scenarioContext.StepContext;
        this.executedSteps.Add(step.Status == ScenarioExecutionStatus.OK ? step.StepInfo.Text : $"{step.StepInfo.Text} -> {step.Status}");
    }

    [AfterScenario]
    public void Cleanup()
    {
        try
        {
            // A scenario passes only when every step of the feature ran, in order, and ended done: an unbound,
            // pending or skipped step cannot let it through.
            if (this.scenarioContext.TestError is null)
            {
                this.scenarioContext.ScenarioExecutionStatus.Should().Be(ScenarioExecutionStatus.OK);
                this.executedSteps.Should().Equal(FeatureSteps(this.scenarioContext.ScenarioInfo.Title), "the trace names every feature step in order, each done");
            }
        }
        finally
        {
            if (this.caseOpen)
            {
                var end = this.EndCase();
                if (Strings(AcceptanceBinding.Call(end, "Value", "leaks")).Count > 0 && this.scenarioContext.TestError is null)
                {
                    throw new InvalidOperationException("case.end reported leaked resources; conformance.run and golden.compare hold none.");
                }
            }
        }
    }

    // ---------------- Shared Given ----------------

    [Given(@"^a case begun for ""([^""]+)""$")]
    public void GivenACase(string name)
    {
        this.run = AcceptanceBinding.StartRun(_ => null);
        AcceptanceBinding.Get(this.run, "Journal").Should().BeNull("the scenario's fake cases are not acceptance cases");
        this.caseName = name;
        var begun = AcceptanceBinding.Handler("case.begin", AcceptanceBinding.FakeRequest("case.begin", string.Empty, this.run, name))!;
        AcceptanceBinding.Call(begun, "Value", "case").Should().Be($"fake/{name}");
        this.caseOpen = true;
    }

    // ---------------- Scenario: conformance.run agrees with the runner ----------------

    [Given(@"^the corpus category ""([^""]+)"", which exclusions\.json excludes cases of$")]
    public void GivenTheCategory(string name)
    {
        this.SelectCategories([name]);
        this.exclusions!.Should().NotBeEmpty("'{0}' is chosen because exclusions.json excludes some of its cases", name);
    }

    // REGO-001 (tests/bdd/suites/01-rego-language.yml) runs exactly these categories.
    [Given(@"^REGO-001's corpus categories (.+), which exclusions\.json excludes no cases of$")]
    public void GivenRego001Categories(string list)
    {
        var names = QuotedName().Matches(list).Select(m => m.Groups[1].Value).ToList();
        names.Should().Equal(["eqexpr", "evaltermexpr", "comparisonexpr"], "these are REGO-001's conformance.run categories");
        this.SelectCategories(names);
        this.exclusions!.Should().BeEmpty("REGO-001 asserts excluded 0 for its categories");
    }

    [When(@"^conformance\.run runs the categories through IProductHost$")]
    public void WhenConformanceRunRuns()
    {
        var host = AcceptanceBinding.Type("OpaNet.Acceptance.Product.ProductLoadContext").GetProperty("Host")!.GetValue(null)!;
        host.GetType().Assembly.GetName().Name.Should().Be("OpaNet.Acceptance.ProductBridge", "the driver reaches Core only through the bridge's IProductHost (D-26 (d))");
        AssemblyLoadContext.GetLoadContext(host.GetType().Assembly).Should().BeSameAs(ProductContext());

        this.conformance = this.Step("conformance.run", $"categories: [{string.Join(", ", this.categories)}]");
    }

    [When(@"^ConformanceRunner runs the same cases directly in the product load context with the same exclusions$")]
    public void WhenTheRunnerRunsDirectly()
    {
        var core = ProductCore();
        AssemblyLoadContext.GetLoadContext(core).Should().BeSameAs(ProductContext());
        core.Should().NotBeSameAs(typeof(ConformanceCorpus).Assembly, "the direct run uses the product context's Core, not this test process's copy");

        var corpus = core.GetType("OpaNet.Conformance.ConformanceCorpus", throwOnError: true)!;
        var target = corpus.GetProperty("Target")!.GetValue(null);
        var exclusionMap = corpus.GetProperty("Exclusions")!.GetValue(null);
        var runner = core.GetType("OpaNet.Conformance.ConformanceRunner", throwOnError: true)!.GetMethod("Run", BindingFlags.Public | BindingFlags.Static)!;

        this.direct = [];
        foreach (var testCase in ProductCases(this.categories))
        {
            var outcome = runner.Invoke(null, [testCase, target, exclusionMap])!;
            this.direct[(string)Property(testCase, "Id")!] = Property(outcome, "Kind")!.ToString()!;
        }
    }

    [Then(@"^the capture's fileCount, caseCount, pass, fail, excluded and unsupported equal the direct run's counts$")]
    public void ThenTheCountsAgree()
    {
        var kinds = this.direct!.Values.ToList();
        var files = this.direct.Keys.Select(id => id[..id.IndexOf('#', StringComparison.Ordinal)]).Distinct(StringComparer.Ordinal).Count();

        Long(this.conformance!, "fileCount").Should().Be(files);
        Long(this.conformance!, "caseCount").Should().Be(kinds.Count);
        Long(this.conformance!, "pass").Should().Be(kinds.Count(k => k == "Passed"));
        Long(this.conformance!, "fail").Should().Be(kinds.Count(k => k is "Failed" or "Inconclusive"));
        Long(this.conformance!, "excluded").Should().Be(kinds.Count(k => k is "Excluded" or "Skipped"));
        Long(this.conformance!, "unsupported").Should().Be(kinds.Count(k => k == "Unsupported"));
        Long(this.conformance!, "pass").Should().BePositive("the category exercises the engine, not only exclusions");
    }

    [Then(@"^the capture's failures name exactly the direct run's failed and inconclusive cases$")]
    public void ThenTheFailuresAgree()
    {
        var failures = ((IEnumerable)AcceptanceBinding.Call(this.conformance!, "Value", "failures")!).Cast<object>()
            .Select(f => (string)AcceptanceBinding.Call(f, "Text", "id")!)
            .ToList();
        failures.Should().Equal(this.direct!.Where(p => p.Value is "Failed" or "Inconclusive").Select(p => p.Key));
    }

    [Then(@"^the capture's excluded count equals the category's exclusions\.json entries$")]
    public void ThenTheExclusionsAgree()
    {
        this.direct!.Where(p => p.Value == "Excluded").Select(p => p.Key)
            .Should().BeEquivalentTo(this.exclusions!.Keys, "the direct run and the driver use the same exclusions.json");
        var skipped = this.direct!.Count(p => p.Value == "Skipped");
        Long(this.conformance!, "excluded").Should().Be(this.exclusions!.Count + skipped);
    }

    [Then(@"^every case passes, with fail, excluded and unsupported 0 as REGO-001 asserts$")]
    public void ThenEveryCasePasses()
    {
        Long(this.conformance!, "caseCount").Should().BePositive();
        Long(this.conformance!, "pass").Should().Be(Long(this.conformance!, "caseCount"));
        Long(this.conformance!, "fail").Should().Be(0);
        Long(this.conformance!, "excluded").Should().Be(0);
        Long(this.conformance!, "unsupported").Should().Be(0);
    }

    // ---------------- Scenario: golden.compare mismatch is data, not an exception ----------------

    [Given(@"^the existing ""([^""]+)"" golden ""([^""]+)"" with one byte changed at offset (\d+)$")]
    public void GivenAChangedGolden(string kind, string name, int offset)
    {
        this.LoadGolden(kind, name);
        var text = Utf8.GetString(this.golden!);
        text.Length.Should().BeGreaterThan(offset);
        char.IsAscii(text[offset]).Should().BeTrue("one ASCII character is one byte");
        var replacement = text[offset] == 'X' ? 'Y' : 'X';
        this.actual = text[..offset] + replacement + text[(offset + 1)..];
        this.changedOffset = offset;
        Utf8.GetBytes(this.actual).Should().HaveCount(this.golden!.Length).And.NotEqual(this.golden, "the bytes deliberately differ");
    }

    [When(@"^golden\.compare runs against the changed bytes$")]
    public void WhenGoldenCompareRunsAgainstTheChangedBytes()
    {
        try
        {
            this.comparison = this.Step("golden.compare", $"kind: {this.goldenKind}\nname: {AcceptanceBinding.Quote(this.goldenName!)}\nactual: {AcceptanceBinding.Quote(this.actual!)}");
        }
        catch (Exception e) when (AcceptanceBinding.IsActionException(e))
        {
            this.failure = e;
        }
    }

    [Then(@"^the step succeeds with the capture match false$")]
    public void ThenTheStepSucceedsWithMatchFalse()
    {
        this.failure.Should().BeNull("a mismatch is capture data, never an exception");
        this.comparison.Should().NotBeNull();
        AcceptanceBinding.Call(this.comparison!, "Value", "match").Should().Be(false);
    }

    [Then(@"^the diff names the first difference at byte (\d+)$")]
    public void ThenTheDiffNamesTheByte(int offset)
    {
        offset.Should().Be(this.changedOffset);
        var diff = (string)AcceptanceBinding.Call(this.comparison!, "Value", "diff")!;
        diff.Should().NotBeEmpty().And.Contain($"first difference at byte {offset}");
    }

    // ---------------- Scenario: golden.compare matches OPA output ----------------

    [Given(@"^the opa 1\.23\.0 ""([^""]+)"" golden ""([^""]+)"", fresh against its corpus input$")]
    public void GivenAFreshGolden(string kind, string name)
    {
        var set = this.LoadGolden(kind, name);
        set.Sidecar.Opa.Should().Be(EmbeddedCorpus.OpaVersion).And.Be("1.23.0", "goldens come from the real opa 1.23.0 binary, generated off-gate");
        set.FindProblems().Should().BeEmpty("the {0} goldens match the inputs they were generated from (R-16)", kind);
    }

    // The module PAR-004 (tests/bdd/suites/02-parser.yml) formats and compares with this golden.
    [Given(@"^the golden's corpus module is PAR-004's tab-indented module with a line comment and blank lines$")]
    public void GivenPar004Module()
    {
        var module = this.CorpusModule();
        module.Should().Be("package test\n\nf := 1 # a rule\n\np := y if {\n\ty = count([1, 2, 3]) with count as f\n}\n");
        module.Should().Contain("\n\t", "the rule body is tab-indented")
            .And.Contain(" # ", "a rule carries a line comment")
            .And.Contain("\n\n", "blank lines separate the statements");
    }

    [When(@"^syntax\.format formats the golden's corpus module$")]
    public void WhenSyntaxFormatRuns()
    {
        var capture = this.Step("syntax.format", $"source: {AcceptanceBinding.Quote(this.CorpusModule())}\nregoVersion: 1");
        this.formatted = (string)AcceptanceBinding.Call(capture, "Value", "formatted")!;
        this.formatted.Should().NotBeEmpty();
    }

    [When(@"^golden\.compare compares the formatted output with the golden without normalize$")]
    public void WhenGoldenCompareComparesTheFormattedOutput() =>
        this.comparison = this.Step("golden.compare", $"kind: {this.goldenKind}\nname: {AcceptanceBinding.Quote(this.goldenName!)}\nactual: {AcceptanceBinding.Quote(this.formatted!)}");

    [Then(@"^the capture is match true with an empty diff$")]
    public void ThenMatchTrue()
    {
        AcceptanceBinding.Call(this.comparison!, "Value", "diff").Should().Be(string.Empty);
        AcceptanceBinding.Call(this.comparison!, "Value", "match").Should().Be(true);
    }

    [Then(@"^the formatted output is byte-identical to the committed golden$")]
    public void ThenByteIdentical() =>
        Utf8.GetBytes(this.formatted!).Should().Equal(this.golden!, "golden.compare compared raw bytes, with no normalizer");

    // ---------------- Scenario: Missing source fails loudly ----------------

    // A vendored source is the directory opa-1.23.0/<source>/ (Embedded.props); cli goldens such as eval-authz.json are not.
    [Given(@"^no ""([^""]+)"" testdata is embedded in OpaNet\.Conformance\.Core$")]
    public void GivenTheSourceIsNotVendored(string source) =>
        ProductCore().GetManifestResourceNames().Should().NotContain(
            r => r.StartsWith($"opa-1.23.0/{source}/", StringComparison.OrdinalIgnoreCase),
            "the {0} testdata is not vendored (Stage 3.4 vendored only compilecases and scheduler; Stage 7.4 generates authz in memory)", source)
            .And.Contain(r => r.StartsWith("opa-1.23.0/scheduler/", StringComparison.Ordinal), "vendored sources are embedded under opa-1.23.0/<source>/");

    [When(@"^conformance\.run runs with source ""([^""]+)"" and all true$")]
    public void WhenConformanceRunRunsTheSource(string source)
    {
        this.failure = null;
        this.conformance = null;
        this.failedAction = "conformance.run";
        try
        {
            this.conformance = this.Step("conformance.run", $"source: {source}\nall: true");
        }
        catch (Exception e) when (AcceptanceBinding.IsActionException(e))
        {
            this.failure = e;
        }
    }

    [When(@"^golden\.compare runs for the missing ""([^""]+)"" golden ""([^""]+)""$")]
    public void WhenGoldenCompareRunsForAMissingGolden(string kind, string name)
    {
        var set = GoldenSet.Load(typeof(ConformanceAndGoldenDriversSteps).Assembly, kind);
        set.FindProblems().Should().BeEmpty("the {0} goldens are fresh, so the step reaches the name lookup", kind);
        set.TryResolve(name, out _).Should().BeFalse("'{0}' is not a {1} golden", name, kind);

        this.failure = null;
        this.comparison = null;
        this.failedAction = "golden.compare";
        try
        {
            this.comparison = this.Step("golden.compare", $"kind: {kind}\nname: {AcceptanceBinding.Quote(name)}\nactual: \"\"");
        }
        catch (Exception e) when (AcceptanceBinding.IsActionException(e))
        {
            this.failure = e;
        }
    }

    [Then(@"^the step fails with ActionException\.Failed naming ""([^""]+)""$")]
    public void ThenTheStepFails(string missing)
    {
        this.failure.Should().NotBeNull("a missing golden or an unvendored source fails the step loudly");
        AcceptanceBinding.Get(this.failure!, "Reason").Should().Be(AcceptanceBinding.FailedReason, "the failure is ActionException.Failed");
        if (this.failedAction == "golden.compare")
        {
            this.failure!.Message.Should().Contain($"has no golden '{missing}'");
        }
        else
        {
            this.failure!.Message.Should().Contain($"source '{missing}'").And.Contain("not vendored");
        }
    }

    [Then(@"^the failure is neither ActionException\.Unsupported nor a match false capture$")]
    public void ThenNotUnsupported()
    {
        (this.failedAction == "golden.compare" ? this.comparison : this.conformance).Should().BeNull("the {0} step produced no capture", this.failedAction);
        this.failure!.Message.Should().NotContain("not supported by OpaNet yet", "a missing golden or source is a failure, not an unsupported parameter");
    }

    // ---------------- Helpers ----------------

    // The step texts of one scenario of the committed feature file, in order.
    private static List<string> FeatureSteps(string title)
    {
        var path = Path.Combine(AcceptanceBinding.RepoRoot, "tests", "Features", "harness-IMPLEMENT-E2E-USING-", "corpus-and-golden-actions-h2", "conformance-and-golden-drivers.feature");
        var lines = File.ReadAllLines(path).Select(l => l.Trim()).ToList();
        var start = lines.IndexOf($"Scenario: {title}");
        start.Should().BeGreaterThanOrEqualTo(0, "the feature has the scenario '{0}'", title);
        return lines.Skip(start + 1)
            .TakeWhile(l => !l.StartsWith("Scenario", StringComparison.Ordinal) && !l.StartsWith('@'))
            .Select(l => StepKeyword().Match(l))
            .Where(m => m.Success)
            .Select(m => m.Groups[1].Value)
            .ToList();
    }

    [GeneratedRegex(@"^(?:Given|When|Then|And|But) (.+)$")]
    private static partial Regex StepKeyword();

    [GeneratedRegex(@"""([^""]+)""")]
    private static partial Regex QuotedName();

    private static AssemblyLoadContext ProductContext() =>
        (AssemblyLoadContext)AcceptanceBinding.Type("OpaNet.Acceptance.Product.ProductLoadContext").GetProperty("Shared")!.GetValue(null)!;

    private static Assembly ProductCore() => ProductContext().LoadFromAssemblyName(new AssemblyName("OpaNet.Conformance.Core"));

    private static List<object> ProductCases(IReadOnlyCollection<string> categories) =>
        ((IEnumerable)ProductCore().GetType("OpaNet.Conformance.ConformanceCorpus", throwOnError: true)!.GetProperty("Cases")!.GetValue(null)!)
            .Cast<object>()
            .Where(c => categories.Any(category => ((string)Property(c, "File")!).StartsWith(category + "/", StringComparison.Ordinal)))
            .ToList();

    private static Dictionary<string, object> ProductExclusions()
    {
        var map = (IEnumerable)ProductCore().GetType("OpaNet.Conformance.ConformanceCorpus", throwOnError: true)!.GetProperty("Exclusions")!.GetValue(null)!;
        var result = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var pair in map)
        {
            result[(string)Property(pair, "Key")!] = Property(pair, "Value")!;
        }

        return result;
    }

    private static object? Property(object target, string name) => target.GetType().GetProperty(name)!.GetValue(target);

    private static long Long(object capture, string key) => (long)AcceptanceBinding.Call(capture, "Value", key)!;

    private static List<string> Strings(object? value) => value is IEnumerable items ? items.Cast<object?>().Select(i => i?.ToString() ?? string.Empty).ToList() : [];

    private void SelectCategories(List<string> names)
    {
        this.categories = names;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            var cases = ProductCases([name]);
            cases.Should().NotBeEmpty("the embedded corpus has a '{0}' category", name);
            ids.UnionWith(cases.Select(c => (string)Property(c, "Id")!));
        }

        this.exclusions = ProductExclusions()
            .Where(pair => ids.Contains(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
    }

    // The corpus module the golden was generated from; layout "<input without .yaml>/<case index>/<module index>".
    private string CorpusModule()
    {
        var segments = this.goldenName!.Split('/');
        var file = string.Join('/', segments[..^2]) + ".yaml";
        var caseIndex = int.Parse(segments[^2], System.Globalization.CultureInfo.InvariantCulture);
        var moduleIndex = int.Parse(Path.GetFileNameWithoutExtension(segments[^1]), System.Globalization.CultureInfo.InvariantCulture);
        var set = GoldenSet.Load(typeof(ConformanceAndGoldenDriversSteps).Assembly, this.goldenKind!);
        set.Sidecar.InputsOf(this.goldenName!).Should().Equal(file);

        return ConformanceCorpus.Cases.Single(c => c.File == file && c.Index == caseIndex).Modules[moduleIndex];
    }

    private GoldenSet LoadGolden(string kind, string name)
    {
        var set = GoldenSet.Load(typeof(ConformanceAndGoldenDriversSteps).Assembly, kind);
        set.TryResolve(name, out var bytes).Should().BeTrue("'{0}' is an existing {1} golden", name, kind);
        this.goldenKind = kind;
        this.goldenName = name;
        this.golden = bytes;
        return set;
    }

    private object EndCase()
    {
        this.caseOpen = false;
        return AcceptanceBinding.Handler("case.end", AcceptanceBinding.FakeRequest("case.end", string.Empty, this.run!, this.caseName!))!;
    }

    /// <summary>Runs <paramref name="action"/> through the real handler and checks its capture against the catalog.</summary>
    private object Step(string action, string yaml)
    {
        var capture = AcceptanceBinding.Handler(action, AcceptanceBinding.FakeRequest(action, yaml, this.run!, this.caseName!))!;
        AcceptanceBinding.CallStatic("OpaNet.Acceptance.UnitTest.CatalogShape", "AssertMatches", action, capture);
        return capture;
    }
}
