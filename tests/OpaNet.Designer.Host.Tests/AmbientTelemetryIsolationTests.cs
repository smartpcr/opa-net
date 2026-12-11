// -----------------------------------------------------------------------
// <copyright file="AmbientTelemetryIsolationTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Designer.Host.Tests;

using System.Net;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.Designer;
using OpaNet.TestFixtures;
using OpaNet.TestFixtures.Designer;

/// <summary>
/// Stage 1.1: the gate runner's ambient <c>OTEL_EXPORTER_OTLP_*</c> variables reach an in-process designer host unless
/// <see cref="AmbientOtlpEnvironment.Clear"/> removes them, which <see cref="AmbientTelemetryIsolation"/> does at load.
/// </summary>
[TestClass]
public sealed class AmbientTelemetryIsolationTests
{
    private const string BaseVariable = "OTEL_EXPORTER_OTLP_ENDPOINT";

    // Lower case: configuration keys are case-insensitive, so the host would read it as OTEL_EXPORTER_OTLP_TRACES_ENDPOINT.
    private const string TracesVariable = "otel_exporter_otlp_traces_endpoint";

    private const string ServiceNameVariable = "OTEL_SERVICE_NAME";

    [TestCleanup]
    public void RemoveTestVariables()
    {
        AmbientOtlpEnvironment.Clear();
        Environment.SetEnvironmentVariable(ServiceNameVariable, null);
    }

    [TestMethod]
    public async Task AmbientOtlpVariable_ReachesTheInProcessHost_WhenNotCleared()
    {
        Environment.SetEnvironmentVariable(BaseVariable, "http://127.0.0.1:9");
        await using var factory = new DesignerHostFactory();

        var configuration = factory.Services.GetRequiredService<IConfiguration>();

        configuration[BaseVariable].Should().Be("http://127.0.0.1:9");
        HostTelemetry.ExportedSignals(configuration).Should().Be((true, true));
    }

    [TestMethod]
    public async Task Clear_KeepsTheRunnersSchemeLessOtlpVariables_OutOfTheInProcessHost()
    {
        Environment.SetEnvironmentVariable(BaseVariable, "localhost:4317");
        Environment.SetEnvironmentVariable(TracesVariable, "localhost:4318");
        Environment.SetEnvironmentVariable(ServiceNameVariable, "gate-runner");

        var removed = AmbientOtlpEnvironment.Clear();

        removed.Should().HaveCount(2).And.Contain(BaseVariable);
        Environment.GetEnvironmentVariable(BaseVariable).Should().BeNull();
        Environment.GetEnvironmentVariable(TracesVariable).Should().BeNull();
        Environment.GetEnvironmentVariable(ServiceNameVariable).Should().Be("gate-runner");

        await using var factory = new DesignerHostFactory();
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/healthz");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var configuration = factory.Services.GetRequiredService<IConfiguration>();
        configuration[BaseVariable].Should().BeNull();
        HostTelemetry.ExportedSignals(configuration).Should().Be((false, false));
    }
}
