// -----------------------------------------------------------------------
// <copyright file="public-facade-apiSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.runtime_and_facade;

using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using FluentAssertions;
using OpaNet.Rego;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Runtime;
using Reqnroll;

/// <summary>
/// Step definitions for <c>public-facade-api.feature</c> (Stage 4.5). Every scenario drives only the public facade
/// (<see cref="RegoEngineBuilder"/>, <see cref="RegoEngine"/>, <see cref="PreparedQuery"/>, <see cref="ResultSet"/>).
/// Telemetry is correlated to a test-owned parent trace so emissions from anything else in the process never count.
/// </summary>
[Binding]
public sealed class PublicFacadeApiSteps : IDisposable
{
    private static readonly ActivitySource ScenarioSource = new("Forge.E2E.PublicFacadeApi");

    private readonly List<(string Module, string Text)> modules = [];
    private readonly List<Activity> stoppedActivities = [];
    private readonly List<(string Instrument, ActivityTraceId? TraceId, Dictionary<string, object?> Tags)> measurements = [];
    private readonly object sync = new();

    private Capabilities? capabilities;
    private RegoEngine? engine;
    private Exception? buildError;
    private ResultSet? result;
    private ActivityListener? activityListener;
    private MeterListener? meterListener;
    private ActivityTraceId? evalTraceId;

    /// <inheritdoc/>
    public void Dispose()
    {
        this.meterListener?.Dispose();
        this.activityListener?.Dispose();
    }

    [Given(@"^the facade module ""([^""]+)"":$")]
    public void GivenTheFacadeModule(string name, string text) => this.modules.Add((name, text));

    [Given(@"^the facade builder is configured WithCapabilities\(Capabilities\.Opa_1_23_0\)$")]
    public void GivenFullCapabilities() => this.capabilities = Capabilities.Opa_1_23_0;

    [Given(@"^the facade engine is built$")]
    [When(@"^the facade engine is built$")]
    public void WhenTheFacadeEngineIsBuilt()
    {
        try
        {
            this.engine = this.NewBuilder(this.capabilities).Build();
            this.buildError = null;
        }
        catch (Exception ex)
        {
            this.engine = null;
            this.buildError = ex;
        }
    }

    [Given(@"^an ActivityListener and a MeterListener are attached to ""([^""]+)""$")]
    public void GivenListenersAttached(string sourceName)
    {
        sourceName.Should().Be(RegoTelemetry.ActivitySourceName).And.Be(RegoTelemetry.MeterName);

        this.activityListener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == sourceName || s.Name == ScenarioSource.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = a =>
            {
                if (a.Source.Name == sourceName)
                {
                    lock (this.sync)
                    {
                        this.stoppedActivities.Add(a);
                    }
                }
            },
        };
        ActivitySource.AddActivityListener(this.activityListener);

        this.meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, l) =>
            {
                if (instrument.Meter.Name == sourceName)
                {
                    l.EnableMeasurementEvents(instrument);
                }
            },
        };
        this.meterListener.SetMeasurementEventCallback<double>((i, _, t, _) => this.Record(i, t));
        this.meterListener.SetMeasurementEventCallback<long>((i, _, t, _) => this.Record(i, t));
        this.meterListener.Start();
    }

    [When(@"^""([^""]+)"" is evaluated through the facade with input '([^']*)'$")]
    public async Task WhenEvaluated(string query, string input)
    {
        var prepared = this.RequireEngine().Prepare(query);
        using var document = JsonDocument.Parse(input);

        // A test-owned parent span: the rego.eval span and the measurement recorded inside it inherit its trace id.
        using (var parent = ScenarioSource.StartActivity("facade-e2e-eval"))
        {
            this.evalTraceId = parent?.TraceId;
            this.result = await prepared.EvaluateAsync(document);
        }
    }

    [Then(@"^the facade ResultSet\.Allowed is (true|false)$")]
    public void ThenAllowed(bool expected) => this.RequireResult().Allowed.Should().Be(expected);

    [Then(@"^the facade ResultSet is not undefined$")]
    public void ThenNotUndefined()
    {
        var set = this.RequireResult();
        set.IsUndefined.Should().BeFalse();
        set.Results.Should().ContainSingle().Which.Expressions.Should().ContainSingle()
            .Which.Value.Should().Be(RegoBoolean.True);
    }

    [Then(@"^evaluating ""([^""]+)"" with input '([^']*)' through the facade is undefined and not allowed$")]
    public async Task ThenOtherInputUndefined(string query, string input)
    {
        using var document = JsonDocument.Parse(input);
        var set = await this.RequireEngine().Prepare(query).EvaluateAsync(document);

        set.IsUndefined.Should().BeTrue();
        set.Allowed.Should().BeFalse();
    }

    [Then(@"^a RegoCompileException is thrown$")]
    public void ThenCompileException()
    {
        this.engine.Should().BeNull("Build() must not return an engine for a module that fails to compile");
        this.buildError.Should().BeOfType<RegoCompileException>();
    }

    [Then(@"^the compile exception carries exactly one error$")]
    public void ThenExactlyOneError() =>
        this.buildError.Should().BeOfType<RegoCompileException>().Which.Errors.Should().ContainSingle();

    [Then(@"^that error has code ""([^""]+)"" and message ""([^""]+)""$")]
    public void ThenErrorCodeAndMessage(string code, string message)
    {
        var error = this.buildError.Should().BeOfType<RegoCompileException>().Which;
        var diagnostic = error.Errors.Should().ContainSingle().Which;
        diagnostic.Code.Should().Be(code);
        diagnostic.Message.Should().Be(message);
        error.Code.Should().Be(code);
    }

    [Then(@"^a RegoConfigurationException is thrown with code ""([^""]+)""$")]
    public void ThenConfigurationException(string code)
    {
        this.engine.Should().BeNull("Build() must fail fast instead of returning an engine");
        this.buildError.Should().BeOfType<RegoConfigurationException>().Which.Code.Should().Be(code);
    }

    [Then(@"^the exception lists exactly the OPA 1\.23\.0 builtins the default registry does not implement$")]
    public void ThenListsMissingBuiltins()
    {
        var error = this.buildError.Should().BeOfType<RegoConfigurationException>().Which;

        // Oracle from the public surface only: the default-built engine resolves Capabilities.Supported to exactly
        // the OPA 1.23.0 builtins its registry implements, so the gap is the full profile minus that set.
        var implemented = this.NewBuilder(null).Build().Capabilities.Builtins
            .Select(b => b.Name)
            .ToHashSet(StringComparer.Ordinal);
        var expected = Capabilities.Opa_1_23_0.Builtins
            .Select(b => b.Name)
            .Where(n => !implemented.Contains(n))
            .Order(StringComparer.Ordinal)
            .ToList();

        expected.Should().NotBeEmpty("the scenario requires the full OPA 1.23.0 profile to name unimplemented builtins");
        error.MissingBuiltins.Should().Equal(expected);
        foreach (var name in expected)
        {
            error.Message.Should().Contain(name);
        }
    }

    [Then(@"^the same module builds with the default capabilities$")]
    public async Task ThenDefaultCapabilitiesBuild()
    {
        var error = this.buildError.Should().BeOfType<RegoConfigurationException>().Which;
        var built = this.NewBuilder(null).Build();

        var resolved = built.Capabilities.Builtins
            .Select(b => b.Name)
            .ToHashSet(StringComparer.Ordinal);
        var full = Capabilities.Opa_1_23_0.Builtins
            .Select(b => b.Name)
            .ToHashSet(StringComparer.Ordinal);

        // The default profile must exclude every builtin the full profile was rejected for.
        resolved.Should().NotIntersectWith(error.MissingBuiltins);

        // ...and must be a strict subset of OPA 1.23.0: nothing invented, and not the full (rejected) profile.
        resolved.IsProperSubsetOf(full).Should().BeTrue(
            "the default profile must resolve to the implemented strict subset of Capabilities.Opa_1_23_0");

        // The module built with the default profile is usable end to end.
        using var document = JsonDocument.Parse("""{"user":{"admin":true}}""");
        var set = await built.Prepare("data.authz.allow").EvaluateAsync(document);
        set.Allowed.Should().BeTrue();
    }

    [Then(@"^exactly one ""([^""]+)"" activity is observed for the evaluation$")]
    public void ThenOneActivity(string operationName)
    {
        var traceId = this.RequireTraceId();
        List<Activity> observed;
        lock (this.sync)
        {
            observed = this.stoppedActivities.Where(a => a.TraceId == traceId).ToList();
        }

        operationName.Should().Be(RegoTelemetry.EvalActivityName);
        var activity = observed.Should().ContainSingle().Which;
        activity.OperationName.Should().Be(operationName);
        activity.GetTagItem(RegoTelemetry.OutcomeTag).Should().Be("ok");
        activity.Status.Should().NotBe(ActivityStatusCode.Error);
    }

    [Then(@"^exactly one ""([^""]+)"" measurement tagged ""([^""]+)"" = ""([^""]+)"" is observed for the evaluation$")]
    public void ThenOneMeasurement(string instrument, string tag, string value)
    {
        var traceId = this.RequireTraceId();
        List<Dictionary<string, object?>> observed;
        lock (this.sync)
        {
            observed = this.measurements
                .Where(m => m.TraceId == traceId && m.Instrument == instrument)
                .Select(m => m.Tags)
                .ToList();
        }

        instrument.Should().Be(RegoTelemetry.EvalDurationInstrument);
        observed.Should().ContainSingle().Which.Should().Contain(tag, value);
    }

    private RegoEngineBuilder NewBuilder(Capabilities? profile)
    {
        var builder = new RegoEngineBuilder();
        if (profile is not null)
        {
            builder.WithCapabilities(profile);
        }

        foreach (var (name, text) in this.modules)
        {
            builder.AddModule(name, text);
        }

        return builder;
    }

    private void Record(Instrument instrument, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        var copy = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var tag in tags)
        {
            copy[tag.Key] = tag.Value;
        }

        // Recorded inside the rego.eval span, so Activity.Current ties the measurement to its evaluation.
        var traceId = Activity.Current?.TraceId;
        lock (this.sync)
        {
            this.measurements.Add((instrument.Name, traceId, copy));
        }
    }

    private RegoEngine RequireEngine()
    {
        this.buildError.Should().BeNull("the facade engine must build before it can be evaluated");
        return this.engine ?? throw new InvalidOperationException("The facade engine has not been built.");
    }

    private ResultSet RequireResult() =>
        this.result ?? throw new InvalidOperationException("No facade evaluation has run.");

    private ActivityTraceId RequireTraceId() =>
        this.evalTraceId ?? throw new InvalidOperationException("The evaluation did not run under a sampled parent span; attach the listeners first.");
}
