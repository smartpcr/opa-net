// -----------------------------------------------------------------------
// <copyright file="HarnessBaselineTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;

/// <summary>
/// Compares the preservation baselines of the conformance runner move (architecture 9.5, move
/// <c>H2-conformance-core</c>), captured off-gate at the capture commit and embedded from
/// <c>testdata/harness-baselines/conformance/</c>, with fresh output: raw bytes through <see cref="GoldenComparer"/> for
/// the outcome and API files, containment for the test inventory. Marked <see cref="BaselineInfrastructureAttribute"/>
/// so its own methods never enter the inventory it checks.
/// </summary>
[TestClass]
[BaselineInfrastructure]
public sealed partial class HarnessBaselineTests
{
    /// <summary>The move this directory's provenance describes.</summary>
    public const string Move = "H2-conformance-core";

    /// <summary>Logical-name prefix of the embedded baseline directory.</summary>
    public const string ResourcePrefix = "harness-baselines/conformance/";

    /// <summary>The hand-written lines the API surface may gain through the move, and nothing else.</summary>
    public const string AdditionsFile = "conformance-api.additions.txt";

    /// <summary>The append-only provenance file of the directory.</summary>
    public const string MetaFile = "baselines.meta.json";

    private const string MetaSchema = "opanet-harness-baselines/v1";

    private static readonly Assembly TestAssembly = typeof(HarnessBaselineTests).Assembly;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public TestContext TestContext { get; set; } = null!;

    /// <summary>
    /// Gets a value indicating whether the runner types already live in <c>OpaNet.Conformance.Core</c>. Before the move
    /// the API surface must equal the baseline; after it, the baseline plus exactly the declared additions.
    /// </summary>
    private static bool RunnerMoved => typeof(ConformanceCorpus).Assembly != TestAssembly;

    [TestMethod]
    public void CompareOutcomes()
    {
        var expected = ReadBaseline(HarnessBaselineCapture.OutcomesFile);
        var actual = Utf8NoBom.GetBytes(HarnessBaselineCapture.DescribeOutcomes());

        var comparison = GoldenComparer.Compare(expected, actual, []);

        Assert.IsTrue(comparison.Match, $"{HarnessBaselineCapture.OutcomesFile} differs from the moved runner's outcomes: {comparison.Diff}");
    }

    [TestMethod]
    public void CompareApi()
    {
        var baseline = Utf8NoBom.GetString(ReadBaseline(HarnessBaselineCapture.ApiFile));
        var additions = Lines(Utf8NoBom.GetString(ReadBaseline(AdditionsFile)));
        Assert.IsTrue(additions.Count > 0, $"{AdditionsFile} declares no line.");
        var overlap = additions.Intersect(Lines(baseline), StringComparer.Ordinal).ToList();
        Assert.AreEqual(0, overlap.Count, $"{AdditionsFile} repeats baseline lines: {string.Join(" | ", overlap)}");

        var expected = RunnerMoved ? Join(Lines(baseline).Concat(additions)) : baseline;
        var actual = ApiSurface.Describe(DescribedTypes());

        var comparison = GoldenComparer.Compare(Utf8NoBom.GetBytes(expected), Utf8NoBom.GetBytes(actual), []);

        this.TestContext.WriteLine($"api.runnerMoved={RunnerMoved} api.additions={additions.Count}");
        Assert.IsTrue(
            comparison.Match,
            $"The public surface of the moved types is not {HarnessBaselineCapture.ApiFile}{(RunnerMoved ? $" plus exactly {AdditionsFile}" : string.Empty)}: {comparison.Diff}");
    }

    [TestMethod]
    public void InventoryContainsBaseline()
    {
        var baseline = Utf8NoBom.GetString(ReadBaseline(HarnessBaselineCapture.InventoryFile));
        var fresh = TestInventory.Describe(TestAssembly);

        foreach (var added in TestInventory.Added(baseline, fresh))
        {
            this.TestContext.WriteLine($"inventory.added={added}");
        }

        var missing = TestInventory.Missing(baseline, fresh);
        Assert.AreEqual(
            0,
            missing.Count,
            $"Original conformance tests are missing from {TestAssembly.GetName().Name} ({HarnessBaselineCapture.InventoryFile}):{Environment.NewLine}{string.Join(Environment.NewLine, missing)}");
    }

    [TestMethod]
    public void InfrastructureMarkerIsClosed()
    {
        var marked = TestInventory.InfrastructureTypes(TestAssembly).Select(t => t.FullName).ToList();

        CollectionAssert.AreEqual(
            new[] { typeof(HarnessBaselineCapture).FullName, typeof(HarnessBaselineTests).FullName },
            marked,
            $"[BaselineInfrastructure] may only mark the baseline machinery; marked: {string.Join(", ", marked)}");

        if (RunnerMoved)
        {
            var library = TestInventory.InfrastructureTypes(typeof(ConformanceCorpus).Assembly).Select(t => t.FullName).ToList();
            Assert.AreEqual(0, library.Count, $"The runner library marks types [BaselineInfrastructure]: {string.Join(", ", library)}");
        }
    }

    [TestMethod]
    public void MetaMatchesFiles()
    {
        using var meta = JsonDocument.Parse(ReadBaseline(MetaFile));
        var root = meta.RootElement;
        Assert.AreEqual(MetaSchema, root.GetProperty("schema").GetString(), "schema");
        Assert.AreEqual(Move, root.GetProperty("move").GetString(), "move");
        Assert.IsTrue(root.GetProperty("movedPaths").GetArrayLength() > 0, "movedPaths is empty");

        var problems = new List<string>();
        var listed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in root.GetProperty("entries").EnumerateArray())
        {
            var file = entry.GetProperty("file").GetString() ?? string.Empty;
            if (!listed.Add(file))
            {
                problems.Add($"{file}: listed twice");
                continue;
            }

            var commit = entry.GetProperty("capturedAtCommit").GetString() ?? string.Empty;
            if (!CommitId().IsMatch(commit))
            {
                problems.Add($"{file}: capturedAtCommit '{commit}' is not a full lowercase commit id");
            }

            var recorded = entry.GetProperty("sha256").GetString();
            var actual = Convert.ToHexStringLower(SHA256.HashData(ReadBaseline(file)));
            if (!string.Equals(recorded, actual, StringComparison.Ordinal))
            {
                problems.Add($"{file}: sha256 is {actual} but {MetaFile} records {recorded}");
            }
        }

        var embedded = TestAssembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal))
            .Select(n => n[ResourcePrefix.Length..])
            .Where(n => n is not MetaFile and not AdditionsFile);
        problems.AddRange(embedded.Where(n => !listed.Contains(n)).Order(StringComparer.Ordinal).Select(n => $"{n}: no {MetaFile} entry"));
        problems.AddRange(HarnessBaselineCapture.Files.Where(f => !listed.Contains(f)).Select(f => $"{f}: captured file has no {MetaFile} entry"));

        Assert.AreEqual(0, problems.Count, string.Join(Environment.NewLine, problems));
    }

    // The moved types, plus the declared ConformanceSource enum once the runner library defines it.
    private static IEnumerable<Type> DescribedTypes()
    {
        var source = typeof(ConformanceCorpus).Assembly.GetType("OpaNet.Conformance.ConformanceSource", throwOnError: false);
        return source is null ? HarnessBaselineCapture.MovedTypes : HarnessBaselineCapture.MovedTypes.Append(source);
    }

    private static byte[] ReadBaseline(string file)
    {
        using var stream = EmbeddedResources.Open(TestAssembly, ResourcePrefix + file);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static List<string> Lines(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();

    private static string Join(IEnumerable<string> lines)
    {
        var builder = new StringBuilder();
        foreach (var line in lines.Order(StringComparer.Ordinal))
        {
            builder.Append(line).Append('\n');
        }

        return builder.ToString();
    }

    [GeneratedRegex("^(?:[0-9a-f]{40}|[0-9a-f]{64})$", RegexOptions.CultureInvariant)]
    private static partial Regex CommitId();
}
