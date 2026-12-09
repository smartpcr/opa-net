// -----------------------------------------------------------------------
// <copyright file="CaptureBuilderTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Support;

/// <summary>
/// Stage 2.1: <see cref="CaptureBuilder"/> builds a capture with exactly the catalog's keys (ID-7), product errors become
/// capture data (architecture 4.7), and a driver (AD-13) runs against a fake request.
/// </summary>
[TestClass]
public sealed class CaptureBuilderTests
{
    private static readonly string[] EvalKeysWithoutTraceCounts =
        ActionCatalog.Default.Get("engine.eval").CaptureKeys.Where(k => k != "traceCounts").ToArray();

    [TestMethod]
    public void CatalogShape_CaptureMissingTraceCounts_FailsNamingIt()
    {
        var capture = Filled(new CaptureBuilder("engine.eval", EvalKeysWithoutTraceCounts)).Build();

        var problems = CatalogShape.Check("engine.eval", capture);
        var act = () => CatalogShape.AssertMatches("engine.eval", capture);

        problems.Should().Equal("missing key 'traceCounts'");
        act.Should().Throw<AssertFailedException>().WithMessage("*traceCounts*");
    }

    [TestMethod]
    public void Build_DeclaredKeyNeverSet_FailsNamingIt()
    {
        var builder = CaptureBuilder.For("engine.eval");
        foreach (var key in EvalKeysWithoutTraceCounts)
        {
            builder.Set(key, null);
        }

        var act = () => builder.Build();

        act.Should().Throw<ActionException>().WithMessage("engine.eval: capture does not match actions.catalog.yaml: missing key(s) 'traceCounts'");
    }

    [TestMethod]
    public void Build_KeepsDeclaredOrderThenExtras_AndMatchesTheCatalogShape()
    {
        var builder = CaptureBuilder.For("engine.eval");
        builder.Set("extra", "kept: the shape is open");
        var capture = Filled(builder).Build();

        capture.Keys.Should().Equal([.. ActionCatalog.Default.Get("engine.eval").CaptureKeys, "extra"]);
        CatalogShape.AssertMatches("engine.eval", capture);
    }

    [TestMethod]
    public void Build_UndeclaredKeyOnAClosedShape_Fails()
    {
        CaptureBuilder.For("case.begin").Closed.Should().BeTrue();
        var builder = new CaptureBuilder("x.closed", ["ok"], closed: true).Set("ok", true).Set("surprise", 1L);

        var act = () => builder.Build();

        act.Should().Throw<ActionException>().WithMessage("*undeclared key(s) 'surprise'*");
    }

    [TestMethod]
    public void Error_ProductFailureBecomesTheErrorKey_WhereTheCatalogDeclaresIt()
    {
        var capture = Filled(CaptureBuilder.For("engine.eval"))
            .Error(new ProductError("eval_type_error", "operand 1 must be number", "a.rego", 4, 9))
            .Build();

        capture.Map("error")!.Text("code").Should().Be("eval_type_error");
        CatalogShape.AssertMatches("engine.eval", capture);
    }

    [TestMethod]
    public void Errors_DiagnosticsBecomeTheErrorsKey()
    {
        var capture = CaptureBuilder.For("engine.build")
            .Set("ok", false).Set("name", "default").Set("profile", new List<object?>()).Set("missingBuiltins", new List<object?>())
            .Errors([new ProductError("rego_parse_error", "unexpected eof", "a.rego", 1, 1)])
            .Set("errorCount", 1L)
            .Build();

        ((List<object?>)capture.Value("errors")!).Should().ContainSingle();
        CatalogShape.AssertMatches("engine.build", capture);
    }

    [TestMethod]
    public void Error_ActionWithoutAnErrorKey_IsAHarnessFailure()
    {
        var act = () => CaptureBuilder.For("case.begin").Error(new ProductError("x", "boom"));

        act.Should().Throw<ActionException>().WithMessage("case.begin: declares no 'error' capture*boom");
    }

    [TestMethod]
    public void Driver_RunsAgainstAFakeRequest_AndReturnsTheCatalogShape()
    {
        var run = FakeActionRequest.NewRun();
        var request = FakeActionRequest.For("engine.eval", "query: data.x\ntrace: notes", run);
        var context = run.Begin(CaseKey.From(request));

        var capture = new EchoEvalDriver(context, ServiceSeams.Default()).Eval(StepReader.For(request));

        capture.Value("value").Should().Be("data.x");
        capture.Map("traceCounts")!.Value("notes").Should().Be(1L);
        CatalogShape.AssertMatches("engine.eval", capture);
    }

    private static CaptureBuilder Filled(CaptureBuilder builder)
    {
        var sample = new Dictionary<string, object?>
        {
            ["defined"] = true,
            ["value"] = 1L,
            ["results"] = new List<object?>(),
            ["resultCount"] = 0L,
            ["error"] = new ProductError("none", "no error").ToMap(),
            ["trace"] = new List<object?>(),
            ["metrics"] = new OrderedMap(),
            ["printOutput"] = new List<object?>(),
            ["durationMs"] = 0.0,
            ["traceCounts"] = new OrderedMap(),
            ["builtinCalls"] = new OrderedMap(),
            ["ndCacheEntries"] = 0L,
            ["query"] = "data.x",
        };
        foreach (var key in builder.Keys)
        {
            builder.Set(key, sample[key]);
        }

        return builder;
    }

    /// <summary>A driver of the AD-13 shape: parameters in through a <see cref="StepReader"/>, capture out.</summary>
    private sealed class EchoEvalDriver(AcceptanceCase context, ServiceSeams seams) : AcceptanceDriver(context, seams)
    {
        public OrderedMap Eval(StepReader step)
        {
            var counts = new OrderedMap();
            counts.Set(step.Text("trace")!, 1L);
            var builder = CaptureBuilder.For("engine.eval")
                .Set("defined", true)
                .Set("value", step.RequiredText("query"))
                .Set("results", new List<object?>())
                .Set("resultCount", 1L)
                .Set("error", new ProductError("none", "no error").ToMap())
                .Set("trace", new List<object?>())
                .Set("metrics", new OrderedMap())
                .Set("printOutput", new List<object?>(this.Seams.PrintSink?.Lines ?? []))
                .Set("durationMs", 0.0)
                .Set("traceCounts", counts)
                .Set("builtinCalls", new OrderedMap())
                .Set("ndCacheEntries", 0L)
                .Set("query", step.RequiredText("query"));
            return builder.Build();
        }
    }
}
