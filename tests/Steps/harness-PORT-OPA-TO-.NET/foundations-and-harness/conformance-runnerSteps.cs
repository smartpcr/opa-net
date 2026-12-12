// -----------------------------------------------------------------------
// <copyright file="conformance-runnerSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.foundations_and_harness;

using System.Text.RegularExpressions;
using FluentAssertions;
using OpaNet.Conformance;
using OpaNet.Rego.Runtime;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>conformance-runner.feature</c> (Stage 1.3). The corpus is read from the resources
/// embedded in this assembly by <c>testdata/opa-1.23.0/Embedded.props</c> and driven through the real
/// <see cref="ConformanceCaseLoader"/>, <see cref="ResultComparer"/> and <see cref="ConformanceSummary"/>.
/// </summary>
[Binding]
public sealed class ConformanceRunnerSteps
{
    private readonly IReqnrollOutputHelper output;
    private readonly List<string> log = [];

    private IReadOnlyDictionary<string, byte[]>? corpus;
    private Dictionary<string, IReadOnlyList<ConformanceCase>>? casesByFile;
    private Dictionary<string, string>? loadFailures;
    private IReadOnlyList<ConformanceCase>? allCases;

    private ConformanceCase testCase = new() { File = "e2e.yaml", Index = 0, Id = "e2e.yaml#e2e", Note = "e2e", Query = "x = 1" };
    private ConformanceActual? actual;
    private ComparisonResult? verdict;

    private ConformanceSummary? summary;

    private IConformanceTarget? target;
    private IReadOnlyList<(ConformanceCase Case, ConformanceOutcome Outcome)>? outcomes;

    public ConformanceRunnerSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    // ---------------- shared ----------------
    [Given(@"^the embedded corpus$")]
    public void GivenTheEmbeddedCorpus()
    {
        this.corpus = EmbeddedCorpus.Load(typeof(ConformanceRunnerSteps).Assembly);
        this.corpus.Should().NotBeEmpty();
    }

    // ---------------- every case enumerates ----------------
    [When(@"^ConformanceCaseLoader loads all files$")]
    public void WhenConformanceCaseLoaderLoadsAllFiles()
    {
        this.casesByFile = new(StringComparer.Ordinal);
        this.loadFailures = new(StringComparer.Ordinal);
        foreach (var (file, bytes) in this.corpus!)
        {
            try
            {
                this.casesByFile[file] = ConformanceCaseLoader.Load(file, EmbeddedCorpus.Text(bytes));
            }
            catch (InvalidDataException ex)
            {
                this.loadFailures[file] = ex.Message;
            }
        }

        this.allCases = ConformanceCaseLoader.LoadAll(this.corpus);
        this.Log($"conformance.file_count={this.casesByFile.Count}");
        this.Log($"conformance.case_count={this.allCases.Count}");
    }

    [Then(@"^no file fails to deserialize$")]
    public void ThenNoFileFailsToDeserialize()
    {
        this.loadFailures.Should().BeEmpty("every corpus file must deserialize; failures: {0}", string.Join("; ", this.loadFailures!.Values));
        this.casesByFile!.Keys.Should().BeEquivalentTo(this.corpus!.Keys);
    }

    [Then(@"^every file yields at least one case$")]
    public void ThenEveryFileYieldsAtLeastOneCase()
    {
        var byFile = this.casesByFile!;
        var cases = this.allCases!;
        byFile.Where(p => p.Value.Count == 0).Select(p => p.Key).Should().BeEmpty();
        cases.Count.Should().Be(byFile.Values.Sum(c => c.Count));
        cases.Select(c => c.File).Distinct().Should().HaveCount(this.corpus!.Count);
    }

    [Then(@"^every case id joins its file and note with ""#"" and is unique$")]
    public void ThenEveryCaseIdJoinsFileAndNoteAndIsUnique()
    {
        var cases = this.allCases!;
        cases.Should().OnlyContain(c => c.Id.StartsWith(c.File + "#" + c.Note, StringComparison.Ordinal));
        cases.Select(c => c.Id).Should().OnlyHaveUniqueItems();
    }

    [Then(@"^the total case count is logged$")]
    public void ThenTheTotalCaseCountIsLogged()
    {
        this.allCases!.Count.Should().BeGreaterThanOrEqualTo(this.corpus!.Count);
        this.log.Should().Contain($"conformance.case_count={this.allCases.Count}");
    }

    // ---------------- M0 NotReadyTarget ----------------
    [Given(@"^the conformance target is NotReadyTarget$")]
    public void GivenTheConformanceTargetIsNotReadyTarget()
    {
        this.target = new NotReadyTarget();
    }

    [When(@"^every case runs through the conformance target$")]
    public void WhenEveryCaseRunsThroughTheConformanceTarget()
    {
        var runWith = this.target ?? throw new InvalidOperationException("No conformance target was given.");
        var cases = ConformanceCaseLoader.LoadAll(this.corpus ?? throw new InvalidOperationException("No corpus was loaded."));
        cases.Should().NotBeEmpty();
        this.outcomes = cases.Select(c => (c, ConformanceRunner.Run(c, runWith, ConformanceCorpus.Exclusions))).ToArray();
        this.summary = ConformanceSummary.FromOutcomes(cases, this.outcomes.Select(o => o.Outcome).ToArray());
        foreach (var line in this.summary.MetricLines())
        {
            this.Log(line);
        }

        this.allCases = cases;
    }

    [Then(@"^there is exactly one outcome per loaded case$")]
    public void ThenThereIsExactlyOneOutcomePerLoadedCase()
    {
        var ran = this.outcomes ?? throw new InvalidOperationException("No case was run.");
        ran.Select(o => o.Case.Id).Should().Equal(this.allCases!.Select(c => c.Id));
        ran.Select(o => o.Case.Id).Should().OnlyHaveUniqueItems();
        ran.Should().OnlyContain(o => o.Outcome != null);
    }

    [Then(@"^every case that is not excluded or skipped is Inconclusive ""([^""]+)""$")]
    public void ThenEveryRunCaseIsInconclusive(string reason)
    {
        reason.Should().Be(NotReadyTarget.Reason);
        var run = this.outcomes!
            .Where(o => o.Outcome.Kind is not (ConformanceOutcomeKind.Excluded or ConformanceOutcomeKind.Skipped))
            .ToArray();
        run.Should().NotBeEmpty("the corpus holds cases that are neither excluded nor skipped");
        var others = run
            .Where(o => o.Outcome.Kind != ConformanceOutcomeKind.Inconclusive || o.Outcome.Message != reason)
            .Select(o => $"{o.Case.Id}: {o.Outcome.Kind} '{o.Outcome.Message}'")
            .ToArray();
        others.Should().BeEmpty("every case that runs is Inconclusive \"{0}\"", reason);
    }

    [Then(@"^no case is passed, failed or unsupported$")]
    public void ThenNoCaseIsPassedFailedOrUnsupported()
    {
        var ran = this.outcomes!;
        ran.Count(o => o.Outcome.Kind == ConformanceOutcomeKind.Passed).Should().Be(0);
        ran.Count(o => o.Outcome.Kind == ConformanceOutcomeKind.Failed).Should().Be(0);
        ran.Count(o => o.Outcome.Kind == ConformanceOutcomeKind.Unsupported).Should().Be(0);
        (this.summary!.PassCount, this.summary.FailCount, this.summary.UnsupportedCount).Should().Be((0, 0, 0));
    }

    [Then(@"^the log contains ""([^""]+)""$")]
    [Scope(Feature = "Conformance Runner")]
    public void ThenTheLogContains(string line)
    {
        var ran = this.summary ?? throw new InvalidOperationException("No conformance run was made.");
        ran.MetricLines().Should().Contain(line, "'{0}' must be a whole ConformanceSummary log line", line);
        this.log.Should().Contain(line);
    }

    // ---------------- ResultComparer ----------------
    [Given(@"^a case with want_result rows ""([^""]*)""$")]
    public void GivenACaseWithWantResultRows(string rows)
    {
        this.testCase = this.testCase with { WantResult = ParseRows(rows).Select(r => RegoObject.FromStringKeys(r)).ToArray() };
    }

    [Given(@"^the engine produced rows ""([^""]*)""$")]
    public void GivenTheEngineProducedRows(string rows)
    {
        this.actual = ConformanceActual.Result(ParseRows(rows).Select(r => (IReadOnlyDictionary<string, RegoValue>)r.ToDictionary(p => p.Key, p => p.Value)));
    }

    [Given(@"^a case with want_error ""([^""]*)""$")]
    public void GivenACaseWithWantError(string want)
    {
        this.testCase = this.testCase with { WantError = want };
    }

    [Given(@"^the engine failed with code ""([^""]*)"" and message ""([^""]*)""$")]
    public void GivenTheEngineFailedWith(string code, string message)
    {
        this.actual = ConformanceActual.Error(code, message);
    }

    [When(@"^ResultComparer compares them with sort_bindings (true|false|unset)$")]
    public void WhenComparedWithSortBindings(string flag)
    {
        this.testCase = this.testCase with { SortBindings = flag == "true" };
        this.verdict = ResultComparer.Compare(this.testCase, this.actual!);
    }

    [When(@"^ResultComparer compares them with strict_error (true|false|unset)$")]
    public void WhenComparedWithStrictError(string flag)
    {
        this.testCase = this.testCase with { StrictError = flag == "true" };
        this.verdict = ResultComparer.Compare(this.testCase, this.actual!);
    }

    [Then(@"^the verdict is ""(pass|fail)""$")]
    public void ThenTheVerdictIs(string expected)
    {
        var pass = expected == "pass";
        this.verdict!.Passed.Should().Be(pass, this.verdict.Failure);
        if (pass)
        {
            this.verdict.Failure.Should().BeNull();
        }
        else
        {
            this.verdict.Failure.Should().NotBeNullOrEmpty();
        }
    }

    [Then(@"^the error text match is recorded as (true|false)$")]
    public void ThenTheErrorTextMatchIsRecordedAs(bool matched)
    {
        this.verdict!.ErrorTextMatched.Should().Be(matched);
    }

    // ---------------- v2 discovery ----------------
    [When(@"^the conformance summary runs$")]
    public void WhenTheConformanceSummaryRuns()
    {
        var cases = ConformanceCaseLoader.LoadAll(this.corpus!);
        this.summary = ConformanceSummary.Run(cases, ConformanceCorpus.Target, ConformanceCorpus.Exclusions);
        foreach (var line in this.summary.MetricLines())
        {
            this.Log(line);
        }

        foreach (var file in this.summary.V2Files)
        {
            this.Log($"conformance.v2_file={file}");
        }

        this.allCases = cases;
    }

    [Then(@"^the discovered v2 file set is non-empty$")]
    public void ThenTheDiscoveredV2FileSetIsNonEmpty()
    {
        this.summary!.V2Files.Should().NotBeEmpty().And.OnlyHaveUniqueItems().And.BeInAscendingOrder(StringComparer.Ordinal);
        this.summary.V2Files.Should().OnlyContain(f => this.corpus!.ContainsKey(f));
    }

    [Then(@"^the discovered v2 file set includes files under ""([^""]+)""$")]
    public void ThenTheDiscoveredV2FileSetIncludesFilesUnder(string directory)
    {
        this.summary!.V2Files.Should().Contain(f => f.StartsWith(directory + "/", StringComparison.Ordinal));
    }

    [Then(@"^every discovered v2 file has a module importing ""([^""]+)""$")]
    public void ThenEveryDiscoveredV2FileHasAModuleImporting(string import)
    {
        var pattern = new Regex(@"^[ \t]*import[ \t]+" + Regex.Escape(import) + @"\b(?!\.)", RegexOptions.Multiline);
        var expected = this.allCases!
            .Where(c => c.Modules.Any(m => pattern.IsMatch(m)))
            .Select(c => c.File)
            .Distinct()
            .Order(StringComparer.Ordinal);
        this.summary!.V2Files.Should().Equal(expected);
    }

    [Then(@"^the v2 file count is logged$")]
    public void ThenTheV2FileCountIsLogged()
    {
        this.log.Should().Contain($"conformance.v2_file_count={this.summary!.V2Files.Count}");
        this.log.Should().Contain($"conformance.case_count={this.allCases!.Count}");
    }

    private static IReadOnlyList<KeyValuePair<string, RegoValue>[]> ParseRows(string rows) =>
        rows.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(binding => binding.Split('=', 2))
            .Select(kv => new[] { KeyValuePair.Create(kv[0], RegoJson.Parse(kv[1])) })
            .ToArray();

    private void Log(string line)
    {
        this.log.Add(line);
        this.output.WriteLine(line);
        Console.WriteLine(line);
    }
}
