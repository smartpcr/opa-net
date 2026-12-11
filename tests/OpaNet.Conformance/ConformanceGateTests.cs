// -----------------------------------------------------------------------
// <copyright file="ConformanceGateTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// Stage 4.6 A5 gate over the whole embedded corpus through <see cref="FacadeConformanceTarget"/>: every case is
/// passed, excluded with an <c>exclusions.json</c> reason, unsupported, or upstream-skipped; zero cases fail and the
/// counts (including <c>error_text_pass_count</c>, R-3) are logged.
/// </summary>
[TestClass]
public sealed class ConformanceGateTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void FullCorpus_ThroughTheFacade_HasNoUnclassifiedFailure()
    {
        var cases = ConformanceCorpus.Cases;
        var outcomes = cases.Select(c => (c.Id, Outcome: ConformanceRunner.Run(c, ConformanceCorpus.Target, ConformanceCorpus.Exclusions))).ToList();

        // D-29 (d): the corpus target routes only compile cases elsewhere; every corpus case runs through the facade.
        var facade = new FacadeConformanceTarget();
        var sampled = cases.Select((c, i) => (Case: c, Index: i)).Where(x => x.Index % 25 == 0).ToList();
        sampled.Select(x => ConformanceRunner.Run(x.Case, facade, ConformanceCorpus.Exclusions))
            .Should().Equal(sampled.Select(x => outcomes[x.Index].Outcome), "a corpus case must run through FacadeConformanceTarget");
        var summary = ConformanceSummary.FromOutcomes(cases, outcomes.Select(o => o.Outcome).ToList());
        summary.WriteTo(this.TestContext);

        var unclassified = outcomes
            .Where(o => o.Outcome.Kind is ConformanceOutcomeKind.Failed or ConformanceOutcomeKind.Inconclusive)
            .Select(o => $"{o.Id}: {o.Outcome.Kind}: {o.Outcome.Message}")
            .ToList();
        foreach (var line in unclassified)
        {
            this.TestContext.WriteLine($"conformance.unclassified={line}");
        }

        unclassified.Should().BeEmpty("every case must pass, be excluded with a reason, or reference an unsupported builtin");
        summary.FailCount.Should().Be(0);
        summary.InconclusiveCount.Should().Be(0);
        summary.PassCount.Should().BePositive();
        (summary.PassCount + summary.ExcludedCount + summary.UnsupportedCount + summary.SkippedCount).Should().Be(summary.CaseCount);
        summary.MetricLines().Should().Contain(
        [
            $"conformance.pass_count={summary.PassCount}",
            $"conformance.excluded_count={summary.ExcludedCount}",
            $"conformance.unsupported_count={summary.UnsupportedCount}",
            $"conformance.error_text_pass_count={summary.ErrorTextPassCount}",
        ]);
    }

    [TestMethod]
    public void CryptoSha256Case_IsUnsupported_NotExcluded()
    {
        var testCase = ConformanceCorpus.Cases.First(c =>
            c.Modules.Any(m => m.Contains("crypto.sha256(", StringComparison.Ordinal)) ||
            c.Query.Contains("crypto.sha256(", StringComparison.Ordinal));
        ConformanceCorpus.Exclusions.Should().NotContainKey(testCase.Id, "an unsupported builtin is classified, not excluded");

        var outcome = ConformanceRunner.Run(testCase, ConformanceCorpus.Target, ConformanceCorpus.Exclusions);
        var summary = ConformanceSummary.Run([testCase], ConformanceCorpus.Target, ConformanceCorpus.Exclusions);

        outcome.Kind.Should().Be(ConformanceOutcomeKind.Unsupported);
        outcome.Message.Should().Be("unsupported_builtin: crypto.sha256");
        summary.UnsupportedCount.Should().Be(1);
        summary.ExcludedCount.Should().Be(0);
    }

    [TestMethod]
    [DataRow("logic_operators/rego_v2_import.yaml#logic_op/rego_v2_import: import is per module")]
    [DataRow("logic_operators/rego_v2_import.yaml#logic_op/rego_v2_import: future.keywords.and also imported")]
    public void RegoV2Import_LiftsOnlyItsOwnModule(string id)
    {
        var outcome = ConformanceRunner.Run(ConformanceCorpus.ById[id], ConformanceCorpus.Target, ConformanceCorpus.Exclusions);

        outcome.Kind.Should().Be(ConformanceOutcomeKind.Passed, outcome.Message);
    }
}
