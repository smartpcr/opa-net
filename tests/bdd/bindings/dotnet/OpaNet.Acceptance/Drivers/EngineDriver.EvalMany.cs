// -----------------------------------------------------------------------
// <copyright file="EngineDriver.EvalMany.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Text.Json.Nodes;
using Bdd.Suite.Model;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;

/// <summary><c>engine.evalMany</c>: concurrent evaluation of one prepared query per engine.</summary>
public sealed partial class EngineDriver
{
    /// <summary>The code the product raises for a cancelled evaluation.</summary>
    public const string CancelCode = "eval_cancel_error";

    /// <summary>
    /// Runs <c>engine.evalMany</c>: <c>iterations</c> evaluations through <see cref="Parallel.ForEachAsync{TSource}(IEnumerable{TSource}, ParallelOptions, Func{TSource, CancellationToken, ValueTask})"/>
    /// over one prepared query per engine, each call straight to <c>PreparedQuery.EvaluateAsync</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Iteration <c>i</c> uses <c>inputs[i % inputs.Count]</c>. With <c>swapTo</c>, iterations before
    /// <c>iterations / 2</c> start on <c>engine</c> and the rest on <c>swapTo</c>, and <c>expect</c> holds one value per
    /// engine; otherwise <c>expect</c> holds one value for every input or one per input. An undefined result matches
    /// an expected <see langword="null"/>.
    /// </para>
    /// <para>
    /// <c>cancelRatio</c> picks the cancelled iterations from <c>Random(seed)</c> before any evaluation starts, so the
    /// same seed cancels the same iterations (<c>cancelPoints</c>). A picked evaluation is handed an already cancelled
    /// token: the product still receives the call and raises its own <c>eval_cancel_error</c>, and the outcome does
    /// not depend on thread timing. The step's own cancellation reaches the running evaluations through the loop's
    /// token, and the loop returns only after every evaluation has returned.
    /// </para>
    /// </remarks>
    /// <returns>
    /// The capture: <c>total, ok, errors, cancelled, mismatches, mixedVersions, errorCodes</c>, plus <c>seed</c>,
    /// <c>swapAt</c>, <c>cancelPoints</c> and <c>values</c> (each outcome, the value's JSON, <c>undefined</c> or
    /// <c>error:&lt;code&gt;</c>, with its count); with <c>swapTo</c> also <c>versionsSeen</c>, how many of the two
    /// expected values were returned at least once.
    /// </returns>
    public OrderedMap EvalMany(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var queryText = step.RequiredText("query");
        var swap = step.Text("swapTo");
        var iterations = AtLeastOne(step, "iterations");
        var parallelism = AtLeastOne(step, "parallelism");
        var inputs = step.List("inputs") is { } listed
            ? listed.Select((v, i) => JsonText.Write(v, $"{step.Action}.inputs[{i}]")).ToArray()
            : ["{}"];
        if (inputs.Length == 0)
        {
            throw step.Fail("parameter 'inputs' must hold at least one input");
        }

        var expect = step.List("expect")?.Select((v, i) => JsonNode.Parse(JsonText.Write(v, $"{step.Action}.expect[{i}]"))).ToArray();
        if (expect is not null && (swap is null ? expect.Length != 1 && expect.Length != inputs.Length : expect.Length != 2))
        {
            throw step.Fail(swap is null
                ? $"parameter 'expect' has {expect.Length} values; expected 1 or one per input ({inputs.Length})"
                : $"parameter 'expect' has {expect.Length} values; expected 2 with swapTo, one per engine");
        }

        var ratio = step.Number("cancelRatio") ?? 0;
        if (ratio is < 0 or > 1 || double.IsNaN(ratio))
        {
            throw step.Fail($"parameter 'cancelRatio' is {ratio}; expected a fraction from 0 to 1");
        }

        var seed = step.Int32("seed") ?? 42;
        var random = new Random(seed);
        var cancelAt = new bool[iterations];
        for (var i = 0; i < iterations; i++)
        {
            cancelAt[i] = ratio > 0 && random.NextDouble() < ratio;
        }

        var first = Prepare(step, this.Built(step, step.Text("engine") ?? "default"), queryText);
        var second = swap is null ? first : Prepare(step, this.Built(step, swap), queryText);
        var swapAt = swap is null ? iterations : iterations / 2;
        var outcomes = new QueryOutcome[iterations];
        var options = new ParallelOptions { MaxDegreeOfParallelism = parallelism, CancellationToken = step.Request.Cancellation };
        try
        {
            using var trace = this.Case.StartTrace(step.Action);
            Parallel.ForEachAsync(Enumerable.Range(0, iterations), options, async (i, token) =>
            {
                var query = i < swapAt ? first : second;
                var input = inputs[i % inputs.Length];
                if (cancelAt[i])
                {
                    using var cancelled = new CancellationTokenSource();
                    cancelled.Cancel();
                    outcomes[i] = await query.EvaluateAsync(input, cancelled.Token).ConfigureAwait(false);
                }
                else
                {
                    outcomes[i] = await query.EvaluateAsync(input, token).ConfigureAwait(false);
                }
            }).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) when (step.Request.Cancellation.IsCancellationRequested)
        {
            throw HandlerErrors.TimedOut(step.Request, step.Action);
        }

        return Tally(step, outcomes, cancelAt, expect, inputs.Length, swap is null ? null : swapAt, seed);
    }

    private static OrderedMap Tally(StepReader step, QueryOutcome[] outcomes, bool[] cancelAt, JsonNode?[]? expect, int inputCount, int? swapAt, int seed)
    {
        long ok = 0, errors = 0, cancelled = 0, mismatches = 0, mixed = 0;
        bool seenFirst = false, seenSecond = false;
        var codes = new SortedDictionary<string, long>(StringComparer.Ordinal);
        var values = new SortedDictionary<string, long>(StringComparer.Ordinal);
        var parsed = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        for (var i = 0; i < outcomes.Length; i++)
        {
            var outcome = outcomes[i];
            if (outcome.ErrorCode is { } code)
            {
                Count(codes, code);
                Count(values, "error:" + code);
                if (cancelAt[i] && code == CancelCode)
                {
                    cancelled++;
                }
                else
                {
                    errors++;
                }

                continue;
            }

            ok++;
            Count(values, outcome.ValueJson ?? "undefined");
            if (expect is null)
            {
                continue;
            }

            var expected = swapAt is { } at ? expect[i < at ? 0 : 1] : expect[expect.Length == 1 ? 0 : i % inputCount];
            JsonNode? actual = null;
            if (outcome.ValueJson is { } json && !parsed.TryGetValue(json, out actual))
            {
                actual = JsonNode.Parse(json);
                parsed[json] = actual;
            }

            if (!JsonNode.DeepEquals(actual, expected))
            {
                mismatches++;
                if (swapAt is not null && Mixed(actual, expect[0], expect[1]))
                {
                    mixed++;
                }
            }

            if (swapAt is not null)
            {
                seenFirst |= JsonNode.DeepEquals(actual, expect[0]);
                seenSecond |= JsonNode.DeepEquals(actual, expect[1]);
            }
        }

        var builder = CaptureBuilder.For(step.Spec)
            .Set("total", (long)outcomes.Length)
            .Set("ok", ok)
            .Set("errors", errors)
            .Set("cancelled", cancelled)
            .Set("mismatches", mismatches)
            .Set("mixedVersions", mixed)
            .Set("errorCodes", Counts(codes))
            .Set("seed", (long)seed)
            .Set("swapAt", swapAt is { } swapped ? (long)swapped : null)
            .Set("cancelPoints", Enumerable.Range(0, cancelAt.Length).Where(i => cancelAt[i]).Select(i => (object?)(long)i).ToList())
            .Set("values", Counts(values));
        if (swapAt is not null)
        {
            builder.Set("versionsSeen", (seenFirst ? 1L : 0L) + (seenSecond ? 1L : 0L));
        }

        return builder.Build();
    }

    // A result made of members each equal to the same member of one version's expected value, from both versions.
    private static bool Mixed(JsonNode? actual, JsonNode? a, JsonNode? b)
    {
        List<(JsonNode? Actual, JsonNode? A, JsonNode? B)> members = [];
        switch (actual, a, b)
        {
            case (JsonObject o, JsonObject x, JsonObject y) when o.Count == x.Count && o.Count == y.Count:
                foreach (var (key, value) in o)
                {
                    if (!x.TryGetPropertyValue(key, out var fromA) || !y.TryGetPropertyValue(key, out var fromB))
                    {
                        return false;
                    }

                    members.Add((value, fromA, fromB));
                }

                break;
            case (JsonArray o, JsonArray x, JsonArray y) when o.Count == x.Count && o.Count == y.Count:
                members.AddRange(o.Select((value, i) => (value, x[i], y[i])));
                break;
            default:
                return false;
        }

        bool fromFirst = false, fromSecond = false;
        foreach (var (value, inA, inB) in members)
        {
            var isA = JsonNode.DeepEquals(value, inA);
            var isB = JsonNode.DeepEquals(value, inB);
            if (!isA && !isB)
            {
                return false;
            }

            fromFirst |= isA && !isB;
            fromSecond |= isB && !isA;
        }

        return fromFirst && fromSecond;
    }

    private static IProductQuery Prepare(StepReader step, IProductEngine engine, string query) =>
        engine.Prepare(query, out var error)
        ?? throw step.Fail($"query '{query}' does not prepare: {error?.Code}: {error?.Message}");

    private static int AtLeastOne(StepReader step, string name) =>
        step.Int32(name) is { } value and >= 1 ? value : throw step.Fail($"parameter '{name}' must be at least 1");

    private static void Count(SortedDictionary<string, long> counts, string key) =>
        counts[key] = counts.TryGetValue(key, out var n) ? n + 1 : 1;

    private static OrderedMap Counts(SortedDictionary<string, long> counts)
    {
        var map = new OrderedMap();
        foreach (var (key, count) in counts)
        {
            map.Set(key, count);
        }

        return map;
    }

    private IProductEngine Built(StepReader step, string name)
    {
        var entry = this.Case.Items.TryGetValue(EngineEntry.KeyOf(name), out var value) && value is EngineEntry found
            ? found
            : throw step.Fail($"no engine named '{name}' was built in this case");
        return entry.Engine
            ?? throw step.Fail($"engine '{name}' did not build: {string.Join("; ", entry.BuildErrors.Select(e => e.Message))}");
    }
}
