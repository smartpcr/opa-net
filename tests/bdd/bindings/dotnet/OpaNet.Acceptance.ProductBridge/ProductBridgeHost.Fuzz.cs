// -----------------------------------------------------------------------
// <copyright file="ProductBridgeHost.Fuzz.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.ProductBridge;

using OpaNet.Acceptance.Product;
using OpaNet.Fuzz;

/// <summary>
/// <c>fuzz.run</c> over <c>OpaNet.Fuzz</c> (Stage 6.3): <see cref="FuzzTargets"/>, <see cref="FuzzSeeds"/> and
/// <see cref="FuzzRunner"/>, and the <see cref="RegoProgramGenerator"/> programs of the <c>differential</c> target
/// (Stage 6.5). Only harness-owned types and BCL types leave this file.
/// </summary>
public sealed partial class ProductBridgeHost
{
    /// <inheritdoc/>
    public FuzzRunOutcome RunFuzz(FuzzRunSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (!FuzzTargets.IsRegistered(spec.Target))
        {
            return FuzzRunOutcome.Rejected(
                $"no IFuzzTarget is registered for '{spec.Target}' (registered: {string.Join(", ", FuzzTargets.Names)})");
        }

        if (spec.Target == FuzzTargets.HostApi && spec.Host is null)
        {
            return FuzzRunOutcome.Rejected($"target '{FuzzTargets.HostApi}' needs the designer host the case started with host.start mode: testServer");
        }

        var target = FuzzTargets.Create(spec.Target, spec.Host);
        var report = spec.Replay is { } replay
            ? FuzzRunner.Replay(target, replay.Select(f => FuzzInput.FromWtf8(File.ReadAllBytes(f))).ToArray(), spec.Cancellation)
            : FuzzRunner.Run(target, spec.Seed, spec.Budget, spec.SeedsPath is { } seeds ? FuzzSeeds.Read(seeds) : null, spec.Cancellation);
        spec.Cancellation.ThrowIfCancellationRequested();
        var findings = report.Findings
            .Select(f => new FuzzRunFinding(f.Iteration, f.Kind.ToString().ToLowerInvariant(), f.ExceptionType, f.Message, f.Input, f.InputBytes))
            .ToArray();
        return new FuzzRunOutcome(null, report.Iterations, report.Crashes, report.Timeouts, findings, report.InputSha256)
        {
            Outcomes = report.Outcomes.Select(Describe).ToArray(),
        };
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> FuzzTargetNames => FuzzTargets.Names;

    /// <inheritdoc/>
    public IReadOnlyList<FuzzProgram> GenerateFuzzPrograms(int seed, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        var random = new Random(seed);
        var programs = new FuzzProgram[count];
        for (var i = 0; i < count; i++)
        {
            var module = RegoProgramGenerator.Generate(random);
            programs[i] = new FuzzProgram(module, RegoProgramGenerator.GenerateInput(random));
        }

        return programs;
    }

    private static string Describe(FuzzResult result) => result.Kind switch
    {
        FuzzOutcomeKind.Ok => "ok",
        FuzzOutcomeKind.ExpectedError => $"error:{result.Code}",
        FuzzOutcomeKind.Crash => "crash",
        _ => "timeout",
    };
}
