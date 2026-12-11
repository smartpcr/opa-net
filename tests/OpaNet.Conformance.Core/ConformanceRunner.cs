// -----------------------------------------------------------------------
// <copyright file="ConformanceRunner.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

/// <summary>Classification of one case after a run (architecture.md S8 step 4).</summary>
public enum ConformanceOutcomeKind
{
    /// <summary>Every expectation held.</summary>
    Passed,

    /// <summary>An expectation did not hold; fails the gate.</summary>
    Failed,

    /// <summary>Listed in <c>exclusions.json</c>; not run.</summary>
    Excluded,

    /// <summary>References a builtin outside <c>Capabilities.Supported</c>.</summary>
    Unsupported,

    /// <summary>The target could not judge the case for another reason (e.g. <c>engine_not_ready</c>).</summary>
    Inconclusive,

    /// <summary>Upstream marks the case <c>skip: true</c>; not run.</summary>
    Skipped,
}

/// <summary>Outcome of one case.</summary>
/// <param name="Kind">The classification.</param>
/// <param name="Message">Failure text or inconclusive reason; <see langword="null"/> when passed.</param>
/// <param name="ErrorTextMatched">Whether <c>want_error</c> matched; <see langword="null"/> when not asserted or not compared.</param>
public sealed record ConformanceOutcome(ConformanceOutcomeKind Kind, string? Message, bool? ErrorTextMatched);

/// <summary>Runs one case through a target and classifies it; shared by the per-case tests and the summary.</summary>
public static class ConformanceRunner
{
    /// <summary>Runs <paramref name="testCase"/> unless it is excluded or skipped, then compares the result.</summary>
    public static ConformanceOutcome Run(
        ConformanceCase testCase,
        IConformanceTarget target,
        IReadOnlyDictionary<string, Exclusion> exclusions)
    {
        ArgumentNullException.ThrowIfNull(testCase);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(exclusions);

        if (exclusions.TryGetValue(testCase.Id, out var exclusion))
        {
            return new(ConformanceOutcomeKind.Excluded, $"excluded: {exclusion.Reason} (owner: {exclusion.Owner})", null);
        }

        if (testCase.Skip)
        {
            return new(ConformanceOutcomeKind.Skipped, "skip: true in the upstream corpus", null);
        }

        var actual = target.Run(testCase) ?? throw new InvalidOperationException($"{target.GetType().Name} returned null for {testCase.Id}.");
        if (actual.Kind == ConformanceActualKind.Inconclusive)
        {
            var kind = actual.IsUnsupportedBuiltin || actual.IsUnsupportedSetting
                ? ConformanceOutcomeKind.Unsupported
                : ConformanceOutcomeKind.Inconclusive;
            return new(kind, actual.InconclusiveReason, null);
        }

        var verdict = ResultComparer.Compare(testCase, actual);
        return new(verdict.Passed ? ConformanceOutcomeKind.Passed : ConformanceOutcomeKind.Failed, verdict.Failure, verdict.ErrorTextMatched);
    }
}
