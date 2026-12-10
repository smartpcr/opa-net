// -----------------------------------------------------------------------
// <copyright file="StepReaderTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance;
using OpaNet.Acceptance.Support;

/// <summary>
/// Stage 2.1: <see cref="StepReader"/> reads parameters with the catalog's defaults and fails the step, naming the
/// parameter, on anything it cannot honour (HC-17); <see cref="HandlerErrors.Run"/> maps harness errors and timeouts
/// (architecture 4.7).
/// </summary>
[TestClass]
public sealed class StepReaderTests
{
    [TestMethod]
    public void Unsupported_ParameterTheDriverCannotHonour_FailsNamingIt()
    {
        var request = FakeActionRequest.For("engine.build", "interQueryCache: true");
        var reader = StepReader.For(request);

        var act = () => reader.Unsupported("interQueryCache", "PG-17");

        act.Should().Throw<ActionException>().WithMessage("engine.build.interQueryCache: not supported*PG-17*");
    }

    [TestMethod]
    public void Unsupported_ParameterAbsentOrAtItsDefault_Passes()
    {
        StepReader.For(FakeActionRequest.For("engine.build")).Unsupported("interQueryCache", "PG-17");
        StepReader.For(FakeActionRequest.For("engine.build", "strict: false")).Unsupported("strict", "PG-17");

        var act = () => StepReader.For(FakeActionRequest.For("engine.build", "strict: true")).Unsupported("strict", "PG-17");

        act.Should().Throw<ActionException>().WithMessage("engine.build.strict: not supported*");
    }

    [TestMethod]
    public void For_UndeclaredParameter_FailsNamingItAndTheDeclaredOnes()
    {
        var act = () => StepReader.For(FakeActionRequest.For("engine.eval", "qeury: data.x"));

        act.Should().Throw<ActionException>()
            .WithMessage("engine.eval: *: unknown parameter(s) 'qeury'; engine.eval declares: engine, query, *");
    }

    [TestMethod]
    public void For_RuntimeKeys_AreNotParameters()
    {
        var reader = StepReader.For(FakeActionRequest.For("engine.eval", "query: data.x\nwhy: proves it\ncaptureAs: r\ntimeoutSec: 5"));

        reader.RequiredText("query").Should().Be("data.x");
    }

    [TestMethod]
    public void For_ExpansionMarkers_AreNotParameters()
    {
        var reader = StepReader.For(FakeActionRequest.For(
            "fixture.workspace",
            "name: ws\n__provenance: case step 1\n__stepId: s/0\n__stepFile: suite.yml\n__stepPointer: /cases/0/steps/0\n"
                + "__keyword: given\n__sentence: a workspace\n__row: { a: 1 }\n__rowIndex: 1\n__rowCount: 2"));

        reader.RequiredText("name").Should().Be("ws");
    }

    [TestMethod]
    public void For_OtherDoubleUnderscoreKey_FailsNamingIt()
    {
        var act = () => StepReader.For(FakeActionRequest.For("fixture.workspace", "name: ws\n__stepId: s1\n__origin: x"));

        act.Should().Throw<ActionException>().WithMessage("*unknown parameter(s) '__origin';*");
    }

    [TestMethod]
    [DataRow("__origin")]
    [DataRow("__testIndex")]
    [DataRow("__examplesRow")]
    public void For_CaseLevelOrUnknownMarker_FailsNamingOnlyIt(string key)
    {
        // __testIndex and __examplesRow are case-map keys in BddSuite 0.8.1, never step keys (D-20).
        var act = () => StepReader.For(FakeActionRequest.For(
            "fixture.workspace",
            $"name: ws\n__provenance: case step 1\n__stepId: s/0\n__stepFile: suite.yml\n__stepPointer: /cases/0/steps/0\n"
                + $"__keyword: given\n__sentence: a workspace\n__row: {{ a: 1 }}\n__rowIndex: 1\n__rowCount: 2\n{key}: 0"));

        act.Should().Throw<ActionException>().WithMessage($"*unknown parameter(s) '{key}';*");
    }

    [TestMethod]
    public void For_MissingRequiredParameter_Fails()
    {
        var act = () => StepReader.For(FakeActionRequest.For("engine.eval", "engine: e"));

        act.Should().Throw<ActionException>().WithMessage("*missing required parameter(s) 'query'*");
    }

    [TestMethod]
    public void Accessors_ApplyTheCatalogDefaults()
    {
        var reader = StepReader.For(FakeActionRequest.For("engine.eval", "query: data.x"));

        reader.Text("engine").Should().Be("default");
        reader.Text("trace").Should().Be("off");
        reader.Int32("repeat").Should().Be(1);
        reader.Bool("metrics").Should().BeFalse();
        reader.Integer("timeoutMs").Should().BeNull();
        reader.Has("engine").Should().BeFalse();
    }

    [TestMethod]
    public void Accessors_ReadTypedValues()
    {
        var reader = StepReader.For(FakeActionRequest.For(
            "engine.build",
            "name: e1\nregoVersion: 1\nbuiltinPackages: [crypto, net]\nmodules: { a.rego: 'package a' }\ndata: { x: [1, 2.5, true] }"));

        reader.Text("name").Should().Be("e1");
        reader.Integer("regoVersion").Should().Be(1L);
        reader.TextList("builtinPackages").Should().Equal("crypto", "net");
        reader.Map("modules")!.Text("a.rego").Should().Be("package a");
        using var data = reader.Json("data")!;
        data.RootElement.GetRawText().Should().Be("{\"x\":[1,2.5,true]}");
    }

    [TestMethod]
    public void Accessors_WrongTypeOrValueOutsideTheEnum_FailNamingTheParameter()
    {
        var wrongType = () => StepReader.For(FakeActionRequest.For("engine.eval", "query: data.x\nrepeat: many")).Int32("repeat");
        var outsideEnum = () => StepReader.For(FakeActionRequest.For("engine.eval", "query: data.x\ntrace: verbose")).Text("trace");

        wrongType.Should().Throw<ActionException>().WithMessage("*'repeat'*integer*");
        outsideEnum.Should().Throw<ActionException>().WithMessage("*'trace'*verbose*");
    }

    [TestMethod]
    public void Accessors_UndeclaredName_IsAHandlerBug()
    {
        var reader = StepReader.For(FakeActionRequest.For("engine.eval", "query: data.x"));

        var act = () => reader.Text("qeury");

        act.Should().Throw<ArgumentException>().WithMessage("*qeury*");
    }

    [TestMethod]
    public void Run_MapsHarnessErrorsToFailedAndCancellationToTimedOut()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var request = FakeActionRequest.For("engine.eval", "query: x", cancellation: cancelled.Token);

        var failed = () => HandlerErrors.Run(FakeActionRequest.For("engine.eval"), () => throw new IOException("disk full"));
        var timedOut = () => HandlerErrors.Run(request, () => throw new OperationCanceledException(cancelled.Token));
        var kept = ActionException.AssertionFailed("kept");
        var passThrough = () => HandlerErrors.Run(request, () => throw kept);

        failed.Should().Throw<ActionException>().WithMessage("engine.eval: fake/case: IOException: disk full");
        timedOut.Should().Throw<ActionException>().Which.Reason.Should().Be(ActionException.TimedOut("x").Reason);
        passThrough.Should().Throw<ActionException>().Which.Should().BeSameAs(kept);
    }

    [TestMethod]
    public void ProductError_BecomesCaptureData()
    {
        var map = new ProductError("rego_parse_error", "unexpected }", "a.rego", 3, 7).ToMap();

        map.Text("code").Should().Be("rego_parse_error");
        map.Text("message").Should().Be("unexpected }");
        var location = map.Map("location")!;
        location.Text("file").Should().Be("a.rego");
        location.Value("row").Should().Be(3L);
        location.Value("col").Should().Be(7L);
        map.Keys.Should().NotContain("details");
    }

    [TestMethod]
    public void ProductError_DetailLines_BecomeCaptureData()
    {
        var map = new ProductError("rego_type_error", "match error", "a.rego", 6, 6, ["left  : number", "right : string"]).ToMap();

        map.Value("details").Should().BeEquivalentTo(new List<object?> { "left  : number", "right : string" });
    }
}
