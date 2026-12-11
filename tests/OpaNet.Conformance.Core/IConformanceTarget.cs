// -----------------------------------------------------------------------
// <copyright file="IConformanceTarget.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using OpaNet.Rego.Runtime;

/// <summary>
/// The engine under test. The harness depends only on this seam, so the target can move from
/// <see cref="NotReadyTarget"/> (M0) to the facade-backed target without touching loader, comparer or summary.
/// </summary>
public interface IConformanceTarget
{
    /// <summary>Runs <paramref name="testCase"/> (modules, data, input, query) and reports what the engine produced.</summary>
    ConformanceActual Run(ConformanceCase testCase);
}

/// <summary>Outcome kind reported by an <see cref="IConformanceTarget"/>.</summary>
public enum ConformanceActualKind
{
    /// <summary>The query evaluated; <see cref="ConformanceActual.Rows"/> holds the binding rows.</summary>
    Result,

    /// <summary>Compilation or evaluation failed with an OPA error code and message.</summary>
    Error,

    /// <summary>The target cannot judge the case (engine not ready, builtin outside the supported profile).</summary>
    Inconclusive,
}

/// <summary>What an <see cref="IConformanceTarget"/> produced for one case.</summary>
public sealed record ConformanceActual
{
    /// <summary>Reason prefix for cases referencing a builtin outside <c>Capabilities.Supported</c> (architecture.md 2.3.1).</summary>
    public const string UnsupportedBuiltinPrefix = "unsupported_builtin";

    private ConformanceActual(ConformanceActualKind kind)
    {
        this.Kind = kind;
    }

    /// <summary>Gets the outcome kind.</summary>
    public ConformanceActualKind Kind { get; }

    /// <summary>Gets the binding rows (variable name -> value), in the order the engine produced them.</summary>
    public IReadOnlyList<IReadOnlyDictionary<string, RegoValue>> Rows { get; private init; } = [];

    /// <summary>Gets the OPA error code, e.g. <c>rego_unsafe_var_error</c>.</summary>
    public string? ErrorCode { get; private init; }

    /// <summary>Gets the full error text, as OPA's <c>err.Error()</c> would print it.</summary>
    public string? ErrorMessage { get; private init; }

    /// <summary>Gets why the case is inconclusive, e.g. <c>engine_not_ready</c>.</summary>
    public string? InconclusiveReason { get; private init; }

    /// <summary>Gets a value indicating whether the case is inconclusive because of an unsupported builtin.</summary>
    public bool IsUnsupportedBuiltin =>
        this.Kind == ConformanceActualKind.Inconclusive &&
        this.InconclusiveReason!.StartsWith(UnsupportedBuiltinPrefix, StringComparison.Ordinal);

    /// <summary>Creates a successful result.</summary>
    public static ConformanceActual Result(IEnumerable<IReadOnlyDictionary<string, RegoValue>> rows) =>
        new(ConformanceActualKind.Result) { Rows = rows?.ToArray() ?? throw new ArgumentNullException(nameof(rows)) };

    /// <summary>Creates an error result.</summary>
    public static ConformanceActual Error(string code, string message) =>
        new(ConformanceActualKind.Error)
        {
            ErrorCode = code ?? throw new ArgumentNullException(nameof(code)),
            ErrorMessage = message ?? throw new ArgumentNullException(nameof(message)),
        };

    /// <summary>Creates an inconclusive result.</summary>
    public static ConformanceActual Inconclusive(string reason)
    {
        ArgumentException.ThrowIfNullOrEmpty(reason);
        return new(ConformanceActualKind.Inconclusive) { InconclusiveReason = reason };
    }

    /// <summary>Creates an inconclusive result for a builtin outside the supported profile.</summary>
    public static ConformanceActual UnsupportedBuiltin(string builtin) => Inconclusive($"{UnsupportedBuiltinPrefix}: {builtin}");

    /// <summary>Reason prefix for a case setting the product API does not offer yet, such as a compile case's <c>strict</c>.</summary>
    internal const string UnsupportedSettingPrefix = "unsupported_setting";

    /// <summary>Gets a value indicating whether the case is inconclusive because of a setting the product does not offer.</summary>
    internal bool IsUnsupportedSetting =>
        this.Kind == ConformanceActualKind.Inconclusive &&
        this.InconclusiveReason!.StartsWith(UnsupportedSettingPrefix, StringComparison.Ordinal);

    /// <summary>Creates an inconclusive result for a case setting the product does not offer; <paramref name="reason"/> names its owner.</summary>
    internal static ConformanceActual UnsupportedSetting(string reason) => Inconclusive($"{UnsupportedSettingPrefix}: {reason}");
}
