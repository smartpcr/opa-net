// -----------------------------------------------------------------------
// <copyright file="FacadeTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Tests;

using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Runtime;

/// <summary>Stage 4.5 public facade: <c>RegoEngineBuilder -> RegoEngine -> PreparedQuery -> ResultSet</c> (S1, A18).</summary>
[TestClass]
public sealed class FacadeTests
{
    private const string AuthzPolicy = """
        package authz

        import rego.v2

        allow if input.user.admin or not (input.user.suspended or input.user.locked)
        """;

    [TestMethod]
    [DataRow("""{"user":{"admin":true}}""", true, false)]
    [DataRow("""{"user":{"admin":false}}""", true, false)]
    [DataRow("""{"user":{"admin":false,"suspended":true}}""", false, true)]
    [DataRow("""{"user":{"locked":true}}""", false, true)]
    [DataRow("{}", true, false)]
    public async Task S1_BriefSample_DecidesAsV2(string input, bool allowed, bool undefined)
    {
        var engine = new RegoEngineBuilder().AddModule("authz.rego", AuthzPolicy).Build();
        var query = engine.Prepare("data.authz.allow");
        using var document = JsonDocument.Parse(input);

        var result = await query.EvaluateAsync(document);

        result.Allowed.Should().Be(allowed);
        result.IsUndefined.Should().Be(undefined);
    }

    [TestMethod]
    public void Build_Defaults_AreV2AndResolvedSupportedProfile()
    {
        var engine = new RegoEngineBuilder().AddModule("authz.rego", AuthzPolicy).Build();

        engine.DefaultRegoVersion.Should().Be(RegoVersion.V2);
        engine.Capabilities.Should().NotBeSameAs(Capabilities.Supported);
        engine.Capabilities.Should().Be(Capabilities.CreateSupported(DefaultBuiltins.Registry.Names));
    }

    [TestMethod]
    public void Build_UnsafeVar_ThrowsCompileExceptionWithOpaDiagnostic()
    {
        var builder = new RegoEngineBuilder().AddModule("x.rego", "package x\np if { x > 1 }\n");

        var error = builder.Invoking(b => b.Build()).Should().Throw<RegoCompileException>().Which;

        error.Errors.Should().ContainSingle();
        error.Errors[0].Code.Should().Be("rego_unsafe_var_error");
        error.Errors[0].Message.Should().Be("var x is unsafe");
        error.Errors[0].Location!.Row.Should().Be(2);
    }

    [TestMethod]
    public void Build_ExplicitFullCapabilities_ThrowsConfigurationExceptionListingGaps()
    {
        var builder = new RegoEngineBuilder().WithCapabilities(Capabilities.Opa_1_23_0).AddModule("authz.rego", AuthzPolicy);

        var error = builder.Invoking(b => b.Build()).Should().Throw<RegoConfigurationException>().Which;

        error.Code.Should().Be("opanet_missing_builtins");
        error.MissingBuiltins.Should().BeInAscendingOrder(StringComparer.Ordinal);
        error.MissingBuiltins.Should().Contain("crypto.sha256").And.NotContain("count");
    }

    [TestMethod]
    public void WithRegoVersion_V0_ThrowsArgumentOutOfRange()
    {
        var builder = new RegoEngineBuilder();

        builder.Invoking(b => b.WithRegoVersion((RegoVersion)0))
            .Should().Throw<ArgumentOutOfRangeException>().WithMessage("*opanet_invalid_rego_version*");
    }

    [TestMethod]
    public void ConfigureBuiltins_RemovedBuiltin_LeavesSupportedProfile()
    {
        var builder = new RegoEngineBuilder()
            .ConfigureBuiltins(b => b.Remove("count"))
            .AddModule("p.rego", "package p\n\nn := count(input.xs)\n");

        var error = builder.Invoking(b => b.Build()).Should().Throw<RegoCompileException>().Which;

        error.Errors.Should().Contain(e => e.Code == "rego_type_error" && e.Message.Contains("count"));
    }

    [TestMethod]
    public async Task AddData_MountsAtPath_AndRegoValueInputOverloadEvaluates()
    {
        using var roles = JsonDocument.Parse("""{"alice":["admin"]}""");
        var engine = new RegoEngineBuilder()
            .AddData(roles, "org/roles")
            .AddModule("p.rego", "package p\n\nadmin if \"admin\" in data.org.roles[input.user]\n")
            .Build();

        var result = await engine.Prepare("data.p.admin").EvaluateAsync(RegoJson.Parse("""{"user":"alice"}"""));

        result.Allowed.Should().BeTrue();
    }

    [TestMethod]
    public async Task JsonDocumentOverloads_LoneSurrogateEscape_ThrowJsonException()
    {
        using var document = JsonDocument.Parse("{\"a\": \"\\ud800\", \"\\udc00\": 1}");
        var query = new RegoEngineBuilder().AddModule("authz.rego", AuthzPolicy).Build().Prepare("data.authz.allow");

        new RegoEngineBuilder().Invoking(b => b.AddData(document)).Should().Throw<JsonException>();
        await query.Invoking(q => q.EvaluateAsync(document)).Should().ThrowAsync<JsonException>();
    }

    [TestMethod]
    public async Task EvaluateAsync_Cancelled_ThrowsEvalCancelError()
    {
        var query = new RegoEngineBuilder().AddModule("authz.rego", AuthzPolicy).Build().Prepare("data.authz.allow");
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var act = () => query.EvaluateAsync((RegoValue?)null, cancellationToken: cts.Token);

        (await act.Should().ThrowAsync<RegoEvalException>()).Which.Code.Should().Be("eval_cancel_error");
    }

    [TestMethod]
    public void Prepare_UnsafeVar_ReportsLocationRelativeToQueryText()
    {
        var engine = new RegoEngineBuilder().AddModule("authz.rego", AuthzPolicy).Build();

        var error = engine.Invoking(e => e.Prepare("x > 1")).Should().Throw<RegoCompileException>().Which;

        var diagnostic = error.Errors.Should().ContainSingle().Which;
        diagnostic.Code.Should().Be("rego_unsafe_var_error");
        diagnostic.Location.Should().BeEquivalentTo(new { File = "query", Row = 1, Col = 1, Offset = 0 });
        diagnostic.ToString().Should().Be("query:1: rego_unsafe_var_error: var x is unsafe");
    }

    [TestMethod]
    public void Prepare_ErrorOnLaterLine_KeepsCallerRowColumnAndOffset()
    {
        var engine = new RegoEngineBuilder().AddModule("authz.rego", AuthzPolicy).Build();

        var error = engine.Invoking(e => e.Prepare("true\n  y > 2")).Should().Throw<RegoCompileException>().Which;

        error.Errors.Should().ContainSingle().Which.Location.Should()
            .BeEquivalentTo(new { Row = 2, Col = 3, Offset = 7, Text = "y > 2" });
    }

    [TestMethod]
    public async Task Prepare_EvalErrorLocation_IsRelativeToQueryText()
    {
        var query = new RegoEngineBuilder().AddModule("authz.rego", AuthzPolicy).Build()
            .Prepare("x := json.unmarshal(input.text)");

        var act = () => query.EvaluateAsync(RegoJson.Parse("""{"text":"{"}"""), new EvalOptions { StrictBuiltinErrors = true });

        var error = (await act.Should().ThrowAsync<RegoEvalException>()).Which;
        error.Location.Should().BeEquivalentTo(new { File = "query", Row = 1 });
        error.Location!.Offset.Should().BeLessThan("x := json.unmarshal(input.text)".Length);
    }

    [TestMethod]
    public void AddSchema_InputSchema_RejectsRefsTheSchemaRulesOut()
    {
        using var schema = JsonDocument.Parse("""{"type":"object","properties":{"user":{"type":"string"}}}""");
        const string Policy = "package p\n\nadmin if input.user.admin\n";

        new RegoEngineBuilder().AddModule("p.rego", Policy).Invoking(b => b.Build()).Should().NotThrow();
        var error = new RegoEngineBuilder().AddSchema("input", schema).AddModule("p.rego", Policy)
            .Invoking(b => b.Build()).Should().Throw<RegoCompileException>().Which;

        error.Errors.Should().Contain(e => e.Code == "rego_type_error" && e.Location!.Row == 3);
    }

    [TestMethod]
    public void AddSchema_InvalidSchema_SurfacesAsCompileException()
    {
        using var schema = JsonDocument.Parse("""{"type":12}""");
        var builder = new RegoEngineBuilder().AddSchema("input", schema).AddModule("authz.rego", AuthzPolicy);

        var error = builder.Invoking(b => b.Build()).Should().Throw<RegoCompileException>().Which;

        error.Errors.Should().ContainSingle().Which.Code.Should().Be("rego_type_error");
    }

    [TestMethod]
    public async Task A18_Telemetry_EmitsContractedSpansAndMetrics()
    {
        var activities = new List<Activity>();
        var measurements = new List<(string Instrument, double Value, Dictionary<string, object?> Tags)>();
        using var activityListener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == RegoTelemetry.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = a => activities.Add(a),
        };
        ActivitySource.AddActivityListener(activityListener);
        using var meterListener = Listen(measurements);

        var engine = new RegoEngineBuilder().AddModule("authz.rego", AuthzPolicy).Build();
        using var input = JsonDocument.Parse("""{"user":{"admin":true}}""");
        await engine.Prepare("data.authz.allow").EvaluateAsync(input);

        activities.Select(a => a.OperationName).Should().Equal("rego.compile", "rego.eval");
        var compile = measurements.Where(m => m.Instrument == "opanet.compile.duration").Should().ContainSingle().Which;
        compile.Tags.Should().Contain("outcome", "ok").And.Contain("rego_version", "2");
        measurements.Where(m => m.Instrument == "opanet.eval.duration").Should().ContainSingle()
            .Which.Tags.Should().Contain("outcome", "ok");
    }

    [TestMethod]
    public async Task A18_BuiltinError_CountedAndSurfacedUnchanged()
    {
        var measurements = new List<(string Instrument, double Value, Dictionary<string, object?> Tags)>();
        var query = new RegoEngineBuilder()
            .AddModule("p.rego", "package p\n\nv := json.unmarshal(input.text)\n")
            .Build()
            .Prepare("data.p.v");
        using var meterListener = Listen(measurements);

        var act = () => query.EvaluateAsync(RegoJson.Parse("""{"text":"{"}"""), new EvalOptions { StrictBuiltinErrors = true });

        (await act.Should().ThrowAsync<RegoEvalException>()).Which.Code.Should().Be("eval_builtin_error");
        measurements.Where(m => m.Instrument == "opanet.builtin.errors").Should().ContainSingle()
            .Which.Tags.Should().Contain("builtin", "json.unmarshal");
        measurements.Where(m => m.Instrument == "opanet.eval.duration").Should().ContainSingle()
            .Which.Tags.Should().Contain("outcome", "error");
    }

    private static MeterListener Listen(List<(string Instrument, double Value, Dictionary<string, object?> Tags)> sink)
    {
        var listener = new MeterListener
        {
            InstrumentPublished = (instrument, l) =>
            {
                if (instrument.Meter.Name == RegoTelemetry.MeterName)
                {
                    l.EnableMeasurementEvents(instrument);
                }
            },
        };
        void Record(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            var copy = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var tag in tags)
            {
                copy[tag.Key] = tag.Value;
            }

            sink.Add((instrument.Name, value, copy));
        }

        listener.SetMeasurementEventCallback<double>((i, v, t, _) => Record(i, v, t));
        listener.SetMeasurementEventCallback<long>((i, v, t, _) => Record(i, v, t));
        listener.Start();
        return listener;
    }
}
