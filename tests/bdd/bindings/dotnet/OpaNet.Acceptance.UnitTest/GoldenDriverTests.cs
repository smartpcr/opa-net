// -----------------------------------------------------------------------
// <copyright file="GoldenDriverTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Text;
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
    [DataRow("kind: check\nname: x.json\nactual: x", "no opa 1.23.0 goldens of kind 'check'")]
    [DataRow("kind: cli\nname: missing.json\nactual: x", "kind 'cli' has no golden 'missing.json'")]
    [DataRow("kind: cli\nname: fmt-authz.rego\nactual: { a: 1 }", "golden 'fmt-authz.rego' is not JSON")]
    [DataRow("kind: cli\nname: eval-authz.json", "missing required parameter(s) 'actual'")]
    [DataRow("kind: cli\nname: eval-authz.json\nactual: x\nnormalize: [spaces]", "'normalize'")]
    public void Compare_UnknownGoldenOrInvalidStep_FailsTheStep(string yaml, string message)
    {
        var act = () => Compare(yaml);

        act.Should().Throw<ActionException>().Which.Message.Should().Contain(message);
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
}
