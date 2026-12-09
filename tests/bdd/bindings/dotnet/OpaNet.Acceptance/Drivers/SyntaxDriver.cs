// -----------------------------------------------------------------------
// <copyright file="SyntaxDriver.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;

/// <summary>
/// <c>syntax.parse</c> over <c>Parser</c> and <c>AstLowerer</c>, and <c>syntax.format</c> over <c>Formatter</c>
/// (architecture 2.6). Parse errors are capture data; an exception escaping the parser is recorded as
/// <c>threw: true</c>, since the cases that fuzz the parser assert it never happens.
/// </summary>
public sealed class SyntaxDriver : AcceptanceDriver
{
    /// <summary>The module name diagnostics report for <c>source</c>.</summary>
    public const string SourceFile = "source.rego";

    /// <summary>The error code of an exception that escaped the parser.</summary>
    public const string ExceptionCode = "opanet_parser_exception";

    private static readonly string[] JsonIncludes = ["locations", "-locations", "comments", "-comments"];

    private readonly IProductHost product;

    /// <summary>Initializes a new instance of the <see cref="SyntaxDriver"/> class.</summary>
    /// <param name="context">The case.</param>
    /// <param name="seams">The deterministic services.</param>
    /// <param name="product">The product; <see cref="ProductLoadContext.Host"/> when <see langword="null"/>.</param>
    public SyntaxDriver(AcceptanceCase context, ServiceSeams seams, IProductHost? product = null)
        : base(context, seams)
    {
        this.product = product ?? ProductLoadContext.Host;
    }

    /// <summary>Runs <c>syntax.parse</c>.</summary>
    /// <param name="step">The step.</param>
    /// <returns>The capture: <c>ok, errors, ast, roundTripEqual, errorNodeCount, threw</c>.</returns>
    public OrderedMap Parse(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var source = this.ReadSource(step);
        var version = RegoVersion(step);
        var include = step.TextList("jsonInclude") ?? [];
        var unknown = include.Where(i => !JsonIncludes.Contains(i, StringComparer.Ordinal)).ToArray();
        if (unknown.Length > 0)
        {
            throw step.Fail($"parameter 'jsonInclude' has {string.Join(", ", unknown)}; expected {string.Join(", ", JsonIncludes)}");
        }

        // opa parse --json-include: locations are off and comments on unless asked otherwise.
        var spec = new ParseSpec(source, version, include.Contains("locations"), !include.Contains("-comments"));
        var capture = CaptureBuilder.For(step.Action);
        ParseOutcome outcome;
        try
        {
            outcome = this.product.Parse(spec);
        }
        catch (Exception e) when (e is not ActionException and not OperationCanceledException)
        {
            return capture
                .Set("ok", false)
                .Errors([new ProductError(ExceptionCode, $"{e.GetType().Name}: {e.Message}")])
                .Set("ast", null)
                .Set("roundTripEqual", false)
                .Set("errorNodeCount", 0L)
                .Set("threw", true)
                .Build();
        }

        return capture
            .Set("ok", outcome.Errors.Count == 0)
            .Errors(outcome.Errors)
            .Set("ast", outcome.AstJson is null ? null : JsonText.Read(outcome.AstJson))
            .Set("roundTripEqual", outcome.RoundTripEqual)
            .Set("errorNodeCount", (long)outcome.ErrorNodeCount)
            .Set("threw", false)
            .Build();
    }

    /// <summary>Runs <c>syntax.format</c>.</summary>
    /// <param name="step">The step.</param>
    /// <returns>The capture: <c>formatted, changed, idempotent, errors</c>.</returns>
    public OrderedMap Format(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var source = this.ReadSource(step);
        var version = RegoVersion(step);
        int? startLine = null;
        int? endLine = null;
        if (step.Map("range") is { } range)
        {
            startLine = LineOf(step, range, "startLine") ?? throw step.Fail("parameter 'range.startLine' is required");
            endLine = LineOf(step, range, "endLine") ?? startLine;
            if (endLine < startLine)
            {
                throw step.Fail($"parameter 'range' ends at line {endLine}, before its start line {startLine}");
            }
        }

        var outcome = this.product.Format(new FormatSpec(source, version, startLine, endLine));
        return CaptureBuilder.For(step.Action)
            .Set("formatted", outcome.Formatted)
            .Set("changed", !string.Equals(outcome.Formatted, source.Text, StringComparison.Ordinal))
            .Set("idempotent", outcome.Idempotent)
            .Errors(outcome.Errors)
            .Build();
    }

    private static int? LineOf(StepReader step, OrderedMap range, string key)
    {
        foreach (var name in range.Keys)
        {
            if (name is not ("startLine" or "endLine"))
            {
                throw step.Fail($"parameter 'range' has unknown key '{name}'; expected startLine, endLine");
            }
        }

        return range.Value(key) switch
        {
            null => null,
            long l and >= 1 and <= int.MaxValue => (int)l,
            int i and >= 1 => i,
            var other => throw step.Fail($"parameter 'range.{key}' is {other}, expected a line number from 1"),
        };
    }

    private ModuleSource ReadSource(StepReader step)
    {
        var text = step.Text("source");
        var path = step.Text("path");
        if ((text is null) == (path is null))
        {
            throw step.Fail("give exactly one of the parameters 'source' and 'path'");
        }

        if (text is not null)
        {
            return new ModuleSource(SourceFile, text);
        }

        var full = this.ResolvePath(step, "path", path!);
        if (!File.Exists(full))
        {
            throw step.Fail($"parameter 'path': {full} does not exist");
        }

        return new ModuleSource(path!, File.ReadAllText(full));
    }
}
