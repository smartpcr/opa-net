// -----------------------------------------------------------------------
// <copyright file="GoldenDriverTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Text;
using System.Text.Json.Nodes;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Support;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 3.3: <c>golden.compare</c> through its handler against the goldens embedded in <c>OpaNet.Acceptance</c>: a
/// mismatch is data, a match of OpaNet's formatter output with <c>opa fmt</c>, normalization, JSON comparison of a
/// non-string <c>actual</c>, the errors that fail the step and the capture shape.
/// </summary>
[TestClass]
public sealed class GoldenDriverTests
{
    private const string AuthzGolden = "eval-authz.json";

    [TestMethod]
    public void Compare_DifferentBytes_IsMatchFalseWithADiffAndTheStepSucceeds()
    {
        var capture = Compare($"kind: cli\nname: {AuthzGolden}\nactual: not the golden");

        capture.Keys.Should().Equal(CaptureBuilder.For("golden.compare").Keys);
        capture.Value("match").Should().Be(false);
        ((string)capture.Value("diff")!).Should().Contain("first difference at byte 0");
    }

    [TestMethod]
    public void Compare_OpaNetFormatterOutput_MatchesTheOpaFmtGolden()
    {
        var corpus = EmbeddedCorpus.Load(typeof(OpaNetActions).Assembly);
        var document = (OrderedMap)SuiteDocument.Load(EmbeddedCorpus.Text(corpus["subset/test-subset.yaml"])).Value!;
        var firstCase = (OrderedMap)((IList<object?>)document.Value("cases")!)[0]!;
        var module = (string)((IList<object?>)firstCase.Value("modules")!)[0]!;
        var formatted = (string)Run(OpaNetActions.SyntaxFormat, "syntax.format", $"source: {Quote(module)}\nregoVersion: 1").Value("formatted")!;

        var capture = Compare($"kind: fmt\nname: subset/test-subset/0/0.rego\nactual: {Quote(formatted)}");

        capture.Value("diff").Should().Be(string.Empty);
        capture.Value("match").Should().Be(true);
    }

    [TestMethod]
    public void Compare_CrlfOutput_MatchesOnlyWithTheNewlinesNormalization()
    {
        var crlf = GoldenText(AuthzGolden).Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);

        var raw = Compare($"kind: cli\nname: {AuthzGolden}\nactual: {Quote(crlf)}");
        var normalized = Compare($"kind: cli\nname: {AuthzGolden}\nactual: {Quote(crlf)}\nnormalize: [newlines]");

        raw.Value("match").Should().Be(false, "a string actual is compared byte for byte unless the step lists normalize");
        normalized.Value("match").Should().Be(true);
    }

    [TestMethod]
    public void Compare_StructuredActual_IsComparedAsJsonWhateverTheMemberOrder()
    {
        var actual = "{ result: [ { expressions: [ { location: { col: 1, row: 1 }, text: data.authz.allow, value: true } ] } ] }";

        var capture = Compare($"kind: cli\nname: {AuthzGolden}\nactual: {actual}");

        capture.Value("match").Should().Be(true);
        capture.Value("diff").Should().Be(string.Empty);
    }

    [TestMethod]
    public void Compare_StructuredActualThatDiffers_NamesTheFirstDifferingJsonPointer()
    {
        var actual = "{ result: [ { expressions: [ { value: false, text: data.authz.allow, location: { row: 1, col: 1 } } ] } ] }";

        var capture = Compare($"kind: cli\nname: {AuthzGolden}\nactual: {actual}");

        capture.Value("match").Should().Be(false);
        ((string)capture.Value("diff")!).Should().Contain("'/result/0/expressions/0/value'").And.Contain("expected true, actual false");
    }

    [TestMethod]
    public void Compare_CliCaptureWithAnAllStreamsGolden_IsRenderedInTheGoldenLayout()
    {
        const string ErrorGolden = "v2-unsafe-wildcard.error.txt";
        GoldenSet.Load(typeof(OpaNetActions).Assembly, "eval").TryResolve(ErrorGolden, out var bytes).Should().BeTrue();
        var golden = Encoding.UTF8.GetString(bytes!);
        var stdout = golden[(golden.IndexOf("--- stdout\n", StringComparison.Ordinal) + 11)..golden.IndexOf("\n--- stderr\n", StringComparison.Ordinal)];
        string Capture(int exitCode) => $"kind: eval\nname: {ErrorGolden}\nactual: {{ exitCode: {exitCode}, stdout: {Quote(stdout)}, stderr: '', json: {{ errors: [] }} }}";

        var same = Compare(Capture(2));
        var otherExit = Compare(Capture(1));

        same.Value("diff").Should().Be(string.Empty);
        same.Value("match").Should().Be(true);
        otherExit.Value("match").Should().Be(false, "the exit line is part of the golden");
        ((string)otherExit.Value("diff")!).Should().Contain("first difference at byte 6");
    }

    [TestMethod]
    public void Compare_ArrayOrder_MattersUnlessTheStepListsOrder()
    {
        var element = "{ expressions: [ { value: true, text: data.authz.allow, location: { row: 1, col: 1 } } ] }";
        var extraFirst = $"{{ result: [ {{ x: 1 }}, {element} ] }}";

        var ordered = Compare($"kind: cli\nname: {AuthzGolden}\nactual: {extraFirst}");
        var unordered = Compare($"kind: cli\nname: {AuthzGolden}\nactual: {extraFirst}\nnormalize: [order]");

        ((string)ordered.Value("diff")!).Should().Contain("'/result/0/expressions'").And.NotContain("order ignored");
        unordered.Value("match").Should().Be(false);
        ((string)unordered.Value("diff")!).Should().Contain("'/result' (array order ignored): actual element {\"x\":1} is not expected");
    }

    [TestMethod]
    [DataRow("1e-29", false)]
    [DataRow("0.0", true)]
    [DataRow("1", false)]
    public void Compare_StructuredActualNumber_IsEqualOnlyToTheSameDecimalValue(string index, bool match)
    {
        var golden = JsonNode.Parse(GoldenText("parse-authz.json"))!.ToJsonString();
        var first = golden.IndexOf("\"index\":0", StringComparison.Ordinal);
        var actual = golden[..first] + "\"index\":" + index + golden[(first + "\"index\":0".Length)..];

        var capture = Compare($"kind: cli\nname: parse-authz.json\nactual: {actual}");

        capture.Value("match").Should().Be(match);
        if (!match)
        {
            ((string)capture.Value("diff")!).Should().Contain("/index'").And.Contain("expected 0, actual 1", "the step delivers a number, not a string");
        }
    }

    [TestMethod]
    [DataRow("{\"a\":0}", "{\"a\":1e-29}", "", false)]
    [DataRow("{\"a\":1}", "{\"a\":1.00000000000000000000000000001}", "", false)]
    [DataRow("{\"a\":123456789012345678901234567890}", "{\"a\":123456789012345678901234567891}", "", false)]
    [DataRow("{\"a\":1}", "{\"a\":1.0}", "", true)]
    [DataRow("{\"a\":1}", "{\"a\":10e-1}", "", true)]
    [DataRow("{\"a\":-0}", "{\"a\":0}", "", true)]
    [DataRow("{\"a\":-1}", "{\"a\":1}", "", false)]
    [DataRow("{\"timer_rego_query_eval_ns\":1234}", "{\"timer_rego_query_eval_ns\":99}", "timings", true)]
    [DataRow("{\"timer_rego_query_eval_ns\":1234}", "{\"timer_rego_query_eval_ns\":99}", "", false)]
    [DataRow("{\"m\":{\"timer_x\":1.5}}", "{\"m\":{\"timer_x\":2.5}}", "timings", true)]
    [DataRow("{\"m\":{\"timer_x\":1.5}}", "{\"m\":{\"timer_x\":2.25}}", "timings", false)]
    [DataRow("{\"count\":1234}", "{\"count\":99}", "timings", false)]
    [DataRow("{\"timer_x\":\"12\"}", "{\"timer_x\":\"99\"}", "timings", false)]
    [DataRow("{\"took\":\"12ms\"}", "{\"took\":\"1m2.5s\"}", "timings", true)]
    public void CompareJson_ComparesExactValuesAfterTheListedNormalizations(string expected, string actual, string normalize, bool match)
    {
        var json = Drivers.GoldenDriver.CompareJson(Encoding.UTF8.GetBytes(expected), actual, Steps(normalize));

        json.Match.Should().Be(match, json.Diff);
        (json.Diff.Length == 0).Should().Be(match, "a mismatch always explains itself");
    }

    // The timings rule GoldenComparerTests pins on text holds for a structured actual too, and only for timer_* members.
    [TestMethod]
    [DataRow("{\"timer_rego_query_eval_ns\":1234}", "{\"timer_rego_query_eval_ns\":99}")]
    [DataRow("{\"m\":{\"timer_x\":1.5}}", "{\"m\":{\"timer_x\":2.25}}")]
    [DataRow("{\"count\":1234}", "{\"count\":99}")]
    [DataRow("{\"timer_x\":\"12\"}", "{\"timer_x\":\"99\"}")]
    public void CompareJson_Timings_AgreesWithTheTextComparer(string expected, string actual)
    {
        var text = GoldenComparer.Compare(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(actual), Steps("timings"));

        Drivers.GoldenDriver.CompareJson(Encoding.UTF8.GetBytes(expected), actual, Steps("timings")).Match.Should().Be(text.Match);
    }

    [TestMethod]
    [DataRow("kind: differential\nname: x.json\nactual: x", "no opa 1.23.0 goldens of kind 'differential'")]
    [DataRow("kind: cli\nname: missing.json\nactual: x", "kind 'cli' has no golden 'missing.json'")]
    [DataRow("kind: cli\nname: fmt-authz.rego\nactual: { a: 1 }", "golden 'fmt-authz.rego' is not JSON")]
    [DataRow("kind: cli\nname: eval-authz.json", "missing required parameter(s) 'actual'")]
    [DataRow("kind: cli\nname: eval-authz.json\nactual: x\nnormalize: [spaces]", "'normalize'")]
    [DataRow("kind: eval\nname: v2-unsafe-wildcard.error.txt\nactual: { exitCode: 2, stdout: '' }", "integer 'exitCode' and string 'stdout' and 'stderr'")]
    public void Compare_UnknownGoldenOrInvalidStep_FailsTheStep(string yaml, string message)
    {
        var act = () => Compare(yaml);

        act.Should().Throw<ActionException>().Which.Message.Should().Contain(message);
    }

    [TestMethod]
    [DataRow(false, "authz.rego: input SHA-256 is")]
    [DataRow(true, "gone.json: golden listed in cli.meta.json is missing")]
    public void Compare_StaleGoldenSet_FailsTheStepOnEveryCallAndLoadsTheKindOnce(bool listMissingGolden, string problem)
    {
        var input = Encoding.UTF8.GetBytes("package authz\n");
        var listed = new Dictionary<string, GoldenEntry>(StringComparer.Ordinal) { ["out.json"] = new() { Inputs = ["authz.rego"] } };
        if (listMissingGolden)
        {
            listed["gone.json"] = new() { Inputs = ["authz.rego"] };
        }

        var sidecar = new GoldenSidecar
        {
            Schema = 1,
            Kind = "cli",
            Opa = EmbeddedCorpus.OpaVersion,
            Golden = "cli/",
            InputRoot = "cli/",
            Layout = GoldenSidecar.ExplicitLayout,
            Inputs = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["authz.rego"] = listMissingGolden ? EmbeddedCorpus.Sha256Hex(input) : new string('0', 64),
            },
            Goldens = listed,
        };
        var set = new GoldenSet(
            sidecar,
            new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["authz.rego"] = input },
            new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["out.json"] = Encoding.UTF8.GetBytes("{}") });
        var loads = 0;
        GoldenSet? Loader(string kind)
        {
            loads++;
            return kind == "cli" ? set : null;
        }

        Func<string, GoldenSet?> loader = Loader;

        for (var call = 0; call < 2; call++)
        {
            var run = FakeActionRequest.NewRun();
            var request = FakeActionRequest.For("golden.compare", "kind: cli\nname: out.json\nactual: x", run);
            var context = run.Begin(CaseKey.From(request));

            var act = () => new Drivers.GoldenDriver(context, ServiceSeams.Default(), loader).Compare(StepReader.For(request));

            act.Should().Throw<ActionException>().Which.Message.Should()
                .Contain("cli goldens are stale (1 problem(s))").And.Contain("scripts/regen-goldens.ps1").And.Contain(problem);
        }

        loads.Should().Be(1, "a kind's staleness is checked once per loader and the failure is cached");
    }

    [TestMethod]
    public void Compare_HoldsNoCaseResources_SoCaseEndHasNothingToRelease()
    {
        var run = FakeActionRequest.NewRun();
        var request = FakeActionRequest.For("golden.compare", $"kind: cli\nname: {AuthzGolden}\nactual: x", run);
        var context = run.Begin(CaseKey.From(request));

        OpaNetActions.GoldenCompare(request);

        context.Workspace.Should().BeNull();
        var end = (OrderedMap)OpaNetActions.CaseEnd(FakeActionRequest.For("case.end", string.Empty, run))!;
        ((IEnumerable<object?>)end.Value("leaks")!).Should().BeEmpty();
    }

    private static OrderedMap Compare(string yaml) => Run(OpaNetActions.GoldenCompare, "golden.compare", yaml);

    private static OrderedMap Run(Func<ActionRequest, object?> handler, string action, string yaml)
    {
        var run = FakeActionRequest.NewRun();
        var request = FakeActionRequest.For(action, yaml, run);
        run.Begin(CaseKey.From(request));
        return (OrderedMap)handler(request)!;
    }

    private static string GoldenText(string name)
    {
        GoldenSet.Load(typeof(OpaNetActions).Assembly, "cli").TryResolve(name, out var golden).Should().BeTrue();
        return Encoding.UTF8.GetString(golden!);
    }

    private static string Quote(string text) => JsonText.Write(text, "text");

    private static GoldenNormalization[] Steps(string normalize) =>
        normalize.Length == 0 ? [] : [Enum.Parse<GoldenNormalization>(normalize, ignoreCase: true)];
}
