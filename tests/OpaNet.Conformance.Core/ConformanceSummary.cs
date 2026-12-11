// -----------------------------------------------------------------------
// <copyright file="ConformanceSummary.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// Whole-corpus progress metrics written to the test log (architecture.md S8 step 5, tech-spec G4, R-3), so
/// conformance is a number from week one. The v2 file set is discovered from the modules, never hard-coded (A3).
/// </summary>
public sealed partial class ConformanceSummary
{
    private ConformanceSummary(IReadOnlyList<ConformanceCase> cases, IReadOnlyList<ConformanceOutcome> outcomes)
    {
        this.FileCount = cases.Select(c => c.File).Distinct(StringComparer.Ordinal).Count();
        this.CaseCount = cases.Count;
        this.V2Files = DiscoverV2Files(cases);
        this.PassCount = Count(outcomes, ConformanceOutcomeKind.Passed);
        this.FailCount = Count(outcomes, ConformanceOutcomeKind.Failed);
        this.ExcludedCount = Count(outcomes, ConformanceOutcomeKind.Excluded);
        this.UnsupportedCount = Count(outcomes, ConformanceOutcomeKind.Unsupported);
        this.InconclusiveCount = Count(outcomes, ConformanceOutcomeKind.Inconclusive);
        this.SkippedCount = Count(outcomes, ConformanceOutcomeKind.Skipped);
        this.ErrorTextCaseCount = cases.Count(c => c.WantError is not null);
        this.ErrorTextPassCount = outcomes.Count(o => o.ErrorTextMatched == true);
    }

    /// <summary>Gets the number of corpus files with at least one case.</summary>
    public int FileCount { get; }

    /// <summary>Gets the number of cases.</summary>
    public int CaseCount { get; }

    /// <summary>Gets <c>conformance.pass_count</c>.</summary>
    public int PassCount { get; }

    /// <summary>Gets <c>conformance.fail_count</c>.</summary>
    public int FailCount { get; }

    /// <summary>Gets <c>conformance.excluded_count</c>.</summary>
    public int ExcludedCount { get; }

    /// <summary>Gets <c>conformance.unsupported_count</c>.</summary>
    public int UnsupportedCount { get; }

    /// <summary>Gets <c>conformance.inconclusive_count</c> (e.g. <c>engine_not_ready</c>).</summary>
    public int InconclusiveCount { get; }

    /// <summary>Gets <c>conformance.skipped_count</c> (upstream <c>skip: true</c>).</summary>
    public int SkippedCount { get; }

    /// <summary>Gets the number of cases asserting <c>want_error</c> text.</summary>
    public int ErrorTextCaseCount { get; }

    /// <summary>Gets <c>conformance.error_text_pass_count</c>: cases whose <c>want_error</c> text matched (R-3).</summary>
    public int ErrorTextPassCount { get; }

    /// <summary>Gets the corpus files with a module containing <c>import rego.v2</c>, in ordinal order.</summary>
    public IReadOnlyList<string> V2Files { get; }

    /// <summary>Runs every case through <paramref name="target"/> and tallies the outcomes.</summary>
    public static ConformanceSummary Run(
        IReadOnlyList<ConformanceCase> cases,
        IConformanceTarget target,
        IReadOnlyDictionary<string, Exclusion> exclusions)
    {
        ArgumentNullException.ThrowIfNull(cases);
        return new(cases, cases.Select(c => ConformanceRunner.Run(c, target, exclusions)).ToArray());
    }

    /// <summary>Tallies outcomes already computed for <paramref name="cases"/> (same order, one per case).</summary>
    public static ConformanceSummary FromOutcomes(IReadOnlyList<ConformanceCase> cases, IReadOnlyList<ConformanceOutcome> outcomes)
    {
        ArgumentNullException.ThrowIfNull(cases);
        ArgumentNullException.ThrowIfNull(outcomes);
        if (cases.Count != outcomes.Count)
        {
            throw new ArgumentException($"Expected {cases.Count} outcomes, got {outcomes.Count}.", nameof(outcomes));
        }

        return new(cases, outcomes);
    }

    /// <summary>Gets a value indicating whether <paramref name="module"/> has an <c>import rego.v2</c> line (A3).</summary>
    public static bool ImportsRegoV2(string module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return RegoV2Import().IsMatch(module);
    }

    /// <summary>Discovers the files with a module that imports <c>rego.v2</c> (A3).</summary>
    public static IReadOnlyList<string> DiscoverV2Files(IEnumerable<ConformanceCase> cases)
    {
        ArgumentNullException.ThrowIfNull(cases);
        return cases
            .Where(c => c.Modules.Any(ImportsRegoV2))
            .Select(c => c.File)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>Gets the <c>name=value</c> metric lines, in a stable order.</summary>
    public IEnumerable<string> MetricLines()
    {
        yield return $"conformance.file_count={this.FileCount}";
        yield return $"conformance.case_count={this.CaseCount}";
        yield return $"conformance.pass_count={this.PassCount}";
        yield return $"conformance.fail_count={this.FailCount}";
        yield return $"conformance.excluded_count={this.ExcludedCount}";
        yield return $"conformance.unsupported_count={this.UnsupportedCount}";
        yield return $"conformance.inconclusive_count={this.InconclusiveCount}";
        yield return $"conformance.skipped_count={this.SkippedCount}";
        yield return $"conformance.error_text_case_count={this.ErrorTextCaseCount}";
        yield return $"conformance.error_text_pass_count={this.ErrorTextPassCount}";
        yield return $"conformance.v2_file_count={this.V2Files.Count}";
    }

    /// <summary>Writes the metrics and the discovered v2 files to the test log.</summary>
    public void WriteTo(TestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        foreach (var line in this.MetricLines())
        {
            context.WriteLine(line);
        }

        foreach (var file in this.V2Files)
        {
            context.WriteLine($"conformance.v2_file={file}");
        }
    }

    private static int Count(IEnumerable<ConformanceOutcome> outcomes, ConformanceOutcomeKind kind) => outcomes.Count(o => o.Kind == kind);

    [GeneratedRegex(@"^[ \t]*import[ \t]+rego\.v2\b(?!\.)", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex RegoV2Import();
}
