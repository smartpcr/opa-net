// -----------------------------------------------------------------------
// <copyright file="AmbientTelemetryIsolation.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Designer.Host.Tests;

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 1.1 hook: runs <see cref="AmbientOtlpEnvironment.Clear"/> before any in-process designer host is built, so the
/// gate runner's <c>OTEL_EXPORTER_OTLP_*</c> variables cannot reach it. Tests that exercise export set
/// <c>Telemetry:OtlpEndpoint</c> explicitly; see <see cref="AmbientOtlpEnvironment"/> for the effect on child processes.
/// </summary>
internal static class AmbientTelemetryIsolation
{
    [ModuleInitializer]
    [SuppressMessage("Usage", "CA2255:The 'ModuleInitializer' attribute should not be used in libraries", Justification = "Test assembly; must run before any host is built, whatever the test framework hooks.")]
    internal static void ClearAmbientOtlpEnvironment() => AmbientOtlpEnvironment.Clear();
}
