// -----------------------------------------------------------------------
// <copyright file="ConformanceSummaryTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>Whole-corpus metrics (E2E-P1-08) and v2 discovery (E2E-P1-09).</summary>
[TestClass]
public sealed class ConformanceSummaryTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void Summary_AtM0_LogsEveryMetric_WithZeroPassing()
    {
        var summary = ConformanceSummary.Run(ConformanceCorpus.Cases, new NotReadyTarget(), ConformanceCorpus.Exclusions);

        summary.WriteTo(this.TestContext);

        summary.CaseCount.Should().Be(ConformanceCorpus.Cases.Count);
        summary.FileCount.Should().Be(ConformanceCorpus.Files.Count);
        summary.PassCount.Should().Be(0);
        summary.FailCount.Should().Be(0);
        summary.ErrorTextPassCount.Should().Be(0);
        summary.InconclusiveCount.Should().Be(summary.CaseCount - summary.ExcludedCount - summary.SkippedCount);
        summary.MetricLines().Should().Contain(
        [
            "conformance.pass_count=0",
            $"conformance.case_count={summary.CaseCount}",
            $"conformance.excluded_count={summary.ExcludedCount}",
            $"conformance.unsupported_count={summary.UnsupportedCount}",
            "conformance.error_text_pass_count=0",
            $"conformance.v2_file_count={summary.V2Files.Count}",
        ]);
    }

    [TestMethod]
    public void Summary_CountsEachOutcomeKind_AndErrorTextMatchesSeparately()
    {
        ConformanceCase[] cases =
        [
            Case("pass", wantError: "boom"),
            Case("fail", wantError: "other"),
            Case("excluded", wantError: "boom"),
            Case("unsupported", wantError: "boom"),
        ];
        var target = new DelegateTarget(c => c.Note == "unsupported"
            ? ConformanceActual.UnsupportedBuiltin("crypto.sha256")
            : ConformanceActual.Error("eval_type_error", "x.rego:1: eval_type_error: boom"));
        var exclusions = new Dictionary<string, Exclusion> { ["f.yaml#excluded"] = new("f.yaml#excluded", "r", "o") };

        var summary = ConformanceSummary.Run(cases, target, exclusions);

        summary.PassCount.Should().Be(1);
        summary.FailCount.Should().Be(1);
        summary.ExcludedCount.Should().Be(1);
        summary.UnsupportedCount.Should().Be(1);
        summary.ErrorTextCaseCount.Should().Be(4);
        summary.ErrorTextPassCount.Should().Be(1);
    }

    [TestMethod]
    public void V2Files_AreDiscoveredFromTheCorpus_AndLogged()
    {
        var v2Files = ConformanceSummary.DiscoverV2Files(ConformanceCorpus.Cases);

        this.TestContext.WriteLine($"conformance.v2_file_count={v2Files.Count}");
        foreach (var file in v2Files)
        {
            this.TestContext.WriteLine($"conformance.v2_file={file}");
        }

        v2Files.Should().NotBeEmpty();
        v2Files.Should().Contain(f => f.StartsWith("logic_operators/", StringComparison.Ordinal));
        v2Files.Should().Contain(f => f.StartsWith("negation/", StringComparison.Ordinal));
    }

    [TestMethod]
    public void V2Discovery_MatchesOnlyARealImportLine()
    {
        ConformanceCase[] cases =
        [
            Case("a", file: "a.yaml", module: "package a\nimport rego.v2\n"),
            Case("b", file: "b.yaml", module: "package b\n# import rego.v2\np := \"import rego.v2\"\n"),
            Case("c", file: "c.yaml", module: "package c\nimport rego.v2.x\n"),
        ];

        ConformanceSummary.DiscoverV2Files(cases).Should().Equal("a.yaml");
    }

    private static ConformanceCase Case(string note, string file = "f.yaml", string module = "package p", string? wantError = null) =>
        new() { File = file, Index = 0, Id = $"{file}#{note}", Note = note, Query = "data.p", Modules = [module], WantError = wantError };

    private sealed class DelegateTarget(Func<ConformanceCase, ConformanceActual> run) : IConformanceTarget
    {
        public ConformanceActual Run(ConformanceCase testCase) => run(testCase);
    }
}
