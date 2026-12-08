// -----------------------------------------------------------------------
// <copyright file="CatalogShape.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Collections;
using System.Reflection;
using Bdd.Suite.Model;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;

/// <summary>
/// The handler shape test (ID-7): a handler's capture map has exactly the keys the embedded copy of
/// <c>actions.catalog.yaml</c> declares under <c>captures.properties</c>, each with the declared JSON type, and no other
/// key when the shape is closed (<c>additionalProperties: false</c>).
/// </summary>
public static class CatalogShape
{
    private static readonly Lazy<IReadOnlyDictionary<string, OrderedMap>> Catalog = new(LoadCatalog);

    /// <summary>Fails the test when <paramref name="capture"/> does not match the catalog's captures of <paramref name="action"/>.</summary>
    /// <param name="action">The action name.</param>
    /// <param name="capture">The map the handler returned.</param>
    public static void AssertMatches(string action, OrderedMap capture)
    {
        var problems = Check(action, capture);
        if (problems.Count > 0)
        {
            Assert.Fail($"The capture of '{action}' does not match actions.catalog.yaml: {string.Join("; ", problems)}");
        }
    }

    /// <summary>Lists every difference between <paramref name="capture"/> and the catalog's captures of <paramref name="action"/>.</summary>
    /// <param name="action">The action name.</param>
    /// <param name="capture">The map the handler returned.</param>
    /// <returns>One message per difference; empty when the shape matches.</returns>
    public static IReadOnlyList<string> Check(string action, OrderedMap capture)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(capture);
        if (!Catalog.Value.TryGetValue(action, out var entry))
        {
            return [$"'{action}' is not in the catalog"];
        }

        var captures = entry.Map("captures");
        var properties = captures?.Map("properties");
        var declared = properties?.Keys.ToArray() ?? [];
        var problems = new List<string>();
        foreach (var key in declared.Where(k => !capture.Has(k)))
        {
            problems.Add($"missing key '{key}'");
        }

        if (captures?.Value("additionalProperties") is false)
        {
            problems.AddRange(capture.Keys.Where(k => !declared.Contains(k, StringComparer.Ordinal)).Select(k => $"undeclared key '{k}'"));
        }

        foreach (var key in declared.Where(capture.Has))
        {
            var type = properties!.Map(key)?.Value("type");
            var allowed = type switch
            {
                string single => [single],
                IEnumerable many => many.OfType<string>().ToArray(),
                _ => Array.Empty<string>(),
            };
            var value = capture.Value(key);
            if (allowed.Length > 0 && !allowed.Any(t => IsJsonType(value, t)))
            {
                problems.Add($"key '{key}' is {Describe(value)}, not {string.Join(" or ", allowed)}");
            }
        }

        return problems;
    }

    private static bool IsJsonType(object? value, string type) => type switch
    {
        "string" => value is string,
        "integer" => value is long or int or short or byte or sbyte or ushort or uint or ulong,
        "number" => value is long or int or short or byte or sbyte or ushort or uint or ulong or double or float or decimal,
        "boolean" => value is bool,
        "array" => value is IList,
        "object" => value is OrderedMap,
        "null" => value is null,
        _ => true,
    };

    private static string Describe(object? value) => value is null ? "null" : value.GetType().Name;

    private static IReadOnlyDictionary<string, OrderedMap> LoadCatalog()
    {
        var text = EmbeddedResources.ReadText(Assembly.GetExecutingAssembly(), "schema/actions.catalog.yaml");
        return (((OrderedMap)SuiteDocument.Load(text).Value!).List("actions") ?? [])
            .OfType<OrderedMap>()
            .ToDictionary(a => a.Text("name")!, StringComparer.Ordinal);
    }
}
