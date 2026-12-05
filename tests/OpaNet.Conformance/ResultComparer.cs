// -----------------------------------------------------------------------
// <copyright file="ResultComparer.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using OpaNet.Rego.Runtime;

/// <summary>Verdict of comparing one case's expectations with what the target produced.</summary>
/// <param name="Passed">Whether every expectation of the case held.</param>
/// <param name="Failure">Why the case failed; <see langword="null"/> when it passed.</param>
/// <param name="ErrorTextMatched">
/// Whether <c>want_error</c> text matched; <see langword="null"/> when the case asserts no error text (R-3 counter).
/// </param>
public sealed record ComparisonResult(bool Passed, string? Failure, bool? ErrorTextMatched);

/// <summary>
/// Compares a case's <c>want_result</c>, <c>want_error_code</c> and <c>want_error</c> with a target's result,
/// following upstream <c>v1/topdown/exported_test.go</c> <c>testRun</c> except that, without <c>sort_bindings</c>,
/// result rows must match in order (architecture.md S8 step 3). <c>want_error</c> is an ordinal substring match,
/// or an exact ordinal match when <c>strict_error</c> is set (architecture.md S8 step 3, E2E-P1-10). The target
/// also reads <see cref="ConformanceCase.StrictError"/> as the engine option (upstream <c>StrictBuiltinErrors</c>).
/// </summary>
public static class ResultComparer
{
    /// <summary>Prefix of compiler-generated query variables dropped when <c>ignore_generated_vars</c> is set.</summary>
    public const string GeneratedVarPrefix = "__localq";

    /// <summary>Compares <paramref name="actual"/> (a result or an error) with the expectations of <paramref name="testCase"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="actual"/> is inconclusive and cannot be compared.</exception>
    public static ComparisonResult Compare(ConformanceCase testCase, ConformanceActual actual)
    {
        ArgumentNullException.ThrowIfNull(testCase);
        ArgumentNullException.ThrowIfNull(actual);
        if (actual.Kind == ConformanceActualKind.Inconclusive)
        {
            throw new ArgumentException("An inconclusive outcome has nothing to compare.", nameof(actual));
        }

        if (testCase.WantResult is null && testCase.WantErrorCode is null && testCase.WantError is null)
        {
            return new(false, "expected one of: 'want_result', 'want_error_code', or 'want_error'", null);
        }

        var failures = new List<string>();
        bool? textMatched = null;
        var isError = actual.Kind == ConformanceActualKind.Error;
        if (testCase.WantError is { } wantText)
        {
            textMatched = isError && ErrorTextMatches(wantText, actual.ErrorMessage!, testCase.StrictError);
            if (!isError)
            {
                failures.Add($"expected error text \"{wantText}\" but got success");
            }
            else if (textMatched == false)
            {
                var how = testCase.StrictError ? "equal to (strict_error)" : "containing";
                failures.Add($"expected error text {how} \"{wantText}\" but got \"{actual.ErrorMessage}\"");
            }
        }

        if (testCase.WantErrorCode is { } wantCode)
        {
            if (!isError)
            {
                failures.Add($"expected error code \"{wantCode}\" but got success");
            }
            else if (!string.Equals(wantCode, actual.ErrorCode, StringComparison.Ordinal))
            {
                failures.Add($"expected error code \"{wantCode}\" but got \"{actual.ErrorCode}\"");
            }
        }

        if (isError && testCase.WantErrorCode is null && testCase.WantError is null)
        {
            failures.Add($"unexpected error: {actual.ErrorCode}: {actual.ErrorMessage}");
        }
        else if (testCase.WantResult is { } wantRows &&
                 CompareRows(wantRows, actual.Rows, testCase.SortBindings, testCase.IgnoreGeneratedVars) is { } rowFailure)
        {
            failures.Add(rowFailure);
        }

        return new(failures.Count == 0, failures.Count == 0 ? null : string.Join(Environment.NewLine, failures), textMatched);
    }

    /// <summary>
    /// <c>want_error</c> check: with <paramref name="strict"/> the actual text must equal <paramref name="want"/>;
    /// otherwise it must contain it. Both comparisons are ordinal.
    /// </summary>
    public static bool ErrorTextMatches(string want, string actual, bool strict)
    {
        ArgumentNullException.ThrowIfNull(want);
        ArgumentNullException.ThrowIfNull(actual);
        return strict
            ? string.Equals(actual, want, StringComparison.Ordinal)
            : actual.Contains(want, StringComparison.Ordinal);
    }

    /// <summary>
    /// Compares binding rows using OPA value equality. With <paramref name="sortBindings"/> the rows are compared
    /// as a set and every array-valued actual binding is sorted by the OPA total order first (as upstream does);
    /// without it the rows must match one for one, in order.
    /// </summary>
    /// <returns><see langword="null"/> when the rows match; otherwise a message showing both sides.</returns>
    public static string? CompareRows(
        IReadOnlyList<RegoObject> want,
        IReadOnlyList<IReadOnlyDictionary<string, RegoValue>> actual,
        bool sortBindings,
        bool ignoreGeneratedVars)
    {
        ArgumentNullException.ThrowIfNull(want);
        ArgumentNullException.ThrowIfNull(actual);

        var got = actual.Select(row => Normalize(row, sortBindings, ignoreGeneratedVars)).ToArray();
        var equal = sortBindings
            ? new RegoSet(want).Equals(new RegoSet(got))
            : want.SequenceEqual(got);
        return equal ? null : $"unexpected query result{(sortBindings ? " (sort_bindings)" : string.Empty)}:\nexp: {Show(want)}\ngot: {Show(got)}";
    }

    // Upstream converts each binding with ast.JSON before comparing, so sets (at any depth) become arrays, as in the YAML.
    private static RegoObject Normalize(IReadOnlyDictionary<string, RegoValue> row, bool sortBindings, bool ignoreGeneratedVars) =>
        RegoObject.FromStringKeys(row
            .Where(b => !ignoreGeneratedVars || !b.Key.StartsWith(GeneratedVarPrefix, StringComparison.Ordinal))
            .Select(b => KeyValuePair.Create(b.Key, RegoJson.Parse(RegoJson.ToJsonString(b.Value))))
            .Select(b => KeyValuePair.Create(
                b.Key,
                sortBindings && b.Value is RegoArray array ? new RegoArray(array.Order()) : b.Value)));

    private static string Show(IEnumerable<RegoObject> rows) => "[" + string.Join(", ", rows.Select(RegoJson.ToJsonString)) + "]";
}
