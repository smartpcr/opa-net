// -----------------------------------------------------------------------
// <copyright file="StepReader.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Support;

using System.Collections;
using System.Collections.Frozen;
using System.Text.Json;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;

/// <summary>
/// Typed access to a step's parameters (architecture 2.7): each accessor returns the step's value or, when the step
/// omits it, the catalog's default. A wrong type, a value outside the catalog's <c>enum</c>, a parameter the catalog
/// does not declare for the action, a missing required parameter, and a parameter the driver cannot honour
/// (<see cref="Unsupported"/>) each fail the step with <see cref="ActionException.Failed"/>; nothing is ignored (HC-17).
/// </summary>
public sealed class StepReader
{
    /// <summary>
    /// The step keys the runtime owns: the schema's <c>stepCommon</c> and envelope, and the markers BddSuite 0.8.1's
    /// <c>SuiteExpansion.ExpandSteps</c> writes on every expanded step (<c>__provenance</c>; <c>__stepId</c>,
    /// <c>__stepFile</c> and <c>__stepPointer</c> from <c>Address.Mark</c>; <c>__keyword</c> and <c>__sentence</c> from
    /// <c>ResolveKeyword</c>; <c>__row</c>, <c>__rowIndex</c> and <c>__rowCount</c> on each <c>table</c> row). They are
    /// not parameters. Only these exact markers are accepted (D-20): any other <c>__</c>-prefixed key still fails (HC-17),
    /// including the case-map keys <c>__testIndex</c> and <c>__examplesRow</c>, which BddSuite never puts on a step.
    /// </summary>
    public static readonly IReadOnlySet<string> RuntimeKeys = new[]
    {
        "action", "meta", "given", "when", "then", "and", "why", "timeoutSec", "captureAs", "ifCapture", "table", "asserts",
        "__provenance", "__stepId", "__stepFile", "__stepPointer", "__keyword", "__sentence", "__row", "__rowIndex", "__rowCount",
    }.ToFrozenSet(StringComparer.Ordinal);

    private StepReader(ActionRequest request, ActionSpec spec)
    {
        this.Request = request;
        this.Spec = spec;
    }

    /// <summary>Gets the step being read.</summary>
    public ActionRequest Request { get; }

    /// <summary>Gets the catalog declaration the step is read against.</summary>
    public ActionSpec Spec { get; }

    /// <summary>Gets the action name.</summary>
    public string Action => this.Spec.Name;

    /// <summary>Validates <paramref name="request"/> against the embedded catalog and returns its reader.</summary>
    /// <param name="request">The step being run.</param>
    /// <param name="action">The action to read it as; <see cref="ActionRequest.Action"/> by default.</param>
    /// <exception cref="ActionException">An undeclared parameter is given or a required one is missing.</exception>
    public static StepReader For(ActionRequest request, string? action = null) => For(request, ActionCatalog.Default, action);

    /// <summary>Validates <paramref name="request"/> against <paramref name="catalog"/> and returns its reader.</summary>
    /// <exception cref="ActionException">An undeclared parameter is given or a required one is missing.</exception>
    public static StepReader For(ActionRequest request, ActionCatalog catalog, string? action = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(catalog);
        var spec = catalog.Get(string.IsNullOrEmpty(action) ? request.Action : action);
        var reader = new StepReader(request, spec);
        var step = request.Step ?? new OrderedMap();
        var unknown = step.Keys.Where(k => !RuntimeKeys.Contains(k) && spec.Param(k) is null).ToArray();
        if (unknown.Length > 0)
        {
            var allowed = spec.Params.Count == 0 ? "none" : string.Join(", ", spec.Params.Select(p => p.Name));
            throw reader.Fail($"unknown parameter(s) {Quote(unknown)}; {spec.Name} declares: {allowed}");
        }

        var missing = spec.Params.Where(p => p.Required && step.Value(p.Name) is null).Select(p => p.Name).ToArray();
        if (missing.Length > 0)
        {
            throw reader.Fail($"missing required parameter(s) {Quote(missing)}");
        }

        return reader;
    }

    /// <summary>Gets whether the step gives <paramref name="name"/> (even as <c>null</c>).</summary>
    public bool Has(string name) => this.Request.Step?.Has(this.Declared(name).Name) ?? false;

    /// <summary>
    /// Fails the step when it gives <paramref name="name"/> with a value other than the catalog's default: the driver
    /// cannot honour it yet, and ignoring it would let a case pass while proving nothing (architecture 4.7 rule 3).
    /// </summary>
    /// <param name="name">The declared parameter.</param>
    /// <param name="owner">The product stage that will honour it, such as <c>PG-17</c>.</param>
    /// <returns>This reader.</returns>
    public StepReader Unsupported(string name, string owner)
    {
        var param = this.Declared(name);
        var step = this.Request.Step;
        if (step is not null && step.Has(name) && !(param.HasDefault && Same(step.Value(name), param.Default)))
        {
            throw HandlerErrors.Unsupported(this.Action, name, owner);
        }

        return this;
    }

    /// <summary>Reads a string parameter.</summary>
    public string? Text(string name) => this.Read(name, "string", v => v as string);

    /// <summary>Reads a required string parameter.</summary>
    public string RequiredText(string name) => this.Text(name) ?? throw this.Fail($"parameter '{name}' is required");

    /// <summary>Reads an integer parameter.</summary>
    public long? Integer(string name) => this.Read<long?>(name, "integer", v => v switch
    {
        long l => l,
        int i => i,
        double d when d == Math.Floor(d) && Math.Abs(d) < 9.0e15 => (long)d,
        _ => null,
    });

    /// <summary>Reads an integer parameter that must fit an <see cref="int"/>.</summary>
    public int? Int32(string name) => this.Integer(name) switch
    {
        null => null,
        var v and >= int.MinValue and <= int.MaxValue => (int)v,
        var v => throw this.Fail($"parameter '{name}' is {v}, outside the 32-bit range"),
    };

    /// <summary>Reads a number parameter.</summary>
    public double? Number(string name) => this.Read<double?>(name, "number", v => v switch
    {
        long l => l,
        int i => i,
        double d => d,
        decimal m => (double)m,
        _ => null,
    });

    /// <summary>Reads a boolean parameter.</summary>
    public bool? Bool(string name) => this.Read<bool?>(name, "boolean", v => v as bool?);

    /// <summary>Reads an object parameter.</summary>
    public OrderedMap? Map(string name) => this.Read(name, "object", v => v as OrderedMap);

    /// <summary>Reads an array parameter.</summary>
    public IReadOnlyList<object?>? List(string name) => this.Read<IReadOnlyList<object?>?>(name, "array", v => v is IList list ? list.Cast<object?>().ToArray() : null);

    /// <summary>Reads an array-of-strings parameter.</summary>
    public IReadOnlyList<string>? TextList(string name)
    {
        var list = this.List(name);
        if (list is null)
        {
            return null;
        }

        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] is not string)
            {
                throw this.Fail($"parameter '{name}[{i}]' is {Describe(list[i])}, expected string");
            }
        }

        return list.Cast<string>().ToArray();
    }

    /// <summary>Reads any parameter as JSON, or <see langword="null"/> when absent with no default.</summary>
    public JsonDocument? Json(string name)
    {
        var param = this.Declared(name);
        var step = this.Request.Step;
        if (step is not null && step.Has(name))
        {
            return JsonDocument.Parse(JsonText.Write(step.Value(name), $"{this.Action}.{name}"));
        }

        return param.HasDefault ? JsonDocument.Parse(JsonText.Write(param.Default, $"{this.Action}.{name}")) : null;
    }

    /// <summary>Reads a list of test builtins (<c>engine.build</c> <c>customBuiltins</c>, D-17 (b)); empty when absent.</summary>
    public IReadOnlyList<TestBuiltinSpec> TestBuiltins(string name) => TestBuiltinSpec.Read(this, name);

    /// <summary>Returns a failed-step exception naming the action and the case.</summary>
    public ActionException Fail(string message) => HandlerErrors.Failed(this.Request, message);

    private static string Quote(IEnumerable<string> names) => string.Join(", ", names.Select(n => $"'{n}'"));

    private static string Describe(object? value) => value is null ? "null" : value.GetType().Name;

    private static bool Same(object? left, object? right) =>
        string.Equals(JsonText.Write(left, "value"), JsonText.Write(right, "value"), StringComparison.Ordinal);

    private ParamSpec Declared(string name) =>
        this.Spec.Param(name) ?? throw new ArgumentException($"{this.Action} declares no parameter '{name}'", nameof(name));

    private T Read<T>(string name, string expected, Func<object, T> convert)
    {
        var param = this.Declared(name);
        var raw = this.Request.Step?.Value(name);
        var fromDefault = raw is null;
        raw ??= param.HasDefault ? param.Default : null;
        if (raw is null)
        {
            return default!;
        }

        var value = convert(raw);
        if (value is null)
        {
            throw this.Fail($"parameter '{name}' is {Describe(raw)}{(fromDefault ? " (catalog default)" : string.Empty)}, expected {expected}");
        }

        if (param.Enum.Count > 0 && !param.Enum.Any(e => Same(e, raw)))
        {
            throw this.Fail($"parameter '{name}' is '{raw}', expected one of {string.Join(", ", param.Enum)}");
        }

        return value;
    }
}
