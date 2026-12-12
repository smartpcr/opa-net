// -----------------------------------------------------------------------
// <copyright file="EvalManyTests.cs" company="Microsoft Corp.">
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
/// Stage 5.5: <c>engine.evalMany</c> through its handler, against concurrent <c>PreparedQuery.EvaluateAsync</c> calls
/// in the product load context: per-result expectations, the swap between engines, seeded cancellation and
/// determinism under a seed.
/// </summary>
[TestClass]
public sealed class EvalManyTests
{
    private const string V1 = "modules:\n  p.rego: \"package p\\nv := \\\"r1\\\"\\nallow if input.admin\\n\"";
    private const string V2 = "modules:\n  p.rego: \"package p\\nv := \\\"r2\\\"\\n\"";

    [TestMethod]
    public void EvalMany_SeedThreeSwapAtHundred_TwoRunsReturnTheSameMultisetAndCancellationPoints()
    {
        const string Many = "engine: e1\nswapTo: e2\nquery: data.p.v\nexpect: [r1, r2]\nparallelism: 16\niterations: 200\ncancelRatio: 0.25\nseed: 3";

        var first = Run(Many);
        var second = Run(Many);

        first.Value("total").Should().Be(200L);
        first.Value("swapAt").Should().Be(100L);
        first.Value("versionsSeen").Should().Be(2L);
        first.Value("seed").Should().Be(3L);
        first.Value("mismatches").Should().Be(0L);
        first.Value("errors").Should().Be(0L);
        var points = (List<object?>)first.Value("cancelPoints")!;
        points.Should().NotBeEmpty().And.HaveCount((int)(long)first.Value("cancelled")!);
        ((long)first.Value("ok")! + (long)first.Value("cancelled")!).Should().Be(200L);
        ((OrderedMap)first.Value("errorCodes")!).Value(EngineDriver.CancelCode).Should().Be(first.Value("cancelled"));
        JsonText.Write(second.Value("values"), "values").Should().Be(JsonText.Write(first.Value("values"), "values"));
        JsonText.Write(second.Value("cancelPoints"), "cancelPoints").Should().Be(JsonText.Write(points, "cancelPoints"));

        static OrderedMap Run(string yaml)
        {
            var run = Begin();
            Step(run, "engine.build", "name: e1\n" + V1);
            Step(run, "engine.build", "name: e2\n" + V2);
            var capture = Step(run, "engine.evalMany", yaml);
            Step(run, "case.end", string.Empty);
            return capture;
        }
    }

    [TestMethod]
    public void EvalMany_ExpectPerInput_CountsMismatchesAndUndefinedMatchesNull()
    {
        var run = Begin();
        Step(run, "engine.build", V1);

        var exact = Step(run, "engine.evalMany", "query: data.p.allow\ninputs: [{ admin: true }, { admin: false }]\nexpect: [true, null]\nparallelism: 8\niterations: 64");
        var wrong = Step(run, "engine.evalMany", "query: data.p.allow\ninputs: [{ admin: true }, { admin: false }]\nexpect: [true]\niterations: 64");

        exact.Value("ok").Should().Be(64L);
        exact.Value("mismatches").Should().Be(0L);
        exact.Value("cancelled").Should().Be(0L);
        ((List<object?>)exact.Value("cancelPoints")!).Should().BeEmpty();
        exact.Value("swapAt").Should().BeNull();
        exact.Has("versionsSeen").Should().BeFalse();
        ((OrderedMap)exact.Value("values")!).Value("undefined").Should().Be(32L);
        wrong.Value("mismatches").Should().Be(32L, "the single expected value applies to every input");
    }

    [TestMethod]
    public void EvalMany_CancelRatioOne_EveryEvaluationRaisesTheProductsCancelError()
    {
        var run = Begin();
        Step(run, "engine.build", V1);

        var storm = Step(run, "engine.evalMany", "query: data.p.v\nparallelism: 64\niterations: 64\ncancelRatio: 1.0");

        storm.Value("cancelled").Should().Be(64L);
        storm.Value("ok").Should().Be(0L);
        storm.Value("errors").Should().Be(0L);
        ((OrderedMap)storm.Value("errorCodes")!).Value(EngineDriver.CancelCode).Should().Be(64L);
    }

    // A pre-cancelled token would raise eval_cancel_error before evaluation starts and never enter test.block, so the
    // entry count proves each evaluation was cancelled in flight, and the step returning proves the builtin woke.
    [TestMethod]
    [DataRow(64, 64, DisplayName = "one wave")]
    [DataRow(16, 40, DisplayName = "waves of 16, then 8")]
    public void EvalMany_CancelRatioOneOnBlockingBuiltin_EachEvaluationEntersTheBuiltinAndIsReleasedByItsCancellation(int parallelism, int iterations)
    {
        var run = FakeActionRequest.NewRun();
        var context = run.Begin(CaseKey.From(FakeActionRequest.For("case.begin", string.Empty, run)));
        Step(run, "engine.build", "modules:\n  b.rego: \"package b\\nr if test.block()\\n\"\ncustomBuiltins:\n  - { name: test.block, decl: { args: [], result: boolean }, behavior: block }");
        var probe = ((EngineEntry)context.Items[EngineEntry.KeyOf("default")]!).Probe!;

        // The step's budget: without the waves every evaluation would block until it, and the step would time out.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var storm = Step(run, "engine.evalMany", $"query: data.b.r\nparallelism: {parallelism}\niterations: {iterations}\ncancelRatio: 1.0", timeout.Token);

        probe.Entries("test.block").Should().Be(iterations, "every evaluation reached test.block before it was cancelled");
        storm.Value("cancelled").Should().Be((long)iterations);
        storm.Value("errors").Should().Be(0L);
        ((OrderedMap)storm.Value("errorCodes")!).Value(EngineDriver.CancelCode).Should().Be((long)iterations);
        ((List<object?>)storm.Value("cancelPoints")!).Should().HaveCount(iterations);
    }

    [TestMethod]
    public void EvalMany_ResultMixingBothVersions_CountsAsMixedVersion()
    {
        var run = Begin();
        Step(run, "engine.build", "name: a\nmodules:\n  p.rego: \"package p\\nd := {\\\"policy\\\": \\\"r1\\\", \\\"data\\\": \\\"r2\\\"}\\n\"");
        Step(run, "engine.build", "name: b\nmodules:\n  p.rego: \"package p\\nd := {\\\"policy\\\": \\\"r2\\\", \\\"data\\\": \\\"r2\\\"}\\n\"");

        var run2 = Step(run, "engine.evalMany", "engine: a\nswapTo: b\nquery: data.p.d\nexpect: [{ policy: r1, data: r1 }, { policy: r2, data: r2 }]\niterations: 10");

        run2.Value("mismatches").Should().Be(5L);
        run2.Value("mixedVersions").Should().Be(5L);
    }

    // HA-010 compares this digest across a sequential, a parallel and a reversed-input run of independent engines.
    [TestMethod]
    public void EvalMany_ResultsDigest_IgnoresInputOrderParallelismAndKeyOrder_AndChangesWithAnyResult()
    {
        var run = Begin();
        Step(run, "engine.build", "name: a\n" + V1);
        Step(run, "engine.build", "name: b\n" + V1);
        Step(run, "engine.build", "name: c\n" + V2);

        var sequential = Step(run, "engine.evalMany", "engine: a\nquery: data.p\ninputs: [{ admin: true, n: 1 }, { admin: false }]\nparallelism: 1\niterations: 2");
        var reversed = Step(run, "engine.evalMany", "engine: b\nquery: data.p\ninputs: [{ admin: false }, { n: 1, admin: true }]\nparallelism: 8\niterations: 16");
        var other = Step(run, "engine.evalMany", "engine: c\nquery: data.p\ninputs: [{ admin: true, n: 1 }, { admin: false }]\nparallelism: 1\niterations: 2");

        sequential.Value("resultsDigest").Should().BeOfType<string>().Which.Should().MatchRegex("^[0-9a-f]{64}$");
        reversed.Value("resultsDigest").Should().Be(sequential.Value("resultsDigest"));
        other.Value("resultsDigest").Should().NotBe(sequential.Value("resultsDigest"), "engine c returns another v and no allow");
    }

    // The product accepts inputs nested up to 512 levels; JsonDocument's default of 64 must not fail the step afterwards.
    [TestMethod]
    public void EvalMany_InputAndResultDeeperThanSixtyFourLevels_DigestsAndComparesWithoutFailingTheStep()
    {
        var run = Begin();
        Step(run, "engine.build", V1);
        var deep = new string('[', 200) + "true" + new string(']', 200);

        var plain = Step(run, "engine.evalMany", $"query: input\ninputs: [{deep}]\niterations: 2");
        var compared = Step(run, "engine.evalMany", $"query: input\ninputs: [{deep}]\nexpect: [{deep}]\niterations: 2");

        plain.Value("ok").Should().Be(2L);
        plain.Value("errors").Should().Be(0L);
        plain.Value("resultsDigest").Should().BeOfType<string>().Which.Should().MatchRegex("^[0-9a-f]{64}$");
        compared.Value("mismatches").Should().Be(0L);
        compared.Value("resultsDigest").Should().Be(plain.Value("resultsDigest"));
    }

    [TestMethod]
    [DataRow("query: data.p.v\niterations: 0", "'iterations' must be at least 1")]
    [DataRow("query: data.p.v\ncancelRatio: 1.5", "'cancelRatio'")]
    [DataRow("query: data.p.v\nswapTo: default\nexpect: [r1]", "expected 2 with swapTo")]
    [DataRow("query: data.p.v\ninputs: [{}, {}, {}]\nexpect: [r1, r1]", "expected 1 or one per input")]
    [DataRow("query: data.p.v\nswapTo: missing", "no engine named 'missing'")]
    [DataRow("query: 'data.p.v ='", "does not prepare")]
    public void HarnessErrors_FailTheStep(string yaml, string message)
    {
        var run = Begin();
        Step(run, "engine.build", V1);

        var act = () => Step(run, "engine.evalMany", yaml);

        act.Should().Throw<ActionException>().Which.Message.Should().Contain(message);
    }

    private static AcceptanceRun Begin()
    {
        var run = FakeActionRequest.NewRun();
        run.Begin(CaseKey.From(FakeActionRequest.For("case.begin", string.Empty, run)));
        return run;
    }

    private static OrderedMap Step(AcceptanceRun run, string action, string yaml, CancellationToken cancellation = default)
    {
        var request = FakeActionRequest.For(action, yaml, run, cancellation: cancellation);
        return (OrderedMap)(action switch
        {
            "engine.build" => OpaNetActions.EngineBuild(request),
            "engine.evalMany" => OpaNetActions.EngineEvalMany(request),
            "case.end" => OpaNetActions.CaseEnd(request),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
        })!;
    }
}
