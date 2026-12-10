// -----------------------------------------------------------------------
// <copyright file="TelemetryDriverTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Diagnostics;
using System.Diagnostics.Metrics;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Hosting;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Trace;

/// <summary>
/// Stage 5.5: <c>telemetry.listen</c> and <c>telemetry.collect</c> through their handlers against the product's
/// <c>OpaNet.Rego</c> sources: per-case filtering by trace id (AD-12, R-13) while two cases evaluate concurrently,
/// listener disposal at <c>case.end</c>, and the OTLP/HTTP receiver fed by a real OpenTelemetry exporter.
/// </summary>
[TestClass]
public sealed class TelemetryDriverTests
{
    private const string Module = "modules:\n  p.rego: \"package p\\nv := input.n\\n\"";

    [TestMethod]
    public async Task Collect_TwoCasesEvaluatingConcurrently_EachSeesOnlyTheTracesItStarted()
    {
        var run = FakeActionRequest.NewRun();
        var a = Begin(run, "a");
        var b = Begin(run, "b");

        await Task.WhenAll(Enumerable.Range(0, 2).Select(i => Task.Run(() =>
        {
            var name = i == 0 ? "a" : "b";
            Step(run, name, "telemetry.listen", string.Empty);
            Step(run, name, "engine.build", Module);
            Step(run, name, "engine.eval", $"query: data.p.v\ninput: {{ n: {i} }}\nrepeat: 3");
        })));

        foreach (var (owner, other, name) in new[] { (a, b, "a"), (b, a, "b") })
        {
            var all = Step(run, name, "telemetry.collect", string.Empty);
            var evals = Step(run, name, "telemetry.collect", "span: rego.eval\ninstrument: opanet.eval.duration");
            var spans = Maps(all.Value("spans"));
            var ownIds = owner.TraceIds.Select(t => t.ToHexString()).ToList();
            var otherIds = other.TraceIds.Select(t => t.ToHexString()).ToList();

            ownIds.Should().HaveCount(2, "engine.build and engine.eval each start one trace");
            spans.Should().NotBeEmpty();
            spans.Select(s => (string)s.Value("traceId")!).Should().OnlyContain(id => ownIds.Contains(id) && !otherIds.Contains(id));
            spans.Select(s => (string)s.Value("name")!).Should().Contain("rego.compile");
            evals.Value("spanCount").Should().Be(3L);
            evals.Value("measurementCount").Should().Be(3L);
            Maps(evals.Value("measurements")).Select(m => (string)m.Value("traceId")!).Should().OnlyContain(id => ownIds.Contains(id));
            Maps(evals.Value("measurements")).Select(m => ((OrderedMap)m.Value("tags")!).Value("outcome")).Should().AllBeEquivalentTo("ok");
        }

        Step(run, "a", "case.end", string.Empty);
        Step(run, "b", "case.end", string.Empty);
    }

    [TestMethod]
    public void Collect_BuiltinErrorsOnAReusedEvaluationWorker_EachCaseSeesOnlyItsOwn()
    {
        var run = FakeActionRequest.NewRun();
        var cases = new[] { ("a", "json.unmarshal", "json.unmarshal(\\\"{\\\")"), ("b", "to_number", "to_number(\\\"x\\\")") };
        var contexts = cases.ToDictionary(c => c.Item1, c => Begin(run, c.Item1));

        // One case after the other: the second evaluation runs on the stack worker the first one parked.
        foreach (var (name, _, call) in cases)
        {
            Step(run, name, "telemetry.listen", string.Empty);
            Step(run, name, "engine.build", $"modules:\n  p.rego: \"package p\\nv := {call}\\n\"");
            Step(run, name, "engine.eval", "query: data.p.v");
        }

        foreach (var (name, builtin, _) in cases)
        {
            var errors = Step(run, name, "telemetry.collect", "instrument: opanet.builtin.errors");
            var measurements = Maps(errors.Value("measurements"));
            var ownIds = contexts[name].TraceIds.Select(t => t.ToHexString()).ToList();

            errors.Value("measurementCount").Should().Be(1L, $"case {name} failed {builtin} once");
            ((OrderedMap)measurements[0].Value("tags")!).Value("builtin").Should().Be(builtin);
            ownIds.Should().Contain((string)measurements[0].Value("traceId")!);
        }

        Step(run, "a", "case.end", string.Empty);
        Step(run, "b", "case.end", string.Empty);
    }

    [TestMethod]
    public void CaseEnd_DisposesTheListener_WhichThenRecordsNothing()
    {
        var run = FakeActionRequest.NewRun();
        var context = Begin(run, "a");
        Step(run, "a", "telemetry.listen", "name: t");
        var entry = TelemetryDriver.EntryOf(context, "t")!;

        Step(run, "a", "case.end", string.Empty);
        using var source = new ActivitySource(LeftBehindProbe.ActivitySourceName);
        using (context.StartTrace("after"))
        {
            source.StartActivity("rego.eval")?.Dispose();
        }

        entry.IsDisposed.Should().BeTrue();
        entry.Spans.Should().BeEmpty();
    }

    [TestMethod]
    public void Listen_OtlpHttp_ARealEvaluationExportsExactlyOnePostWithItsSpan()
    {
        var run = FakeActionRequest.NewRun();
        var context = Begin(run, "a");
        var endpoint = (string)Step(run, "a", "telemetry.listen", "name: collector\notlp: http").Value("endpoint")!;
        endpoint.Should().StartWith("http://127.0.0.1:");
        Step(run, "a", "engine.build", Module);
        var buildTrace = context.TraceIds.Single();

        // Explicit endpoint and protocol: the gate runner's ambient OTEL_EXPORTER_OTLP_* variables must not apply.
        var options = new OtlpExporterOptions { Endpoint = new Uri(endpoint + TelemetryDriver.TracesPath), Protocol = OtlpExportProtocol.HttpProtobuf };
        using (var provider = Sdk.CreateTracerProviderBuilder()
            .AddSource(LeftBehindProbe.ActivitySourceName)
            .AddProcessor(new CaseOnly(context, new SimpleActivityExportProcessor(new OtlpTraceExporter(options))))
            .Build()!)
        {
            Step(run, "a", "engine.eval", "query: data.p.v\ninput: { n: 7 }").Value("value").Should().Be(7L);
            provider.ForceFlush().Should().BeTrue();
        }

        var collected = Step(run, "a", "telemetry.collect", "name: collector");
        var journal = TelemetryDriver.EntryOf(context, "collector")!.Otlp!.Requests;
        journal.Should().ContainSingle();
        journal[0].Method.Should().Be("POST");
        journal[0].Path.Should().Be(TelemetryDriver.TracesPath);
        journal[0].Matched.Should().BeTrue();
        journal[0].Body.Should().NotBeEmpty();
        collected.Value("requests").Should().Be(1L);
        var span = Maps(collected.Value("spans")).Should().ContainSingle().Subject;
        span.Value("name").Should().Be("rego.eval");
        span.Value("traceId").Should().Be(context.TraceIds.Single(t => t != buildTrace).ToHexString());
        // The wrapping processor hides the provider's resource from the exporter, which then sends the SDK default.
        ((string)span.Value("resource")!).Should().Contain("service.name=unknown_service");
        ((OrderedMap)span.Value("tags")!).Value("outcome").Should().Be("ok");

        var fixture = TelemetryDriver.EntryOf(context, "collector")!;
        Step(run, "a", "case.end", string.Empty);
        fixture.IsDisposed.Should().BeTrue();
    }

    [TestMethod]
    public void Collect_HostRequestWithCallerTraceparent_KeepsTheHostSpanAndMeasurementInTheAdoptedTrace()
    {
        const string traceparent = "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01";
        var run = FakeActionRequest.NewRun();
        var a = Begin(run, "a");
        Begin(run, "b");
        Step(run, "a", "telemetry.listen", "name: hostTel");
        Step(run, "b", "telemetry.listen", "name: hostTel");
        using var source = new ActivitySource(LeftBehindProbe.ActivitySourceName);
        using var meter = new Meter(LeftBehindProbe.ActivitySourceName);
        var duration = meter.CreateHistogram<double>("opanet.eval.duration");

        // What SDK-019's host.request does: the host continues the caller's trace, which the case never started.
        using (a.TraceRequest("host.request", traceparent))
        {
            using var server = new Activity("host.request.in").SetParentId(traceparent).Start();
            using (source.StartActivity("rego.eval"))
            {
                duration.Record(1.5);
            }
        }

        var own = Step(run, "a", "telemetry.collect", "name: hostTel\nspan: rego.eval\ninstrument: opanet.eval.duration");
        var other = Step(run, "b", "telemetry.collect", "name: hostTel\nspan: rego.eval\ninstrument: opanet.eval.duration");

        a.TraceIds.Select(t => t.ToHexString()).Should().Equal("4bf92f3577b34da6a3ce929d0e0e4736");
        own.Value("spanCount").Should().Be(1L);
        Maps(own.Value("spans"))[0].Value("traceId").Should().Be("4bf92f3577b34da6a3ce929d0e0e4736");
        own.Value("measurementCount").Should().Be(1L);
        Maps(own.Value("measurements"))[0].Value("traceId").Should().Be("4bf92f3577b34da6a3ce929d0e0e4736");
        other.Value("spanCount").Should().Be(0L, "case b did not adopt the caller's trace");
        other.Value("measurementCount").Should().Be(0L);

        Step(run, "a", "case.end", string.Empty);
        Step(run, "b", "case.end", string.Empty);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("not-a-traceparent")]
    [DataRow("00-00000000000000000000000000000000-00f067aa0ba902b7-01")]
    public void TraceRequest_WithoutAValidTraceparent_StartsTheCasesOwnTrace(string? traceparent)
    {
        var run = FakeActionRequest.NewRun();
        var context = Begin(run, "a");

        using (context.TraceRequest("host.request", traceparent))
        {
            Activity.Current.Should().NotBeNull();
            context.TraceIds.Should().Equal(Activity.Current!.TraceId);
        }

        Step(run, "a", "case.end", string.Empty);
    }

    [TestMethod]
    [DataRow("telemetry.listen", "otlp: grpc", "grpc is not supported")]
    [DataRow("telemetry.listen", "name: t", "already running")]
    [DataRow("telemetry.listen", "name: u\nsources: []", "at least one")]
    [DataRow("telemetry.collect", "name: nope", "no telemetry listener named 'nope'")]
    public void HarnessErrors_FailTheStep(string action, string yaml, string message)
    {
        var run = FakeActionRequest.NewRun();
        Begin(run, "a");
        Step(run, "a", "telemetry.listen", "name: t");

        var act = () => Step(run, "a", action, yaml);

        act.Should().Throw<ActionException>().Which.Message.Should().Contain(message);
        Step(run, "a", "case.end", string.Empty);
    }

    private static List<OrderedMap> Maps(object? list) => ((List<object?>)list!).Cast<OrderedMap>().ToList();

    private static AcceptanceCase Begin(AcceptanceRun run, string name) =>
        run.Begin(CaseKey.From(FakeActionRequest.For("case.begin", string.Empty, run, name)));

    private static OrderedMap Step(AcceptanceRun run, string caseName, string action, string yaml)
    {
        var request = FakeActionRequest.For(action, yaml, run, caseName);
        return (OrderedMap)(action switch
        {
            "telemetry.listen" => OpaNetActions.TelemetryListen(request),
            "telemetry.collect" => OpaNetActions.TelemetryCollect(request),
            "engine.build" => OpaNetActions.EngineBuild(request),
            "engine.eval" => OpaNetActions.EngineEval(request),
            "case.end" => OpaNetActions.CaseEnd(request),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
        })!;
    }

    // The exporting process sees every OpaNet.Rego span; only this case's are exported, as AD-12 asks of a listener.
    private sealed class CaseOnly(AcceptanceCase owner, BaseProcessor<Activity> inner) : BaseProcessor<Activity>
    {
        public override void OnEnd(Activity data)
        {
            if (owner.StartedTrace(data.TraceId))
            {
                inner.OnEnd(data);
            }
        }

        protected override bool OnForceFlush(int timeoutMilliseconds) => inner.ForceFlush(timeoutMilliseconds);

        protected override bool OnShutdown(int timeoutMilliseconds) => inner.Shutdown(timeoutMilliseconds);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
