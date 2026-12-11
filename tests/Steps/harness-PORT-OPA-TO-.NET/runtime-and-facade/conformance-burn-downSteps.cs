// -----------------------------------------------------------------------
// <copyright file="conformance-burn-downSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.runtime_and_facade;

using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using OpaNet.Conformance;
using OpaNet.Rego;
using OpaNet.Rego.Runtime;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>conformance-burn-down.feature</c> (Stage 4.6). The A5 gate runs the embedded corpus
/// through <see cref="FacadeConformanceTarget"/>; the A6 scenarios evaluate the differential set through the public
/// facade and compare it to the committed <c>opa eval --format json</c> goldens embedded in this assembly.
/// </summary>
[Binding]
public sealed class ConformanceBurnDownSteps
{
    private const string ErrorSuffix = ".error.txt";
    private const string JsonSuffix = ".json";

    private static readonly Assembly TestAssembly = typeof(ConformanceBurnDownSteps).Assembly;

    private readonly IReqnrollOutputHelper output;
    private readonly List<string> log = [];

    private IReadOnlyList<ConformanceCase>? cases;
    private IReadOnlyDictionary<string, Exclusion>? exclusions;
    private IConformanceTarget? target;
    private List<(ConformanceCase Case, ConformanceOutcome Outcome)>? outcomes;
    private ConformanceCase? selectedCase;
    private ConformanceOutcome? selectedOutcome;

    private GoldenSet? goldens;
    private Dictionary<string, byte[]>? goldenFiles;
    private List<JsonNode>? manifest;
    private Dictionary<string, List<string>>? mismatches;

    public ConformanceBurnDownSteps(IReqnrollOutputHelper output) => this.output = output;

    [Given(@"^the full embedded conformance corpus with its embedded exclusions\.json$")]
    public void GivenTheFullEmbeddedCorpus()
    {
        this.cases = ConformanceCorpus.Cases;
        this.exclusions = ConformanceCorpus.Exclusions;
        this.cases.Should().NotBeEmpty("the corpus is embedded in the conformance assembly");
        this.exclusions.Should().NotBeEmpty("the burn-down commits its exclusions.json");
    }

    [Given(@"^the burn-down conformance target is the public facade$")]
    public void GivenTheTargetIsTheFacade()
    {
        // ConformanceCorpus.Target routes compile cases to the compiler (D-29 (d)); every corpus case runs through
        // FacadeConformanceTarget, so its outcome equals the facade's.
        this.target = ConformanceCorpus.Target;
        var sample = this.cases ?? ConformanceCorpus.Cases;
        var facade = new FacadeConformanceTarget();
        var exclusions = this.exclusions ?? ConformanceCorpus.Exclusions;
        foreach (var testCase in sample.Where((_, i) => i % 50 == 0))
        {
            ConformanceRunner.Run(testCase, this.target, exclusions).Should().Be(
                ConformanceRunner.Run(testCase, facade, exclusions), $"{testCase.Id} must run through the facade");
        }
    }

    [When(@"^every corpus case runs through the facade conformance target$")]
    public void WhenEveryCaseRuns()
    {
        this.outcomes = [.. this.cases!.Select(c => (c, ConformanceRunner.Run(c, this.target!, this.exclusions!)))];
        var summary = ConformanceSummary.FromOutcomes(this.cases!, [.. this.outcomes.Select(o => o.Outcome)]);
        foreach (var line in summary.MetricLines())
        {
            this.Log(line);
        }
    }

    [Then(@"^zero corpus cases fail through the facade$")]
    public void ThenZeroCasesFail()
    {
        var failed = this.outcomes!
            .Where(o => o.Outcome.Kind == ConformanceOutcomeKind.Failed)
            .Select(o => $"{o.Case.Id}: {o.Outcome.Message}")
            .ToList();
        failed.Should().BeEmpty("the A5 gate allows zero failing cases");
    }

    [Then(@"^every corpus case is passed, excluded with an exclusions\.json reason, or unsupported_builtin$")]
    public void ThenEveryCaseIsClassified()
    {
        this.outcomes.Should().HaveCount(this.cases!.Count, "there is one outcome per case");
        var unclassified = this.outcomes!
            .Where(o => o.Outcome.Kind is not (ConformanceOutcomeKind.Passed or ConformanceOutcomeKind.Excluded
                or ConformanceOutcomeKind.Unsupported))
            .Select(o => $"{o.Case.Id}: {o.Outcome.Kind}: {o.Outcome.Message}")
            .ToList();
        unclassified.Should().BeEmpty("A5 allows only Passed, an exclusions.json reason, or unsupported_builtin (no failed, inconclusive or skipped case)");
    }

    [Then(@"^every excluded corpus case has a non-blank exclusions\.json reason and owner$")]
    public void ThenEveryExcludedCaseHasAReason()
    {
        foreach (var (testCase, outcome) in this.outcomes!.Where(o => o.Outcome.Kind == ConformanceOutcomeKind.Excluded))
        {
            this.exclusions.Should().ContainKey(testCase.Id);
            var exclusion = this.exclusions![testCase.Id];
            exclusion.Reason.Should().NotBeNullOrWhiteSpace($"{testCase.Id} is excluded");
            exclusion.Owner.Should().NotBeNullOrWhiteSpace($"{testCase.Id} is excluded");
            outcome.Message.Should().Contain(exclusion.Reason!);
        }
    }

    [Then(@"^every unsupported corpus case names a builtin outside the facade capabilities$")]
    public void ThenEveryUnsupportedCaseNamesAnUnsupportedBuiltin()
    {
        const string Prefix = "unsupported_builtin: ";
        foreach (var (testCase, outcome) in this.outcomes!.Where(o => o.Outcome.Kind == ConformanceOutcomeKind.Unsupported))
        {
            outcome.Message.Should().StartWith(Prefix, testCase.Id);
            var builtin = outcome.Message![Prefix.Length..];
            FacadeConformanceTarget.Supported.ContainsBuiltin(builtin).Should().BeFalse($"{testCase.Id} names {builtin}");
            this.exclusions.Should().NotContainKey(testCase.Id, "unsupported is a classification, never an exclusion");
        }
    }

    [Then(@"^at least one corpus case passes through the facade$")]
    public void ThenAtLeastOneCasePasses() =>
        this.outcomes!.Should().Contain(o => o.Outcome.Kind == ConformanceOutcomeKind.Passed);

    [Then(@"^the burn-down log contains the pass, excluded and unsupported counts$")]
    public void ThenTheLogContainsTheCounts()
    {
        int Count(ConformanceOutcomeKind kind) => this.outcomes!.Count(o => o.Outcome.Kind == kind);
        this.log.Should().Contain(
        [
            $"conformance.pass_count={Count(ConformanceOutcomeKind.Passed)}",
            $"conformance.excluded_count={Count(ConformanceOutcomeKind.Excluded)}",
            $"conformance.unsupported_count={Count(ConformanceOutcomeKind.Unsupported)}",
            "conformance.fail_count=0",
        ]);
    }

    [Given(@"^the corpus case that calls ""([^""]+)""$")]
    public void GivenTheCaseThatCalls(string builtin)
    {
        var call = builtin + "(";
        this.selectedCase = this.cases!.FirstOrDefault(c =>
            c.Modules.Any(m => m.Contains(call, StringComparison.Ordinal)) || c.Query.Contains(call, StringComparison.Ordinal));
        this.selectedCase.Should().NotBeNull($"the embedded corpus has a case calling {builtin}");
    }

    [Given(@"^that corpus case has no exclusions\.json entry$")]
    public void GivenThatCaseIsNotExcluded() =>
        this.exclusions.Should().NotContainKey(this.selectedCase!.Id);

    [Given(@"^the facade capabilities do not contain the builtin ""([^""]+)""$")]
    public void GivenTheFacadeDoesNotSupport(string builtin) =>
        FacadeConformanceTarget.Supported.ContainsBuiltin(builtin).Should().BeFalse();

    [When(@"^that corpus case runs through the facade conformance target$")]
    public void WhenThatCaseRuns() =>
        this.selectedOutcome = ConformanceRunner.Run(this.selectedCase!, ConformanceCorpus.Target, this.exclusions!);

    [Then(@"^the corpus case outcome is Unsupported with reason ""([^""]+)""$")]
    public void ThenTheOutcomeIsUnsupported(string reason)
    {
        this.selectedOutcome!.Kind.Should().Be(ConformanceOutcomeKind.Unsupported, this.selectedOutcome.Message);
        this.selectedOutcome.Message.Should().Be(reason);
    }

    [Then(@"^a conformance summary of that corpus case counts (\d+) in unsupported_count and (\d+) in excluded_count$")]
    public void ThenTheSummaryCounts(int unsupported, int excluded)
    {
        var summary = ConformanceSummary.Run([this.selectedCase!], ConformanceCorpus.Target, this.exclusions!);
        summary.UnsupportedCount.Should().Be(unsupported);
        summary.ExcludedCount.Should().Be(excluded);
        summary.FailCount.Should().Be(0);
        summary.InconclusiveCount.Should().Be(0);
        summary.MetricLines().Should().Contain([$"conformance.unsupported_count={unsupported}", $"conformance.excluded_count={excluded}"]);
    }

    [Given(@"^the committed opa eval goldens for the differential set$")]
    public void GivenTheEvalGoldens()
    {
        this.goldens = GoldenSet.Load(TestAssembly, "eval");
        this.goldenFiles = new Dictionary<string, byte[]>(this.goldens.Goldens, StringComparer.Ordinal);
        this.manifest = [.. JsonNode.Parse(this.goldens.Inputs["manifest.json"])!["cases"]!.AsArray().Select(c => c!)];
        this.manifest.Should().NotBeEmpty();
    }

    [Given(@"^the differential goldens are not stale and cover every manifest policy$")]
    public void GivenTheGoldensCoverTheManifest()
    {
        this.goldens!.AssertNotStale();
        var goldenNames = this.goldens.Goldens.Keys.Select(k =>
            k.EndsWith(ErrorSuffix, StringComparison.Ordinal) ? k[..^ErrorSuffix.Length] : k[..^JsonSuffix.Length]);
        goldenNames.Should().BeEquivalentTo(this.manifest!.Select(Name), "each manifest policy has exactly one golden");
    }

    [Given(@"^the differential golden for ""([^""]+)"" has its first expression value replaced by the JSON '([^']+)'$")]
    public void GivenATamperedGolden(string name, string json)
    {
        var golden = JsonNode.Parse(this.goldenFiles![name + JsonSuffix])!;
        golden["result"]![0]!["expressions"]![0]!["value"] = JsonNode.Parse(json);
        this.goldenFiles[name + JsonSuffix] = Encoding.UTF8.GetBytes(golden.ToJsonString());
    }

    [When(@"^every differential policy is evaluated through the facade$")]
    public async Task WhenEveryDifferentialPolicyIsEvaluated()
    {
        this.mismatches = new(StringComparer.Ordinal);
        foreach (var testCase in this.manifest!)
        {
            var name = Name(testCase);
            this.mismatches[name] = await this.CompareAsync(testCase, name);
            this.Log($"differential.{name}={(this.mismatches[name].Count == 0 ? "equal" : "mismatch")}");
        }
    }

    [Then(@"^every differential result equals its opa eval golden$")]
    public void ThenEveryResultEqualsItsGolden()
    {
        this.mismatches.Should().HaveCount(this.manifest!.Count);
        this.mismatches!.SelectMany(m => m.Value).Should().BeEmpty("the facade must reproduce the opa eval results");
    }

    [Then(@"^the differential comparison reports a mismatch for ""([^""]+)""$")]
    public void ThenTheComparisonReportsAMismatch(string name)
    {
        this.mismatches![name].Should().NotBeEmpty("a tampered golden must be detected");
        this.mismatches.Where(m => m.Key != name).SelectMany(m => m.Value).Should().BeEmpty("only the tampered golden differs");
    }

    private static string Name(JsonNode testCase) => testCase["name"]!.GetValue<string>();

    private static RegoValue Value(RegoValue value) => RegoJson.Parse(RegoJson.ToJsonString(value));

    private static RegoValue Value(JsonNode? node) => RegoJson.Parse(node?.ToJsonString() ?? "null");

    private static string Show(RegoValue value) => RegoJson.ToJsonString(value);

    // Rego term equality (ordering), as in OPA: 1.2345678901234567890123456789e+29 equals 123456789012345678901234567890.
    private static bool SameValue(RegoValue want, RegoValue got) => want.CompareTo(got) == 0;

    // An error golden is "exit: N", "--- stdout", opa's {"errors": [...]} JSON, "--- stderr", stderr.
    private static List<string> GoldenErrors(string golden)
    {
        var start = golden.IndexOf("--- stdout", StringComparison.Ordinal) + "--- stdout".Length;
        var end = golden.IndexOf("--- stderr", start, StringComparison.Ordinal);
        return [.. JsonNode.Parse(golden[start..end])!["errors"]!.AsArray().Select(e =>
            $"{e!["code"]!.GetValue<string>()}|{e["message"]!.GetValue<string>()}|{e["location"]?["file"]?.GetValue<string>()}|" +
            $"{e["location"]?["row"]?.GetValue<int>() ?? 0}|{e["location"]?["col"]?.GetValue<int>() ?? 0}")];
    }

    private async Task<List<string>> CompareAsync(JsonNode testCase, string name)
    {
        var problems = new List<string>();

        // opa eval 1.23 parses -d modules as Rego v1; a module importing rego.v2 is lifted on its own.
        var builder = new RegoEngineBuilder().WithRegoVersion(RegoVersion.V1);
        foreach (var module in testCase["modules"]!.AsArray().Select(m => m!.GetValue<string>()))
        {
            builder.AddModule(module, EmbeddedCorpus.Text(this.goldens!.Inputs[module]));
        }

        using var input = testCase["input"] is { } inputFile ? JsonDocument.Parse(this.goldens!.Inputs[inputFile.GetValue<string>()]) : null;
        var query = testCase["query"]!.GetValue<string>();

        if (this.goldenFiles!.TryGetValue(name + ErrorSuffix, out var errorGolden))
        {
            try
            {
                await builder.Build().Prepare(query).EvaluateAsync(input);
                problems.Add($"{name}: expected a compile error, got a result");
            }
            catch (RegoCompileException ex)
            {
                var got = ex.Errors.Select(d => $"{d.Code}|{d.Message}|{d.Location?.File}|{d.Location?.Row ?? 0}|{d.Location?.Col ?? 0}").ToList();
                var want = GoldenErrors(EmbeddedCorpus.Text(errorGolden));
                if (!got.SequenceEqual(want))
                {
                    problems.Add($"{name}: errors expected [{string.Join("; ", want)}] got [{string.Join("; ", got)}]");
                }
            }

            return problems;
        }

        var result = await builder.Build().Prepare(query).EvaluateAsync(input);
        var expected = JsonNode.Parse(this.goldenFiles[name + JsonSuffix])!["result"]?.AsArray() ?? [];
        if (result.Results.Count != expected.Count)
        {
            problems.Add($"{name}: expected {expected.Count} result rows, got {result.Results.Count}");
            return problems;
        }

        for (var r = 0; r < expected.Count; r++)
        {
            var want = expected[r]!["expressions"]!.AsArray();
            var got = result.Results[r].Expressions;
            if (got.Count != want.Count)
            {
                problems.Add($"{name}[{r}]: expected {want.Count} expressions, got {got.Count}");
                continue;
            }

            for (var e = 0; e < want.Count; e++)
            {
                var wantText = want[e]!["text"]!.GetValue<string>();
                if (got[e].Text != wantText)
                {
                    problems.Add($"{name}[{r}][{e}]: text expected '{wantText}' got '{got[e].Text}'");
                }

                var wantLocation = (want[e]!["location"]!["row"]!.GetValue<int>(), want[e]!["location"]!["col"]!.GetValue<int>());
                if ((got[e].Location.Row, got[e].Location.Col) != wantLocation)
                {
                    problems.Add($"{name}[{r}][{e}]: location expected {wantLocation} got {(got[e].Location.Row, got[e].Location.Col)}");
                }

                // opa eval prints values as JSON (a set becomes its sorted array), so compare the Rego values of the JSON forms.
                var (wantValue, gotValue) = (Value(want[e]!["value"]), Value(got[e].Value));
                if (!SameValue(wantValue, gotValue))
                {
                    problems.Add($"{name}[{r}][{e}]: value expected {Show(wantValue)} got {Show(gotValue)}");
                }
            }

            var wantBindings = expected[r]!["bindings"]?.AsObject() ?? [];
            var gotBindings = result.Results[r].Bindings;
            if (!gotBindings.Keys.Order(StringComparer.Ordinal).SequenceEqual(wantBindings.Select(b => b.Key).Order(StringComparer.Ordinal)))
            {
                problems.Add($"{name}[{r}]: binding names expected [{string.Join(",", wantBindings.Select(b => b.Key))}] got [{string.Join(",", gotBindings.Keys)}]");
                continue;
            }

            foreach (var (key, node) in wantBindings)
            {
                var (wantValue, gotValue) = (Value(node), Value(gotBindings[key]));
                if (!SameValue(wantValue, gotValue))
                {
                    problems.Add($"{name}[{r}]: binding {key} expected {Show(wantValue)} got {Show(gotValue)}");
                }
            }
        }

        return problems;
    }

    private void Log(string line)
    {
        this.log.Add(line);
        this.output.WriteLine(line);
        Console.WriteLine(line);
    }
}
