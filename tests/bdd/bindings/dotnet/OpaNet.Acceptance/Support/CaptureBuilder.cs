// -----------------------------------------------------------------------
// <copyright file="CaptureBuilder.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Support;

using Bdd.Suite.Actions;
using Bdd.Suite.Model;

/// <summary>
/// Builds the map a handler returns (ID-7) from a declared key list, normally the catalog's
/// <c>captures.properties</c> of the action (<see cref="For(string)"/>). <see cref="Build"/> fails the step when a
/// declared key was never set, or when an undeclared key was set on a closed shape (<c>additionalProperties: false</c>);
/// declared keys come first, in declaration order.
/// </summary>
public sealed class CaptureBuilder
{
    private readonly Dictionary<string, object?> values = new(StringComparer.Ordinal);
    private readonly List<string> order = [];

    /// <summary>Initializes a new instance of the <see cref="CaptureBuilder"/> class.</summary>
    /// <param name="action">The action whose capture this is.</param>
    /// <param name="keys">The declared capture keys.</param>
    /// <param name="closed">Whether a key outside <paramref name="keys"/> is refused.</param>
    public CaptureBuilder(string action, IEnumerable<string> keys, bool closed = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(action);
        ArgumentNullException.ThrowIfNull(keys);
        this.Action = action;
        this.Keys = keys.ToArray();
        this.Closed = closed;
    }

    /// <summary>Gets the action whose capture this is.</summary>
    public string Action { get; }

    /// <summary>Gets the declared capture keys.</summary>
    public IReadOnlyList<string> Keys { get; }

    /// <summary>Gets whether an undeclared key is refused.</summary>
    public bool Closed { get; }

    /// <summary>Returns a builder for <paramref name="action"/>'s captures in the embedded catalog.</summary>
    public static CaptureBuilder For(string action) => For(ActionCatalog.Default.Get(action));

    /// <summary>Returns a builder for the captures <paramref name="spec"/> declares.</summary>
    public static CaptureBuilder For(ActionSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return new CaptureBuilder(spec.Name, spec.CaptureKeys, spec.CapturesClosed);
    }

    /// <summary>Gets whether the catalog declares <paramref name="key"/> for this action.</summary>
    public bool Declares(string key) => this.Keys.Contains(key, StringComparer.Ordinal);

    /// <summary>Sets <paramref name="key"/>; setting it again replaces the value.</summary>
    /// <returns>This builder.</returns>
    public CaptureBuilder Set(string key, object? value)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        if (this.values.TryAdd(key, value))
        {
            this.order.Add(key);
        }
        else
        {
            this.values[key] = value;
        }

        return this;
    }

    /// <summary>
    /// Records an expected product failure as data under the catalog's <c>error</c> key (architecture 4.7 rule 1).
    /// </summary>
    /// <exception cref="ActionException">The action declares no <c>error</c> capture, so the failure cannot be data.</exception>
    public CaptureBuilder Error(ProductError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return this.Set(this.RequireKey("error", error.Message), error.ToMap());
    }

    /// <summary>Records expected product diagnostics as data under the catalog's <c>errors</c> key.</summary>
    /// <exception cref="ActionException">The action declares no <c>errors</c> capture.</exception>
    public CaptureBuilder Errors(IEnumerable<ProductError> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        var list = errors.Select(e => (object?)e.ToMap()).ToList();
        return this.Set(this.RequireKey("errors", $"{list.Count} diagnostic(s)"), list);
    }

    /// <summary>Returns the capture map.</summary>
    /// <exception cref="ActionException">A declared key is missing, or an undeclared key was set on a closed shape.</exception>
    public OrderedMap Build()
    {
        var problems = new List<string>();
        var missing = this.Keys.Where(k => !this.values.ContainsKey(k)).ToArray();
        if (missing.Length > 0)
        {
            problems.Add($"missing key(s) {string.Join(", ", missing.Select(k => $"'{k}'"))}");
        }

        var extra = this.order.Where(k => !this.Declares(k)).ToArray();
        if (this.Closed && extra.Length > 0)
        {
            problems.Add($"undeclared key(s) {string.Join(", ", extra.Select(k => $"'{k}'"))}");
        }

        if (problems.Count > 0)
        {
            throw ActionException.Failed($"{this.Action}: capture does not match actions.catalog.yaml: {string.Join("; ", problems)}");
        }

        var map = new OrderedMap();
        foreach (var key in this.Keys.Concat(extra))
        {
            map.Set(key, this.values[key]);
        }

        return map;
    }

    private string RequireKey(string key, string what) =>
        this.Declares(key)
            ? key
            : throw ActionException.Failed($"{this.Action}: declares no '{key}' capture, so a product failure cannot be recorded as data: {what}");
}
