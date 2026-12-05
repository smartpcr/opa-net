// -----------------------------------------------------------------------
// <copyright file="V2CorpusTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// A3 / E2E-P4-07: every discovered corpus file importing <c>rego.v2</c> passes end to end through the evaluator with
/// the skeleton builtins. The v2 coverage rule (architecture.md 2.3.1) allows no exclusion, skip or unsupported case.
/// </summary>
[TestClass]
public sealed class V2CorpusTests
{
    private static readonly EvaluatorConformanceTarget Target = new();

    /// <summary>Gets or sets the MSTest context.</summary>
    public TestContext TestContext { get; set; } = null!;

    /// <summary>Gets the cases of every discovered v2 file, one row per case.</summary>
    public static IEnumerable<object[]> V2Cases =>
        V2CaseList().Select(c => new object[] { c.Id });

    [TestMethod]
    public void EveryDiscoveredV2File_PassesEveryCase()
    {
        var files = ConformanceSummary.DiscoverV2Files(ConformanceCorpus.Cases);
        var cases = V2CaseList();
        this.TestContext.WriteLine($"v2_files={files.Count} v2_cases={cases.Count}");
        foreach (var file in files)
        {
            this.TestContext.WriteLine($"v2_file={file}");
        }

        files.Should().NotBeEmpty();
        cases.Should().NotContain(c => ConformanceCorpus.Exclusions.ContainsKey(c.Id), "v2 cases may not be excluded");
        cases.Should().NotContain(c => c.Skip, "v2 cases may not be skipped");

        var failures = cases
            .Select(c => (c.Id, Outcome: ConformanceRunner.Run(c, Target, ConformanceCorpus.Exclusions)))
            .Where(r => r.Outcome.Kind != ConformanceOutcomeKind.Passed)
            .Select(r => $"{r.Id}: {r.Outcome.Kind}: {r.Outcome.Message}")
            .ToList();
        failures.Should().BeEmpty();
    }

    [TestMethod]
    [DynamicData(nameof(V2Cases))]
    public void V2Case_Passes(string id)
    {
        var outcome = ConformanceRunner.Run(ConformanceCorpus.ById[id], Target, ConformanceCorpus.Exclusions);

        outcome.Kind.Should().Be(ConformanceOutcomeKind.Passed, outcome.Message);
    }

    private static List<ConformanceCase> V2CaseList()
    {
        var files = ConformanceSummary.DiscoverV2Files(ConformanceCorpus.Cases).ToHashSet(StringComparer.Ordinal);
        return ConformanceCorpus.Cases.Where(c => files.Contains(c.File)).ToList();
    }
}
