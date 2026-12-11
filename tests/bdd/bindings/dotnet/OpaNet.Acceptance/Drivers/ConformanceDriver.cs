// -----------------------------------------------------------------------
// <copyright file="ConformanceDriver.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Globalization;
using Bdd.Suite.Model;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;

/// <summary>
/// <c>conformance.run</c> over <c>OpaNet.Conformance.Core</c>, reached only through
/// <see cref="IProductHost.RunConformance"/> (architecture 2.11, D-26 (d)). The capture holds the counts the conformance
/// gate reports (architecture S3): <c>fail</c> counts failed and inconclusive cases, <c>excluded</c> excluded and skipped
/// ones, and <c>failures</c> lists each of the former. <c>missingBuiltins</c> counts each unsupported case once under every
/// builtin it is missing, not only the first one its reason names. The driver holds no case resources.
/// </summary>
public sealed class ConformanceDriver : AcceptanceDriver
{
    /// <summary>The prefix of the reason a case is unsupported, followed by the builtin's name.</summary>
    public const string UnsupportedBuiltinPrefix = "unsupported_builtin: ";

    private readonly IProductHost product;

    /// <summary>Initializes a new instance of the <see cref="ConformanceDriver"/> class.</summary>
    /// <param name="context">The case.</param>
    /// <param name="seams">The deterministic services.</param>
    /// <param name="product">The product; <see cref="ProductLoadContext.Host"/> when <see langword="null"/>.</param>
    public ConformanceDriver(AcceptanceCase context, ServiceSeams seams, IProductHost? product = null)
        : base(context, seams)
    {
        this.product = product ?? ProductLoadContext.Host;
    }

    /// <summary>Runs <c>conformance.run</c>.</summary>
    /// <param name="step">The step.</param>
    /// <returns>
    /// The capture: <c>fileCount, caseCount, pass, fail, excluded, unsupported, errorTextCases, errorTextPass,
    /// failures, missingBuiltins</c>.
    /// </returns>
    public OrderedMap Run(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        ReadBuiltinPackages(step);
        var source = step.Text("source") ?? "corpus";
        var categories = step.TextList("categories") ?? [];
        var cases = step.TextList("cases") ?? [];
        var all = step.Bool("all") ?? false;
        if (!all && categories.Count == 0 && cases.Count == 0)
        {
            throw step.Fail("give 'categories', 'cases' or 'all: true'");
        }

        var spec = new ConformanceRunSpec(source, categories, cases, all, step.Bool("ignoreExclusions") ?? false, ReadNow(step), step.Request.Cancellation);
        var outcome = this.product.RunConformance(spec);
        if (outcome.UnsupportedParameter is { } parameter)
        {
            throw HandlerErrors.Unsupported(step.Action, parameter, EngineDriver.OptionsOwner);
        }

        if (outcome.Error is { } error)
        {
            throw step.Fail($"source '{source}': {error}");
        }

        var failures = outcome.Results
            .Where(r => r.Kind is "failed" or "inconclusive")
            .Select(r =>
            {
                var failure = new OrderedMap();
                failure.Set("id", r.Id);
                failure.Set("kind", r.Kind);
                failure.Set("message", r.Message);
                return (object?)failure;
            })
            .ToList();
        var missingBuiltins = new OrderedMap();
        foreach (var group in outcome.Results
            .Where(r => r.Kind == "unsupported")
            .SelectMany(r => r.MissingBuiltins.Distinct(StringComparer.Ordinal))
            .GroupBy(name => name, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            missingBuiltins.Set(group.Key, (long)group.Count());
        }

        return CaptureBuilder.For(step.Action)
            .Set("fileCount", (long)outcome.FileCount)
            .Set("caseCount", (long)outcome.CaseCount)
            .Set("pass", (long)outcome.Pass)
            .Set("fail", (long)(outcome.Fail + outcome.Inconclusive))
            .Set("excluded", (long)(outcome.Excluded + outcome.Skipped))
            .Set("unsupported", (long)outcome.Unsupported)
            .Set("errorTextCases", (long)outcome.ErrorTextCases)
            .Set("errorTextPass", (long)outcome.ErrorTextPass)
            .Set("failures", failures)
            .Set("missingBuiltins", missingBuiltins)
            .Build();
    }

    // FacadeConformanceTarget's builder always registers the four plug-in packages, as engine.build's does.
    private static void ReadBuiltinPackages(StepReader step)
    {
        if (step.TextList("builtinPackages") is not { } packages)
        {
            return;
        }

        if (packages.FirstOrDefault(p => !EngineDriver.BuiltinPackages.Contains(p)) is { } unknown)
        {
            throw step.Fail($"parameter 'builtinPackages': unknown package '{unknown}'; expected {string.Join(", ", EngineDriver.BuiltinPackages)}");
        }

        if (!EngineDriver.BuiltinPackages.SetEquals(packages))
        {
            throw HandlerErrors.Unsupported(step.Action, "builtinPackages", EngineDriver.OptionsOwner);
        }
    }

    private static DateTimeOffset? ReadNow(StepReader step)
    {
        var text = step.Text("now");
        if (text is null)
        {
            return null;
        }

        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var now)
            ? now
            : throw step.Fail($"parameter 'now': '{text}' is not a timestamp, such as 2026-01-01T00:00:00Z");
    }
}
