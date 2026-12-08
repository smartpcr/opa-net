// -----------------------------------------------------------------------
// <copyright file="AmbientTelemetryIsolation.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Designer.Host.Tests;

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

/// <summary>
/// Keeps the in-process designer host hermetic: a runner that exports <c>OTEL_EXPORTER_OTLP_*</c> for its own collector
/// (possibly without a scheme, such as <c>localhost:4317</c>) would otherwise make every <c>WebApplicationFactory</c> host
/// add an OTLP exporter, or fail to start. Tests that exercise export set <c>Telemetry:OtlpEndpoint</c> explicitly.
/// </summary>
internal static class AmbientTelemetryIsolation
{
    private const string Prefix = "OTEL_EXPORTER_OTLP_";

    [ModuleInitializer]
    [SuppressMessage("Usage", "CA2255:The 'ModuleInitializer' attribute should not be used in libraries", Justification = "Test assembly; must run before any host is built, whatever the test framework hooks.")]
    internal static void ClearAmbientOtlpEnvironment()
    {
        foreach (var name in Environment.GetEnvironmentVariables().Keys.Cast<object>().Select(key => (string)key).ToList())
        {
            if (name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
            {
                Environment.SetEnvironmentVariable(name, null);
            }
        }
    }
}
