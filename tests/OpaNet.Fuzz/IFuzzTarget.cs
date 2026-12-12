// -----------------------------------------------------------------------
// <copyright file="IFuzzTarget.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Fuzz;

/// <summary>One fuzzed surface of the product: a seeded input generator and the call it exercises (Stage 6.3).</summary>
public interface IFuzzTarget
{
    /// <summary>Gets the target name <c>fuzz.run</c> selects it by.</summary>
    string Name { get; }

    /// <summary>Gets the per-input watchdog; its expiry is counted as a timeout, never asserted as a duration (HC-8).</summary>
    TimeSpan Watchdog => TimeSpan.FromSeconds(5);

    /// <summary>Generates the input of <paramref name="iteration"/> from the driver-owned <paramref name="random"/>.</summary>
    string Generate(Random random, int iteration);

    /// <summary>Runs one input; throwing is a crash, an expected product error is <see cref="FuzzResult.Error"/>.</summary>
    FuzzResult Execute(string input, CancellationToken cancellationToken);
}

/// <summary>The kind of a <see cref="FuzzResult"/>.</summary>
public enum FuzzOutcomeKind
{
    /// <summary>The input was accepted.</summary>
    Ok,

    /// <summary>The product rejected the input with a documented error code.</summary>
    ExpectedError,

    /// <summary>An exception escaped or an invariant broke.</summary>
    Crash,

    /// <summary>The watchdog expired.</summary>
    Timeout,
}

/// <summary>The outcome of one input: <c>ok</c>, <c>expectedError:&lt;code&gt;</c>, <c>crash</c> or <c>timeout</c>.</summary>
/// <param name="Kind">The outcome kind.</param>
/// <param name="Code">The expected error code, for <see cref="FuzzOutcomeKind.ExpectedError"/>.</param>
/// <param name="ExceptionType">The full type name of the escaped exception, for <see cref="FuzzOutcomeKind.Crash"/>.</param>
/// <param name="Message">The exception message, for <see cref="FuzzOutcomeKind.Crash"/>.</param>
public sealed record FuzzResult(FuzzOutcomeKind Kind, string? Code = null, string? ExceptionType = null, string? Message = null)
{
    /// <summary>Gets the accepted outcome.</summary>
    public static FuzzResult Ok { get; } = new(FuzzOutcomeKind.Ok);

    /// <summary>Gets the watchdog outcome.</summary>
    public static FuzzResult Timeout { get; } = new(FuzzOutcomeKind.Timeout);

    /// <summary>An expected product error with its <paramref name="code"/>.</summary>
    public static FuzzResult Error(string code) => new(FuzzOutcomeKind.ExpectedError, code);

    /// <summary>A crash recording <paramref name="exception"/>'s type and message.</summary>
    public static FuzzResult Crash(Exception exception) =>
        new(FuzzOutcomeKind.Crash, null, exception.GetType().FullName, exception.Message);

    /// <inheritdoc/>
    public override string ToString() => this.Kind switch
    {
        FuzzOutcomeKind.ExpectedError => $"expectedError:{this.Code}",
        FuzzOutcomeKind.Crash => "crash",
        FuzzOutcomeKind.Timeout => "timeout",
        _ => "ok",
    };
}

/// <summary>Thrown by a target when an invariant breaks without an exception (e.g. a print that loses bytes).</summary>
public sealed class FuzzInvariantException(string message) : Exception(message);
