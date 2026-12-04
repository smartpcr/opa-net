// -----------------------------------------------------------------------
// <copyright file="FmtGoldenTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using System.Text;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.Syntax;
using OpaNet.TestFixtures;

/// <summary>Stage 2.4 scenarios A7 "fmt parity" (C-11) and formatter idempotence over the embedded OPA corpus.</summary>
[TestClass]
public sealed class FmtGoldenTests
{
    private static readonly Lazy<GoldenSet> Goldens = new(() => GoldenSet.Load(typeof(FmtGoldenTests).Assembly, "fmt"));

    [TestMethod]
    public void EveryCorpusModule_FormatsToTheCommittedOpaFmtGoldenBytes()
    {
        var set = Goldens.Value;
        set.AssertNotStale();
        var modules = ModulesByGoldenName();
        set.Goldens.Should().NotBeEmpty();

        var failures = new List<string>();
        foreach (var (name, golden) in set.Goldens.OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            if (!modules.TryGetValue(name, out var module))
            {
                failures.Add($"{name}: no corpus module for this golden");
                continue;
            }

            var actual = Encoding.UTF8.GetBytes(Formatter.Format(Parse(module)));
            if (!actual.AsSpan().SequenceEqual(golden))
            {
                failures.Add($"{name}: {FirstDifference(Encoding.UTF8.GetString(golden), Encoding.UTF8.GetString(actual))}");
            }
        }

        failures.ForEach(Console.WriteLine);
        failures.Should().BeEmpty($"all {set.Goldens.Count} fmt goldens must match byte for byte ({failures.Count} differ)");
    }

    [TestMethod]
    public void EveryCorpusModule_FormattedTwice_EqualsFormattedOnce()
    {
        var failures = new List<string>();
        foreach (var (name, module) in ModulesByGoldenName())
        {
            var tree = Parse(module);
            if (tree.ContainsErrors)
            {
                continue;
            }

            var once = Formatter.Format(tree);
            var twice = Formatter.Format(Parse(once));
            if (twice != once)
            {
                failures.Add($"{name}: {FirstDifference(once, twice)}");
            }
        }

        failures.ForEach(Console.WriteLine);
        failures.Should().BeEmpty($"formatting is idempotent ({failures.Count} modules are not)");
    }

    private static SyntaxTree Parse(string text) => Parser.Instance.Parse(SourceText.From(text), new ParserOptions(RegoVersion.V1));

    // Corpus goldens are named <case file without .yaml>/<case index>/<module index>.rego.
    private static Dictionary<string, string> ModulesByGoldenName()
    {
        var modules = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var c in ConformanceCorpus.Cases)
        {
            var stem = c.File.EndsWith(".yaml", StringComparison.Ordinal) ? c.File[..^".yaml".Length] : c.File;
            for (var m = 0; m < c.Modules.Count; m++)
            {
                modules[$"{stem}/{c.Index}/{m}.rego"] = c.Modules[m];
            }
        }

        return modules;
    }

    private static string FirstDifference(string expected, string actual)
    {
        var i = 0;
        while (i < expected.Length && i < actual.Length && expected[i] == actual[i])
        {
            i++;
        }

        static string Around(string s, int at) => s.Substring(Math.Max(0, at - 20), Math.Min(s.Length, at + 20) - Math.Max(0, at - 20)).Replace("\n", "\\n", StringComparison.Ordinal).Replace("\t", "\\t", StringComparison.Ordinal);

        return $"first difference at {i}: expected \"{Around(expected, i)}\" got \"{Around(actual, i)}\"";
    }
}
