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
    private static readonly Lazy<GoldenSet> Goldens = new(LoadGoldens);

    private static GoldenSet LoadGoldens()
    {
        try
        {
            return GoldenSet.Load(typeof(FmtGoldenTests).Assembly, "fmt");
        }
        catch (InvalidDataException ex)
        {
            // A text-re-encoded (EOL/UTF-8 converted) .tar.gz no longer inflates; say so instead of failing opaquely.
            throw new InvalidDataException(
                "Embedded testdata/opa-1.23.0 archive (cases.tar.gz or goldens/fmt.tar.gz) is not a valid gzip stream; " +
                "it was probably committed as text. Restore it byte for byte (scripts/vendor-opa.ps1, scripts/regen-goldens.ps1) " +
                "and commit it as binary (see .gitattributes).",
                ex);
        }
    }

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
    [DataRow(RegoVersion.V1)]
    [DataRow(RegoVersion.V2)]
    public void EveryCorpusModule_FormattedTwice_EqualsFormattedOnce(RegoVersion baseline)
    {
        var options = new ParserOptions(baseline);
        var failures = new List<string>();
        var exercised = 0;
        foreach (var (name, module) in ModulesByGoldenName())
        {
            var tree = Parser.Instance.Parse(SourceText.From(module), options);
            if (tree.ContainsErrors)
            {
                continue;
            }

            exercised++;
            var once = Formatter.Format(tree);
            var reparsed = Parser.Instance.Parse(SourceText.From(once), options);
            if (reparsed.ContainsErrors)
            {
                failures.Add($"{name}: formatted output does not parse at {baseline}");
                continue;
            }

            var twice = Formatter.Format(reparsed);
            if (twice != once)
            {
                failures.Add($"{name}: {FirstDifference(once, twice)}");
            }
        }

        failures.ForEach(Console.WriteLine);
        exercised.Should().BeGreaterThan(1000, $"the corpus must exercise the {baseline} baseline");
        failures.Should().BeEmpty($"formatting at {baseline} reparses and is idempotent ({failures.Count} of {exercised} modules are not)");
    }

    [TestMethod]
    public void EveryCorpusRule_FormatRange_ChangesOnlyBytesInsideTheRuleAndReparses()
    {
        var options = new ParserOptions(RegoVersion.V1);
        var failures = new List<string>();
        var ranges = 0;
        foreach (var (name, module) in ModulesByGoldenName())
        {
            var tree = Parser.Instance.Parse(SourceText.From(module), options);
            if (tree.ContainsErrors)
            {
                continue;
            }

            var pos = 0;
            foreach (var child in tree.GreenRoot.Children)
            {
                var span = new TextSpan(pos + child.LeadingTriviaWidth, child.Width);
                pos += child.FullWidth;
                if (child.Kind != SyntaxKind.Rule)
                {
                    continue;
                }

                ranges++;
                var changes = Formatter.FormatRange(tree, span);
                var result = tree.Source.WithChanges(changes).Text;
                var suffix = module.Length - span.End;
                if (!changes.All(c => span.Contains(c.Span))
                    || result[..span.Start] != module[..span.Start]
                    || result[^suffix..] != module[span.End..])
                {
                    failures.Add($"{name}: {span} changed bytes outside the range");
                }
                else if (Parser.Instance.Parse(SourceText.From(result), options).ContainsErrors)
                {
                    failures.Add($"{name}: {span} produced text that does not parse");
                }
            }
        }

        failures.ForEach(Console.WriteLine);
        ranges.Should().BeGreaterThan(1000);
        failures.Should().BeEmpty($"range formatting stays inside the range ({failures.Count} of {ranges} rules do not)");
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
