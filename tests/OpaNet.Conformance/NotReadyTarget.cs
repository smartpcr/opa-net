// -----------------------------------------------------------------------
// <copyright file="NotReadyTarget.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

/// <summary>
/// The milestone M0 target: no engine exists yet, so every case is <c>Inconclusive("engine_not_ready")</c> and
/// the pass count is 0 without failing the gate. Replaced by the facade-backed target once evaluation lands.
/// </summary>
public sealed class NotReadyTarget : IConformanceTarget
{
    /// <summary>The inconclusive reason reported for every case.</summary>
    public const string Reason = "engine_not_ready";

    /// <inheritdoc/>
    public ConformanceActual Run(ConformanceCase testCase)
    {
        ArgumentNullException.ThrowIfNull(testCase);
        return ConformanceActual.Inconclusive(Reason);
    }
}
