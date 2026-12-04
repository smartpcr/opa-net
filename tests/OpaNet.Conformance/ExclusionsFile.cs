// -----------------------------------------------------------------------
// <copyright file="ExclusionsFile.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpaNet.TestFixtures;

/// <summary>One accountable entry of <c>exclusions.json</c>: a case that may not pass yet, why, and who owns it.</summary>
/// <param name="Case">The excluded case id (<see cref="ConformanceCase.Id"/>).</param>
/// <param name="Reason">Why the case is excluded.</param>
/// <param name="Owner">Who is accountable for removing the exclusion.</param>
public sealed record Exclusion(
    [property: JsonPropertyName("case")] string? Case,
    [property: JsonPropertyName("reason")] string? Reason,
    [property: JsonPropertyName("owner")] string? Owner);

/// <summary>
/// Reads and audits <c>testdata/opa-1.23.0/exclusions.json</c>: a JSON array of <c>{ case, reason, owner }</c>
/// (architecture.md 2.11, A5). Every entry needs a non-blank reason and owner and must name an existing case.
/// </summary>
public static class ExclusionsFile
{
    /// <summary>Logical name of the embedded file (see <c>Embedded.props</c>).</summary>
    public const string Resource = EmbeddedCorpus.ResourcePrefix + "exclusions.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    /// <summary>Reads the file embedded in <paramref name="assembly"/>.</summary>
    public static IReadOnlyList<Exclusion> Load(Assembly assembly) =>
        Parse(EmbeddedResources.ReadText(assembly, Resource));

    /// <summary>Parses <c>exclusions.json</c> text; unknown properties are rejected.</summary>
    /// <exception cref="JsonException">The text is not an array of exclusion objects.</exception>
    public static IReadOnlyList<Exclusion> Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        var entries = JsonSerializer.Deserialize<Exclusion?[]>(json, Options)
            ?? throw new JsonException("exclusions.json must be a JSON array, not null.");
        return entries.Select((e, i) => e ?? throw new JsonException($"exclusions.json entry {i} is null.")).ToArray();
    }

    /// <summary>
    /// Audits <paramref name="exclusions"/> against the corpus case ids.
    /// </summary>
    /// <returns>One message per problem, each naming the offending case id; empty when the file is accountable.</returns>
    public static IReadOnlyList<string> Validate(IEnumerable<Exclusion> exclusions, IReadOnlySet<string> caseIds)
    {
        ArgumentNullException.ThrowIfNull(exclusions);
        ArgumentNullException.ThrowIfNull(caseIds);

        var problems = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (entry, index) in exclusions.Select((e, i) => (e, i)))
        {
            if (string.IsNullOrWhiteSpace(entry.Case))
            {
                problems.Add($"entry {index} has no case id");
                continue;
            }

            if (string.IsNullOrWhiteSpace(entry.Reason))
            {
                problems.Add($"exclusion '{entry.Case}' has no reason");
            }

            if (string.IsNullOrWhiteSpace(entry.Owner))
            {
                problems.Add($"exclusion '{entry.Case}' has no owner");
            }

            if (!caseIds.Contains(entry.Case))
            {
                problems.Add($"exclusion names unknown case '{entry.Case}'");
            }

            if (!seen.Add(entry.Case))
            {
                problems.Add($"exclusion '{entry.Case}' is listed more than once");
            }
        }

        return problems;
    }
}
