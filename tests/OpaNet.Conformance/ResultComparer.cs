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
/// result rows must match in order (architecture.md S8 step 3). As upstream converts every binding with
/// <c>ast.JSON</c>, a set in a binding is compared as the array of its elements in sorted order. <c>want_error</c>
/// is always an ordinal substring match (upstream <c>testAssertErrorText</c>); <c>strict_error</c> does not change
/// the text check; the target reads <see cref="ConformanceCase.StrictError"/> only as the engine option (upstream
/// <c>StrictBuiltinErrors</c>, architecture.md S8 step 3, E2E-P1-10).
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
            textMatched = isError && ErrorTextMatches(wantText, actual.ErrorMessage!);
            if (!isError)
            {
                failures.Add($"expected error text \"{wantText}\" but got success");
            }
            else if (textMatched == false)
            {
                failures.Add($"expected error text containing \"{wantText}\" but got \"{actual.ErrorMessage}\"");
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
    /// <c>want_error</c> check: the actual text must contain <paramref name="want"/> (ordinal), as upstream
    /// <c>testAssertErrorText</c> does whether or not <c>strict_error</c> is set.
    /// </summary>
    public static bool ErrorTextMatches(string want, string actual)
    {
        ArgumentNullException.ThrowIfNull(want);
        ArgumentNullException.ThrowIfNull(actual);
        return actual.Contains(want, StringComparison.Ordinal);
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

    private static RegoObject Normalize(IReadOnlyDictionary<string, RegoValue> row, bool sortBindings, bool ignoreGeneratedVars) =>
        RegoObject.FromStringKeys(row
            .Where(b => !ignoreGeneratedVars || !b.Key.StartsWith(GeneratedVarPrefix, StringComparison.Ordinal))
            .Select(b => KeyValuePair.Create(b.Key, Json(b.Value)))
            .Select(b => KeyValuePair.Create(
                b.Key,
                sortBindings && b.Value is RegoArray array ? new RegoArray(array.Order()) : b.Value)));

    // Upstream compares ast.JSON(value): a set becomes the array of its elements in sorted order, and a non-string
    // object key becomes its json.Marshal text, at any depth.
    private static RegoValue Json(RegoValue value) => value switch
    {
        RegoSet set => new RegoArray(set.Items.Select(Json)),
        RegoArray array => new RegoArray(array.Items.Select(Json)),
        RegoObject obj => new RegoObject(obj.Select(e => KeyValuePair.Create(JsonKey(e.Key), Json(e.Value)))),
        _ => value,
    };

    private static RegoValue JsonKey(RegoValue key) => key as RegoString ?? new RegoString(RegoJson.ToJsonString(Json(key)));

    private static string Show(IEnumerable<RegoObject> rows) => "[" + string.Join(", ", rows.Select(RegoJson.ToJsonString)) + "]";
}
