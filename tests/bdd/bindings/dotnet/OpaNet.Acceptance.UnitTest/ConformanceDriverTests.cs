// -----------------------------------------------------------------------
// <copyright file="ConformanceDriverTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Collections;
using System.Reflection;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;

/// <summary>
/// Stage 3.3: <c>conformance.run</c> through its handler and <see cref="IProductHost.RunConformance"/> against the corpus
/// embedded in <c>OpaNet.Conformance.Core</c>: agreement with <c>ConformanceSummary</c> run directly in the product
/// load context, selection, exclusions, sources that are not vendored, unsupported parameters and the capture's shape.
/// </summary>
[TestClass]
public sealed class ConformanceDriverTests
{
    // refheads: three files, two of whose cases are excluded in exclusions.json.
    private const string Category = "refheads";

    // Calls yaml.marshal and yaml.unmarshal, neither of which the facade implements.
    private const string YamlRoundTrip = "jsonbuiltins/test-jsonbuiltins-0927.yaml#jsonbuiltins/yaml round-trip";

    [TestMethod]
    public void Run_Category_AgreesWithTheRunnerRunDirectlyInTheProductLoadContext()
    {
        var capture = Run($"categories: [{Category}]");
        var direct = DirectSummary(Category);

        capture.Keys.Should().Equal(CaptureBuilder.For("conformance.run").Keys);
        capture.Value("fileCount").Should().Be((long)direct["FileCount"]);
        capture.Value("caseCount").Should().Be((long)direct["CaseCount"]);
        capture.Value("pass").Should().Be((long)direct["PassCount"]);
        capture.Value("fail").Should().Be((long)(direct["FailCount"] + direct["InconclusiveCount"]));
        capture.Value("excluded").Should().Be((long)(direct["ExcludedCount"] + direct["SkippedCount"]));
        capture.Value("unsupported").Should().Be((long)direct["UnsupportedCount"]);
        capture.Value("errorTextCases").Should().Be((long)direct["ErrorTextCaseCount"]);
        capture.Value("errorTextPass").Should().Be((long)direct["ErrorTextPassCount"]);
        ((IList)capture.Value("failures")!).Count.Should().Be(direct["FailCount"] + direct["InconclusiveCount"]);
        capture.Value("excluded").Should().Be(2L);
    }

    [TestMethod]
    public void Run_CaseId_RunsOnlyThatCase()
    {
        var first = CoreCases().First(c => File(c).StartsWith(Category + "/", StringComparison.Ordinal));
        var id = (string)first.GetType().GetProperty("Id")!.GetValue(first)!;

        var capture = Run($"cases: [{Quote(id)}]");

        capture.Value("caseCount").Should().Be(1L);
        capture.Value("fileCount").Should().Be(1L);
    }

    [TestMethod]
    public void Run_IgnoreExclusions_RunsTheExcludedCasesToo()
    {
        var kept = Run($"categories: [{Category}]");
        var all = Run($"categories: [{Category}]\nignoreExclusions: true");

        all.Value("caseCount").Should().Be(kept.Value("caseCount"));
        all.Value("excluded").Should().Be(0L);
        ((long)all.Value("pass")! + (long)all.Value("fail")! + (long)all.Value("unsupported")!)
            .Should().Be((long)kept.Value("pass")! + (long)kept.Value("fail")! + (long)kept.Value("unsupported")! + 2L);
    }

    [TestMethod]
    [DataRow("authz")]
    [DataRow("integration")]
    public void Run_SourceNotVendored_FailsNamingTheSource(string source)
    {
        var act = () => Run($"source: {source}\nall: true");

        act.Should().Throw<ActionException>().Which.Message.Should().Contain($"source '{source}'").And.Contain("not vendored");
    }

    [TestMethod]
    [DataRow("categories: [nosuchcategory]", "has no category 'nosuchcategory'")]
    [DataRow("cases: ['no/such/case']", "has no case 'no/such/case'")]
    [DataRow("source: corpus", "give 'categories', 'cases' or 'all: true'")]
    [DataRow("categories: [subset]\nbuiltinPackages: [nosuch]", "unknown package 'nosuch'")]
    [DataRow("categories: [subset]\nnow: yesterday", "parameter 'now': 'yesterday' is not a timestamp")]
    public void Run_InvalidSelectionOrParameter_FailsTheStep(string yaml, string message)
    {
        var act = () => Run(yaml);

        act.Should().Throw<ActionException>().Which.Message.Should().Contain(message);
    }

    [TestMethod]
    [DataRow("builtinPackages: [crypto]", "conformance.run.builtinPackages: not supported by OpaNet yet (PG-17)")]
    [DataRow("now: '2025-06-01T00:00:00Z'", "conformance.run.now: not supported by OpaNet yet (PG-17)")]
    public void Run_OptionTheCorpusTargetCannotHonour_IsUnsupported(string option, string message)
    {
        var act = () => Run($"categories: [subset]\n{option}");

        act.Should().Throw<ActionException>().Which.Message.Should().Be(message);
    }

    [TestMethod]
    public void Run_TheCorpusClockAndEveryPackage_Runs()
    {
        var capture = Run("categories: [subset]\nnow: '2026-01-01T00:00:00Z'\nbuiltinPackages: [crypto, net, graphql, jsonschema]");

        capture.Value("caseCount").Should().Be(Run("categories: [subset]").Value("caseCount"));
    }

    [TestMethod]
    public void Run_Outcomes_AreMappedToTheCapture()
    {
        var product = new CannedProduct(new ConformanceRunOutcome(
            null,
            null,
            2,
            7,
            1,
            1,
            1,
            1,
            1,
            2,
            0,
            0,
            [
                new("a/1", "passed", null, []),
                new("a/2", "failed", "got 2", []),
                new("a/3", "inconclusive", "no result", []),
                new("b/1", "unsupported", ConformanceDriver.UnsupportedBuiltinPrefix + "http.send", ["http.send"]),
                new("b/2", "excluded", "known gap", []),
                new("b/3", "skipped", "skip", []),
                new("b/4", "unsupported", ConformanceDriver.UnsupportedBuiltinPrefix + "http.send", ["http.send", "time.now_ns"]),
            ]));
        var run = FakeActionRequest.NewRun();
        var request = FakeActionRequest.For("conformance.run", "source: corpus\ncategories: [a]\ncases: [b/1]\nignoreExclusions: true", run);
        var context = run.Begin(CaseKey.From(request));

        var capture = new ConformanceDriver(context, ServiceSeams.Default(), product).Run(StepReader.For(request));

        product.Spec.Should().BeEquivalentTo(new { Source = "corpus", Categories = new[] { "a" }, Cases = new[] { "b/1" }, All = false, IgnoreExclusions = true, Now = (DateTimeOffset?)null });
        capture.Value("fail").Should().Be(2L);
        capture.Value("excluded").Should().Be(2L);
        capture.Value("unsupported").Should().Be(2L);
        var failures = ((IList)capture.Value("failures")!).Cast<OrderedMap>().ToList();
        failures.Select(f => f.Value("id")).Should().Equal("a/2", "a/3");
        failures[1].Keys.Should().Equal("id", "kind", "message");
        failures[1].Value("kind").Should().Be("inconclusive");
        var missing = (OrderedMap)capture.Value("missingBuiltins")!;
        missing.Keys.Should().Equal("http.send", "time.now_ns");
        missing.Value("http.send").Should().Be(2L);
        missing.Value("time.now_ns").Should().Be(1L);
    }

    [TestMethod]
    public void Run_CaseMissingTwoBuiltins_CountsItUnderEach()
    {
        // The facade lacks both yaml builtins; the case's reason names only the first, yaml.marshal.
        var capture = Run($"cases: [{Quote(YamlRoundTrip)}]");

        capture.Value("unsupported").Should().Be(1L);
        var missing = (OrderedMap)capture.Value("missingBuiltins")!;
        missing.Keys.Should().Equal("yaml.marshal", "yaml.unmarshal");
        missing.Value("yaml.marshal").Should().Be(1L);
        missing.Value("yaml.unmarshal").Should().Be(1L);
    }

    [TestMethod]
    public void Run_CancelledStep_TimesOut()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var run = FakeActionRequest.NewRun();
        var request = FakeActionRequest.For("conformance.run", "all: true", run, cancellation: cancellation.Token);
        run.Begin(CaseKey.From(request));

        var act = () => OpaNetActions.ConformanceRun(request);

        act.Should().Throw<ActionException>().Which.Message.Should().Contain("timed out");
    }

    private static OrderedMap Run(string yaml)
    {
        var run = FakeActionRequest.NewRun();
        var request = FakeActionRequest.For("conformance.run", yaml, run);
        run.Begin(CaseKey.From(request));
        return (OrderedMap)OpaNetActions.ConformanceRun(request)!;
    }

    private static Assembly Core() => ProductLoadContext.Shared.LoadFromAssemblyName(new AssemblyName("OpaNet.Conformance.Core"));

    private static IEnumerable<object> CoreCases() =>
        ((IEnumerable)Core().GetType("OpaNet.Conformance.ConformanceCorpus", throwOnError: true)!.GetProperty("Cases")!.GetValue(null)!).Cast<object>();

    private static string File(object testCase) => (string)testCase.GetType().GetProperty("File")!.GetValue(testCase)!;

    // ConformanceSummary.Run over the category's cases with ConformanceCorpus.Target and .Exclusions, reached by
    // reflection: the harness never references OpaNet.Conformance.Core (D-26 (d)).
    private static Dictionary<string, int> DirectSummary(string category)
    {
        var core = Core();
        var corpus = core.GetType("OpaNet.Conformance.ConformanceCorpus", throwOnError: true)!;
        var caseType = core.GetType("OpaNet.Conformance.ConformanceCase", throwOnError: true)!;
        var cases = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(caseType))!;
        foreach (var testCase in CoreCases().Where(c => File(c).StartsWith(category + "/", StringComparison.Ordinal)))
        {
            cases.Add(testCase);
        }

        var summary = core.GetType("OpaNet.Conformance.ConformanceSummary", throwOnError: true)!
            .GetMethod("Run", BindingFlags.Public | BindingFlags.Static)!
            .Invoke(null, [cases, corpus.GetProperty("Target")!.GetValue(null), corpus.GetProperty("Exclusions")!.GetValue(null)])!;
        return summary.GetType().GetProperties()
            .Where(p => p.PropertyType == typeof(int))
            .ToDictionary(p => p.Name, p => (int)p.GetValue(summary)!, StringComparer.Ordinal);
    }

    private static string Quote(string text) => JsonText.Write(text, "text");

    // Only RunConformance is reached; every other member throws (D-25 (b)).
    private sealed class CannedProduct(ConformanceRunOutcome outcome) : IProductHost
    {
        public ConformanceRunSpec? Spec { get; private set; }

        public ConformanceRunOutcome RunConformance(ConformanceRunSpec spec)
        {
            this.Spec = spec;
            return outcome;
        }

        public ParseOutcome Parse(ParseSpec spec) => throw new NotSupportedException();

        public FormatOutcome Format(FormatSpec spec) => throw new NotSupportedException();

        public CompileOutcome Compile(CompileSpec spec) => throw new NotSupportedException();

        public EngineBuildOutcome BuildEngine(EngineSpec spec) => throw new NotSupportedException();

        public CliOutcome RunCli(CliSpec spec) => throw new NotSupportedException();

        public BundlePackOutcome PackBundle(BundlePackSpec spec) => throw new NotSupportedException();

        public BundleFilesOutcome WriteBundleFiles(BundleFilesSpec spec) => throw new NotSupportedException();

        public BundleReadOutcome ReadBundle(BundleReadSpec spec) => throw new NotSupportedException();

        public IProductStore CreateStore(string dataJson) => throw new NotSupportedException();

        public IProductDesignerHost StartDesignerHost(DesignerHostSpec spec) => throw new NotSupportedException();

        public FuzzRunOutcome RunFuzz(FuzzRunSpec spec) => throw new NotSupportedException();

        public IReadOnlyList<string> FuzzTargetNames => throw new NotSupportedException();

        public IReadOnlyList<FuzzProgram> GenerateFuzzPrograms(int seed, int count) => throw new NotSupportedException();
    }
}
