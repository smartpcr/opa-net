// -----------------------------------------------------------------------
// <copyright file="EvalGoldenTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.Runtime;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 4.6 scenario A6 "differential results": every policy of the differential set, evaluated through the facade,
/// equals the committed <c>opa eval --format json</c> golden (<c>goldens/eval.tar.gz</c>, generated off-gate by
/// <c>scripts/regen-goldens.ps1</c> from <c>differential/manifest.json</c>).
/// </summary>
[TestClass]
public sealed class EvalGoldenTests
{
    private const string ErrorSuffix = ".error.txt";

    private static readonly Lazy<GoldenSet> Goldens = new(() => GoldenSet.Load(typeof(EvalGoldenTests).Assembly, "eval"));

    public static IEnumerable<object[]> Cases =>
        Manifest().Select(c => new object[] { c["name"]!.GetValue<string>() });

    [TestMethod]
    public void EvalGoldens_AreNotStale_AndCoverEveryManifestCase()
    {
        var set = Goldens.Value;
        set.AssertNotStale();

        var names = Manifest().Select(c => c["name"]!.GetValue<string>()).ToList();
        names.Should().NotBeEmpty();
        set.Goldens.Keys.Select(k => k.EndsWith(ErrorSuffix, StringComparison.Ordinal) ? k[..^ErrorSuffix.Length] : k[..^".json".Length])
            .Should().BeEquivalentTo(names, "each manifest case has exactly one golden");
    }

    [TestMethod]
    [DynamicData(nameof(Cases))]
    public async Task DifferentialPolicy_ThroughTheFacade_EqualsTheOpaEvalGolden(string name)
    {
        var testCase = Manifest().Single(c => c["name"]!.GetValue<string>() == name);
        var set = Goldens.Value;

        // opa eval 1.23 parses -d modules as Rego v1; a module importing rego.v2 is lifted on its own.
        var builder = new RegoEngineBuilder().WithRegoVersion(RegoVersion.V1);
        foreach (var module in testCase["modules"]!.AsArray().Select(m => m!.GetValue<string>()))
        {
            builder.AddModule(module, EmbeddedCorpus.Text(set.Inputs[module]));
        }

        using var input = testCase["input"] is { } inputFile ? JsonDocument.Parse(set.Inputs[inputFile.GetValue<string>()]) : null;
        var query = testCase["query"]!.GetValue<string>();

        if (set.Goldens.TryGetValue(name + ErrorSuffix, out var errorGolden))
        {
            var act = async () => await builder.Build().Prepare(query).EvaluateAsync(input);
            var error = (await act.Should().ThrowAsync<RegoCompileException>()).Which;
            ActualErrors(error).Should().BeEquivalentTo(GoldenErrors(EmbeddedCorpus.Text(errorGolden)), o => o.WithStrictOrdering());
            return;
        }

        var result = await builder.Build().Prepare(query).EvaluateAsync(input);
        var expected = JsonNode.Parse(set.Goldens[name + ".json"])!["result"]!.AsArray();

        result.Results.Should().HaveCount(expected.Count);
        for (var r = 0; r < expected.Count; r++)
        {
            var want = expected[r]!["expressions"]!.AsArray();
            var got = result.Results[r].Expressions;
            got.Should().HaveCount(want.Count);
            for (var e = 0; e < want.Count; e++)
            {
                got[e].Text.Should().Be(want[e]!["text"]!.GetValue<string>());
                (got[e].Location.Row, got[e].Location.Col).Should().Be(
                    (want[e]!["location"]!["row"]!.GetValue<int>(), want[e]!["location"]!["col"]!.GetValue<int>()));
                // opa eval prints values as JSON (a set becomes its sorted array), so compare the JSON form.
                var gotValue = RegoJson.Parse(RegoJson.ToJsonString(got[e].Value));
                var wantValue = RegoJson.Parse(want[e]!["value"]!.ToJsonString());
                gotValue.Should().Be(wantValue, $"{name}: expected {RegoJson.ToJsonString(wantValue)} got {RegoJson.ToJsonString(gotValue)}");
            }

            var wantBindings = expected[r]!["bindings"]?.AsObject() ?? new JsonObject();
            var gotBindings = result.Results[r].Bindings;
            gotBindings.Keys.Should().BeEquivalentTo(wantBindings.Select(b => b.Key), $"{name}: result {r} binding names");
            foreach (var (key, node) in wantBindings)
            {
                var gotValue = RegoJson.Parse(RegoJson.ToJsonString(gotBindings[key]));
                var wantValue = RegoJson.Parse(node!.ToJsonString());
                gotValue.Should().Be(wantValue, $"{name}: binding {key} expected {RegoJson.ToJsonString(wantValue)} got {RegoJson.ToJsonString(gotValue)}");
            }
        }
    }

    private static List<JsonNode> Manifest() =>
        [.. JsonNode.Parse(Goldens.Value.Inputs["manifest.json"])!["cases"]!.AsArray().Select(c => c!)];

    private static IEnumerable<(string Code, string Message, string? File, int Row, int Col)> ActualErrors(RegoCompileException error) =>
        error.Errors.Select(d => (d.Code, d.Message, d.Location?.File, d.Location?.Row ?? 0, d.Location?.Col ?? 0));

    // An error golden is "exit: N", "--- stdout", opa's {"errors": [...]} JSON, "--- stderr", stderr.
    private static IEnumerable<(string Code, string Message, string? File, int Row, int Col)> GoldenErrors(string golden)
    {
        var start = golden.IndexOf("--- stdout", StringComparison.Ordinal) + "--- stdout".Length;
        var end = golden.IndexOf("--- stderr", start, StringComparison.Ordinal);
        var errors = JsonNode.Parse(golden[start..end])!["errors"]!.AsArray();
        return errors.Select(e => (
            e!["code"]!.GetValue<string>(),
            e["message"]!.GetValue<string>(),
            e["location"]?["file"]?.GetValue<string>(),
            e["location"]?["row"]?.GetValue<int>() ?? 0,
            e["location"]?["col"]?.GetValue<int>() ?? 0)).ToList();
    }
}
