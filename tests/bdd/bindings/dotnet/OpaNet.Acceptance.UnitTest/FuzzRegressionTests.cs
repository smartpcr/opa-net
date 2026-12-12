// -----------------------------------------------------------------------
// <copyright file="FuzzRegressionTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 6.4, the negative half of FUZ-017: every input under <c>testdata/fuzz/&lt;target&gt;/regressions/</c> has a sibling
/// <c>&lt;input&gt;.meta.json</c> (<c>fixedIn</c>, <c>expectedOutcome</c> <c>ok</c> or <c>error:&lt;code&gt;</c>) and replays
/// through its target, under the target's watchdog, to that outcome. Each failure names the input file.
/// </summary>
[TestClass]
public sealed class FuzzRegressionTests
{
    /// <summary>The fuzz corpus root, relative to the repository root.</summary>
    public const string FuzzRoot = "testdata/fuzz";

    private static readonly Regex Outcome = new(@"^(?:ok|error:\S+)$", RegexOptions.CultureInvariant);

    // A PR ('#197'), an abbreviated or full commit ('271397b'), or both ('#197 (9f23b7c)').
    private static readonly Regex FixedIn = new(@"^(?:#[1-9][0-9]*(?: \([0-9a-f]{7,40}\))?|[0-9a-f]{7,40})$", RegexOptions.CultureInvariant);

    private TempDirFixture root = null!;

    [TestInitialize]
    public void Initialize() => this.root = new TempDirFixture();

    [TestCleanup]
    public void Cleanup() => this.root.Dispose();

    [TestMethod]
    public void EveryCommittedRegression_HasMetaAndReplaysToItsRecordedOutcome()
    {
        var fuzzRoot = RepoPath.Resolve(FuzzRoot);

        Check(fuzzRoot, ProductLoadContext.Host).Should().BeEmpty();
        foreach (var target in ProductLoadContext.Host.FuzzTargetNames)
        {
            Inputs(Path.Combine(fuzzRoot, target, "regressions")).Should().NotBeEmpty($"FUZ-017 replays {target}/regressions/");
        }
    }

    [TestMethod]
    public void InputWithoutMeta_FailsNamingTheFile()
    {
        this.Write("parser/regressions/a.rego", "package p\n");

        Check(this.root.Path, ProductLoadContext.Host).Should().ContainSingle()
            .Which.Should().Contain("parser/regressions/a.rego").And.Contain("a.rego.meta.json");
    }

    [TestMethod]
    public void DifferentOutcome_FailsNamingTheFileAndBothOutcomes()
    {
        this.Write("parser/regressions/a.rego", "package p\n\nr := {\n");
        this.Write("parser/regressions/a.rego.meta.json", "{\"fixedIn\": \"#1\", \"expectedOutcome\": \"ok\"}");
        this.Write("parser/regressions/b.rego", "package p\n\nr := 1\n");
        this.Write("parser/regressions/b.rego.meta.json", "{\"fixedIn\": \"#1\", \"expectedOutcome\": \"ok\"}");

        Check(this.root.Path, ProductLoadContext.Host).Should().ContainSingle()
            .Which.Should().Contain("parser/regressions/a.rego").And.Contain("expected ok").And.Contain("got error:rego_parse_error");
    }

    [TestMethod]
    [DataRow("[]", "not a JSON object")]
    [DataRow("{\"expectedOutcome\": \"ok\"}", "'fixedIn'")]
    [DataRow("{\"fixedIn\": \"\", \"expectedOutcome\": \"ok\"}", "'fixedIn'")]
    [DataRow("{\"fixedIn\": \"harness Stage 6.4\", \"expectedOutcome\": \"ok\"}", "'fixedIn'")]
    [DataRow("{\"fixedIn\": \"#1\"}", "'expectedOutcome'")]
    [DataRow("{\"fixedIn\": \"#1\", \"expectedOutcome\": \"crash\"}", "'expectedOutcome'")]
    [DataRow("{\"fixedIn\": \"#1\", \"expectedOutcome\": \"ok\"", "not valid JSON")]
    public void MalformedMeta_FailsNamingTheFile(string meta, string problem)
    {
        this.Write("json/regressions/a.json", "{}");
        this.Write("json/regressions/a.json.meta.json", meta);

        Check(this.root.Path, ProductLoadContext.Host).Should().ContainSingle()
            .Which.Should().Contain("json/regressions/a.json").And.Contain(problem);
    }

    [TestMethod]
    public void UnregisteredTargetDirectory_FailsNamingIt()
    {
        this.Write("nosuch/regressions/a.input", "x");
        this.Write("nosuch/regressions/a.input.meta.json", "{\"fixedIn\": \"#1\", \"expectedOutcome\": \"ok\"}");

        Check(this.root.Path, ProductLoadContext.Host).Should().ContainSingle()
            .Which.Should().Contain("nosuch/regressions").And.Contain("no fuzz target is registered");
    }

    /// <summary>
    /// Replays every <c>&lt;target&gt;/regressions/</c> input under <paramref name="fuzzRoot"/> and returns one problem per
    /// input without valid metadata or with a different outcome, each naming the file relative to the root.
    /// </summary>
    /// <param name="fuzzRoot">The fuzz corpus root, <c>testdata/fuzz</c> or a scratch tree.</param>
    /// <param name="product">The product whose targets replay the inputs.</param>
    internal static IReadOnlyList<string> Check(string fuzzRoot, IProductHost product)
    {
        var problems = new List<string>();
        foreach (var directory in Directory.EnumerateDirectories(fuzzRoot).Order(StringComparer.Ordinal))
        {
            var target = Path.GetFileName(directory);
            var inputs = Inputs(Path.Combine(directory, "regressions"));
            if (inputs.Count == 0)
            {
                continue;
            }

            if (!product.FuzzTargetNames.Contains(target, StringComparer.Ordinal))
            {
                problems.Add($"{target}/regressions: no fuzz target is registered for '{target}'");
                continue;
            }

            var replay = Replay(product, target, inputs);
            if (replay.Error is { } error)
            {
                problems.Add($"{target}/regressions: {error}");
                continue;
            }

            for (var i = 0; i < inputs.Count; i++)
            {
                var name = $"{target}/regressions/{Path.GetFileName(inputs[i])}";
                var actual = i < replay.Outcomes.Count ? replay.Outcomes[i] : "no outcome (the replay stopped before it)";
                if (ExpectedOutcome(inputs[i], out var expected) is { } problem)
                {
                    problems.Add($"{name}: {problem}");
                }
                else if (actual != expected)
                {
                    problems.Add($"{name}: expected {expected}, got {actual}");
                }
            }
        }

        return problems;
    }

    // The regression inputs of a folder in replay order (FuzzDriver's): every file but *.meta.json, by ordinal name.
    private static List<string> Inputs(string folder) => !Directory.Exists(folder) ? [] :
        Directory.EnumerateFiles(folder)
            .Where(f => !f.EndsWith(".meta.json", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal)
            .ToList();

    // hostApi replays against a default in-memory designer host, as fuzz.run replay: true does without host.start.
    private static FuzzRunOutcome Replay(IProductHost product, string target, IReadOnlyList<string> inputs)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        if (target != FuzzDriver.HostApiTarget)
        {
            return product.RunFuzz(new FuzzRunSpec(target, 42, 0, null, inputs, null, timeout.Token));
        }

        var host = product.StartDesignerHost(new DesignerHostSpec(new Dictionary<string, string?>(StringComparer.Ordinal), ServiceSeams.Default()));
        try
        {
            using var client = host.CreateClient();
            return product.RunFuzz(new FuzzRunSpec(target, 42, 0, null, inputs, client, timeout.Token));
        }
        finally
        {
            host.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    // The expectedOutcome of an input's sibling .meta.json, or the problem with the metadata.
    private static string? ExpectedOutcome(string input, out string expected)
    {
        expected = string.Empty;
        var metaName = Path.GetFileName(input) + ".meta.json";
        if (!File.Exists(input + ".meta.json"))
        {
            return $"has no sibling {metaName}";
        }

        JsonDocument meta;
        try
        {
            meta = JsonDocument.Parse(File.ReadAllText(input + ".meta.json"));
        }
        catch (JsonException ex)
        {
            return $"{metaName} is not valid JSON: {ex.Message}";
        }

        using (meta)
        {
            if (meta.RootElement.ValueKind != JsonValueKind.Object)
            {
                return $"{metaName} is not a JSON object";
            }

            if (!meta.RootElement.TryGetProperty("fixedIn", out var fixedIn) || fixedIn.ValueKind != JsonValueKind.String ||
                !FixedIn.IsMatch(fixedIn.GetString()!))
            {
                return $"{metaName} needs 'fixedIn' to name the PR or commit that fixed or added the input ('#<pr>', '<sha>' or '#<pr> (<sha>)')";
            }

            if (!meta.RootElement.TryGetProperty("expectedOutcome", out var outcome) || outcome.ValueKind != JsonValueKind.String ||
                !Outcome.IsMatch(outcome.GetString()!))
            {
                return $"{metaName} needs 'expectedOutcome' to be 'ok' or 'error:<code>'";
            }

            expected = outcome.GetString()!;
            return null;
        }
    }

    private void Write(string relative, string text)
    {
        var path = Path.Combine(this.root.Path, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
