// -----------------------------------------------------------------------
// <copyright file="AmbientOtlpEnvironment.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.TestFixtures;

/// <summary>
/// The one implementation of the Stage 1.1 ambient-telemetry isolation (implementation-plan.md, Stage 1.1). The gate
/// runner exports <c>OTEL_EXPORTER_OTLP_*</c> for its own collector, possibly without a scheme (<c>localhost:4317</c>);
/// an in-process designer host reads those variables through its configuration and then adds an OTLP exporter or fails
/// to start. Test assemblies that build such a host call <see cref="Clear"/> from a module initializer.
/// </summary>
/// <remarks>
/// The removal is process-wide, so child processes started afterwards inherit it. A test that checks environment-driven
/// OTLP export from a spawned process must set the variable on <c>ProcessStartInfo.Environment</c> itself, pointing at
/// its own collector, instead of relying on whatever the runner exported. Other <c>OTEL_*</c> variables are kept.
/// </remarks>
public static class AmbientOtlpEnvironment
{
    /// <summary>The prefix, matched case-insensitively as configuration keys are, of every removed variable.</summary>
    public const string Prefix = "OTEL_EXPORTER_OTLP_";

    /// <summary>Removes every <see cref="Prefix"/> variable from the current process environment.</summary>
    /// <returns>The names of the removed variables, ordinally sorted.</returns>
    public static IReadOnlyList<string> Clear()
    {
        var removed = Environment.GetEnvironmentVariables().Keys
            .Cast<string>()
            .Where(name => name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal)
            .ToList();
        foreach (var name in removed)
        {
            Environment.SetEnvironmentVariable(name, null);
        }

        return removed;
    }
}
