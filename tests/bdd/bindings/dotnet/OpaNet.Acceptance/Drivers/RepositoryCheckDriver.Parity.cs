// -----------------------------------------------------------------------
// <copyright file="RepositoryCheckDriver.Parity.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Text.RegularExpressions;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Support;

/// <content>The <c>parityMap</c> check.</content>
public sealed partial class RepositoryCheckDriver
{
    /// <summary>The pages that define the <c>PAR-*</c> parity ids, one heading per id.</summary>
    public static readonly IReadOnlyList<string> ParityDefinitionPages = ["docs/parity/upstream-e2e-scenarios.md", "docs/test-scenarios/catalog-scenarios.md"];

    /// <summary>The parity map that references the ids (feature areas to scenarios).</summary>
    public const string ParityMapPath = "docs/parity/feature-parity.md";

    /// <summary>The folder of the YAML suites whose tags and descriptions reference the ids.</summary>
    public const string SuitesPath = "tests/bdd/suites";

    private static readonly Regex ParityHeading = new(@"^#{2,5}[ \t]+(PAR-[A-Z]+-\d+)\b", RegexOptions.CultureInvariant);

    private static readonly Regex ParityId = new(@"\bPAR-[A-Z]+-\d+\b", RegexOptions.CultureInvariant);

    private static readonly Regex Retired = new(@"\b(PAR-[A-Z]+-\d+) is retired\b", RegexOptions.CultureInvariant);

    // parityMap: every PAR-* id the parity map, the scenario pages and the suites reference is defined by exactly one
    // heading, every heading is referenced, and a retired id is neither defined again nor tagged on a suite case.
    private List<OrderedMap> ParityMap(StepReader step, OrderedMap args)
    {
        OnlyArgs(step, "parityMap", args);
        var findings = new List<OrderedMap>();
        var defined = new Dictionary<string, string>(StringComparer.Ordinal);
        var referenced = new Dictionary<string, string>(StringComparer.Ordinal);
        var retired = new HashSet<string>(StringComparer.Ordinal);
        var suiteIds = new Dictionary<string, string>(StringComparer.Ordinal);

        void Read(string file, bool defines, Dictionary<string, string> references)
        {
            var lines = File.ReadAllText(RepoPath.Resolve(this.root, file)).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                var text = lines[i];
                var where = $"{file}:{i + 1}";
                if (defines && ParityHeading.Match(text) is { Success: true } heading)
                {
                    var id = heading.Groups[1].Value;
                    if (!defined.TryAdd(id, where))
                    {
                        findings.Add(Finding(("file", file), ("line", (long)(i + 1)), ("id", id), ("rule", "duplicate"), ("message", $"{id} is defined again (first at {defined[id]})")));
                    }

                    text = text[(heading.Index + heading.Length)..];
                }

                retired.UnionWith(Retired.Matches(text).Select(m => m.Groups[1].Value));
                foreach (Match id in ParityId.Matches(text))
                {
                    references.TryAdd(id.Value, where);
                }
            }
        }

        foreach (var file in ParityDefinitionPages.Append(ParityMapPath))
        {
            if (!File.Exists(RepoPath.Resolve(this.root, file)))
            {
                findings.Add(Finding(("file", file), ("rule", "missing"), ("message", "the parity page is missing")));
                continue;
            }

            Read(file, file != ParityMapPath, referenced);
        }

        // The cross-page rules need every page: without one, each id it defines or maps would be reported again.
        if (findings.Any(f => f.Value("rule") is "missing"))
        {
            return findings;
        }

        var suites = RepoPath.Resolve(this.root, SuitesPath);
        foreach (var suite in Directory.Exists(suites) ? Directory.EnumerateFiles(suites, "*.yml").Order(StringComparer.Ordinal) : Enumerable.Empty<string>())
        {
            Read(Relative(this.root, suite), defines: false, suiteIds);
        }

        foreach (var (id, where) in referenced.Concat(suiteIds).Where(p => !defined.ContainsKey(p.Key) && !retired.Contains(p.Key)).DistinctBy(p => p.Key).OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            findings.Add(Finding(("file", where), ("id", id), ("rule", "undefined"), ("message", $"{id} is referenced but no parity page defines it")));
        }

        foreach (var id in retired.Order(StringComparer.Ordinal))
        {
            if (defined.TryGetValue(id, out var where) || suiteIds.TryGetValue(id, out where))
            {
                findings.Add(Finding(("file", where), ("id", id), ("rule", "retired"), ("message", $"{id} is retired but is still defined or tagged on a case")));
            }
        }

        foreach (var (id, where) in defined.Where(p => !referenced.ContainsKey(p.Key) && !suiteIds.ContainsKey(p.Key)).OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            findings.Add(Finding(("file", where), ("id", id), ("rule", "unreferenced"), ("message", $"{id} is defined but nothing maps it")));
        }

        return findings;
    }
}
