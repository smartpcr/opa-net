// -----------------------------------------------------------------------
// <copyright file="ProductBridgeHost.Conformance.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.ProductBridge;

using OpaNet.Acceptance.Product;
using OpaNet.Conformance;

/// <summary>
/// <c>conformance.run</c> over <c>OpaNet.Conformance.Core</c> (architecture 2.11, D-26 (d)): <see cref="ConformanceCorpus"/>,
/// <see cref="ConformanceRunner"/> with <see cref="FacadeConformanceTarget"/>, the committed exclusions and
/// <see cref="ConformanceSummary"/>. Only harness-owned types leave this file.
/// </summary>
public sealed partial class ProductBridgeHost
{
    /// <summary>
    /// The instant <see cref="FacadeConformanceTarget"/>'s fixed clock reports (C-43); a <c>now</c> naming any other
    /// instant cannot be honoured.
    /// </summary>
    public static readonly DateTimeOffset CorpusClock = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <inheritdoc/>
    public ConformanceRunOutcome RunConformance(ConformanceRunSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (spec.Now is { } now && now != CorpusClock)
        {
            return ConformanceRunOutcome.Rejected($"the corpus target's clock is fixed at {CorpusClock:O}, not {now:O}", "now");
        }

        if (!TryReadSource(spec.Source, out var source))
        {
            return ConformanceRunOutcome.Rejected(NotVendored(spec.Source));
        }

        IReadOnlyList<ConformanceCase> cases;
        try
        {
            cases = ConformanceCorpus.Load(source);
        }
        catch (InvalidOperationException e)
        {
            return ConformanceRunOutcome.Rejected(e.Message);
        }

        var categories = new HashSet<string>(cases.Select(Category), StringComparer.Ordinal);
        if (spec.Categories.FirstOrDefault(c => !categories.Contains(c)) is { } category)
        {
            return ConformanceRunOutcome.Rejected($"source '{spec.Source}' has no category '{category}'");
        }

        var ids = new HashSet<string>(cases.Select(c => c.Id), StringComparer.Ordinal);
        if (spec.Cases.FirstOrDefault(c => !ids.Contains(c)) is { } id)
        {
            return ConformanceRunOutcome.Rejected($"source '{spec.Source}' has no case '{id}'");
        }

        var wantedCategories = new HashSet<string>(spec.Categories, StringComparer.Ordinal);
        var wantedIds = new HashSet<string>(spec.Cases, StringComparer.Ordinal);
        var selected = cases.Where(c => spec.All || wantedCategories.Contains(Category(c)) || wantedIds.Contains(c.Id)).ToList();
        if (selected.Count == 0)
        {
            return ConformanceRunOutcome.Rejected("no case selected: give categories, cases or all: true");
        }

        var exclusions = spec.IgnoreExclusions ? new Dictionary<string, Exclusion>(StringComparer.Ordinal) : ConformanceCorpus.Exclusions;
        var outcomes = new List<ConformanceOutcome>(selected.Count);
        foreach (var testCase in selected)
        {
            spec.Cancellation.ThrowIfCancellationRequested();
            outcomes.Add(ConformanceRunner.Run(testCase, ConformanceCorpus.Target, exclusions));
        }

        var summary = ConformanceSummary.FromOutcomes(selected, outcomes);
        var results = selected
            .Select((c, i) => new ConformanceCaseResult(
                c.Id,
                outcomes[i].Kind.ToString().ToLowerInvariant(),
                outcomes[i].Message,
                outcomes[i].Kind == ConformanceOutcomeKind.Unsupported ? MissingBuiltins(c) : []))
            .ToList();
        return new ConformanceRunOutcome(
            null,
            null,
            summary.FileCount,
            summary.CaseCount,
            summary.PassCount,
            summary.FailCount,
            summary.InconclusiveCount,
            summary.ExcludedCount,
            summary.SkippedCount,
            summary.UnsupportedCount,
            summary.ErrorTextCaseCount,
            summary.ErrorTextPassCount,
            results);
    }

    // The outcome's reason names only the first unsupported builtin; the capture counts a case under every one.
    private static string[] MissingBuiltins(ConformanceCase testCase) =>
        CaseBuiltins.Referenced([testCase]).Where(name => !FacadeConformanceTarget.Supported.ContainsBuiltin(name)).ToArray();

    // The corpus directory a case belongs to: the first segment of its file, such as negation.
    private static string Category(ConformanceCase testCase)
    {
        var slash = testCase.File.IndexOf('/', StringComparison.Ordinal);
        return slash < 0 ? testCase.File : testCase.File[..slash];
    }

    private static bool TryReadSource(string name, out ConformanceSource source)
    {
        // Enum.TryParse also accepts numbers and comma lists; only a member's name (in any case) is a source.
        source = default;
        var member = Enum.GetNames<ConformanceSource>().FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        return member is not null && Enum.TryParse(member, out source);
    }

    private static string NotVendored(string source) =>
        $"conformance source '{source}' is not vendored in {typeof(ConformanceCorpus).Assembly.GetName().Name} yet; only 'corpus' is embedded.";
}
