// -----------------------------------------------------------------------
// <copyright file="ActionCatalog.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Support;

using System.Collections;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using OpaNet.TestFixtures;

/// <summary>
/// The actions <c>tests/bdd/schema/actions.catalog.yaml</c> declares, read from the copy embedded in this assembly
/// (HC-15): each action's parameters with their types and defaults, and its capture keys (ID-7).
/// </summary>
public sealed class ActionCatalog
{
    /// <summary>The logical name of the embedded catalog copy.</summary>
    public const string ResourceName = "schema/actions.catalog.yaml";

    private static readonly Lazy<ActionCatalog> Embedded =
        new(() => Parse(EmbeddedResources.ReadText(typeof(ActionCatalog).Assembly, ResourceName)));

    private readonly IReadOnlyDictionary<string, ActionSpec> actions;

    private ActionCatalog(IReadOnlyDictionary<string, ActionSpec> actions) => this.actions = actions;

    /// <summary>Gets the catalog embedded in this assembly.</summary>
    public static ActionCatalog Default => Embedded.Value;

    /// <summary>Gets the declared action names.</summary>
    public IEnumerable<string> Names => this.actions.Keys;

    /// <summary>Parses catalog YAML text.</summary>
    /// <param name="yaml">The catalog document.</param>
    public static ActionCatalog Parse(string yaml)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        var root = SuiteDocument.Load(yaml).Value as OrderedMap
            ?? throw new InvalidDataException("the action catalog is not a YAML mapping");
        var actions = new Dictionary<string, ActionSpec>(StringComparer.Ordinal);
        foreach (var entry in (root.List("actions") ?? []).OfType<OrderedMap>())
        {
            var spec = ActionSpec.From(entry);
            actions[spec.Name] = spec;
        }

        return new ActionCatalog(actions);
    }

    /// <summary>Gets the declaration of <paramref name="action"/>.</summary>
    /// <exception cref="ActionException">The catalog does not declare it (a harness error).</exception>
    public ActionSpec Get(string action) =>
        this.TryGet(action, out var spec)
            ? spec
            : throw ActionException.Failed($"{action}: the action is not declared in {ResourceName}");

    /// <summary>Gets the declaration of <paramref name="action"/> when the catalog has one.</summary>
    public bool TryGet(string action, out ActionSpec spec) => this.actions.TryGetValue(action, out spec!);
}

/// <summary>One catalog action: its parameters and capture shape.</summary>
/// <param name="Name">The action name.</param>
/// <param name="Params">The declared parameters, in catalog order.</param>
/// <param name="CaptureKeys">The keys under <c>captures.properties</c>, in catalog order.</param>
/// <param name="CapturesClosed">Whether <c>captures.additionalProperties</c> is <see langword="false"/>.</param>
public sealed record ActionSpec(string Name, IReadOnlyList<ParamSpec> Params, IReadOnlyList<string> CaptureKeys, bool CapturesClosed)
{
    /// <summary>Gets the parameter called <paramref name="name"/>, or <see langword="null"/>.</summary>
    public ParamSpec? Param(string name) => this.Params.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.Ordinal));

    internal static ActionSpec From(OrderedMap entry)
    {
        var name = entry.Text("name") ?? throw new InvalidDataException("a catalog action has no name");
        var parameters = (entry.List("params") ?? []).OfType<OrderedMap>().Select(ParamSpec.From).ToArray();
        var captures = entry.Map("captures");
        var keys = captures?.Map("properties")?.Keys.ToArray() ?? [];
        return new ActionSpec(name, parameters, keys, captures?.Value("additionalProperties") is false);
    }
}

/// <summary>One declared parameter of a catalog action.</summary>
/// <param name="Name">The parameter name.</param>
/// <param name="Type">The declared JSON type (<c>string</c>, <c>integer</c>, <c>number</c>, <c>boolean</c>, <c>object</c>, <c>array</c>, <c>any</c>).</param>
/// <param name="Required">Whether a step must give it.</param>
/// <param name="HasDefault">Whether the catalog declares a default.</param>
/// <param name="Default">The declared default, or <see langword="null"/>.</param>
/// <param name="Enum">The allowed values, empty when unrestricted.</param>
public sealed record ParamSpec(string Name, string Type, bool Required, bool HasDefault, object? Default, IReadOnlyList<object?> Enum)
{
    internal static ParamSpec From(OrderedMap entry) => new(
        entry.Text("name") ?? throw new InvalidDataException("a catalog parameter has no name"),
        entry.Text("type") ?? "any",
        entry.Value("required") is true,
        entry.Has("default"),
        entry.Value("default"),
        entry.Value("enum") is IList values ? values.Cast<object?>().ToArray() : []);
}
