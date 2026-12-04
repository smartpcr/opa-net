// -----------------------------------------------------------------------
// <copyright file="ParseGoldenTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using System.Text;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Syntax;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 2.3 scenario A2 "AST equals OPA": every corpus module, lowered and written by <see cref="AstJsonWriter"/>,
/// is semantically equal to its <c>opa parse --format json</c> golden in <c>goldens/parse.tar.gz</c>.
/// </summary>
[TestClass]
public sealed class ParseGoldenTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void EveryCorpusModule_LowersToTheOpaParseGolden()
    {
        var goldens = GoldenSet.Load(typeof(ParseGoldenTests).Assembly, "parse").Goldens;
        var failures = new List<string>();
        var compared = 0;
        var rejected = 0;
        foreach (var @case in ConformanceCorpus.Cases)
        {
            var stem = @case.File[..^".yaml".Length];
            for (var m = 0; m < @case.Modules.Count; m++)
            {
                var name = $"{stem}/{@case.Index}/{m}";
                var (module, diagnostics) = Lower(@case.Modules[m], name + ".rego");
                if (goldens.ContainsKey(name + ".error.txt"))
                {
                    // `opa parse` rejected the module: sprintf/test-sprintf/2/0's `.0` parses, but encoding/json/v2
                    // refuses to write the number `.0`. Lowering or writing must fail the same way.
                    rejected++;
                    var lowered = module is not null && !diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);
                    if (lowered && !Throws(() => AstJsonWriter.Write(module!)))
                    {
                        failures.Add($"{name}: opa parse fails but lowering and writing succeeded");
                    }

                    continue;
                }

                if (!goldens.TryGetValue(name + ".json", out var golden))
                {
                    failures.Add($"{name}: no golden");
                    continue;
                }

                compared++;
                if (module is null || diagnostics.Count > 0)
                {
                    failures.Add($"{name}: {diagnostics.FirstOrDefault()?.Message ?? "no module"}");
                    continue;
                }

                var expected = JsonNode.Parse(golden);
                var actual = JsonNode.Parse(AstJsonWriter.Write(module));
                if (!JsonNode.DeepEquals(expected, actual))
                {
                    failures.Add($"{name}: differs at {FirstDifference(expected, actual, "$")}");
                }
            }
        }

        this.TestContext.WriteLine($"{compared} modules compared, {rejected} rejected as upstream rejects them, {failures.Count} failures");
        foreach (var failure in failures.Take(50))
        {
            this.TestContext.WriteLine(failure);
        }

        compared.Should().Be(2926);
        rejected.Should().Be(1);
        failures.Should().BeEmpty();
    }

    private static bool Throws(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (Exception)
        {
            return true;
        }
    }

    private static (Module? Module, IReadOnlyList<Diagnostic> Diagnostics) Lower(string source, string file)
    {
        var tree = Parser.Instance.Parse(SourceText.From(source, file), new ParserOptions(RegoVersion.V1));
        return AstLowerer.Lower(tree);
    }

    private static string FirstDifference(JsonNode? expected, JsonNode? actual, string path)
    {
        switch (expected, actual)
        {
            case (JsonObject e, JsonObject a):
                foreach (var key in e.Select(p => p.Key).Union(a.Select(p => p.Key)))
                {
                    if (!JsonNode.DeepEquals(e[key], a[key]))
                    {
                        return FirstDifference(e[key], a[key], $"{path}.{key}");
                    }
                }

                break;
            case (JsonArray e, JsonArray a):
                for (var i = 0; i < Math.Max(e.Count, a.Count); i++)
                {
                    if (i >= e.Count || i >= a.Count || !JsonNode.DeepEquals(e[i], a[i]))
                    {
                        return i < e.Count && i < a.Count ? FirstDifference(e[i], a[i], $"{path}[{i}]") : $"{path} (length {e.Count} vs {a.Count})";
                    }
                }

                break;
        }

        return $"{path}: expected {Trim(expected)} got {Trim(actual)}";
    }

    private static string Trim(JsonNode? node)
    {
        var text = node?.ToJsonString() ?? "null";
        return text.Length > 160 ? text[..160] + "..." : text;
    }
}
