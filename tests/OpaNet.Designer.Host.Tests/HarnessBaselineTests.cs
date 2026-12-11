// -----------------------------------------------------------------------
// <copyright file="HarnessBaselineTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Designer.Host.Tests;

using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;
using OpaNet.TestFixtures.Designer;

/// <summary>
/// Compares the preservation baselines of the <see cref="DesignerHostFactory"/> move (architecture 9.5, move
/// <c>H4-designer-host-factory</c>), captured off-gate at the capture commit and embedded from
/// <c>testdata/harness-baselines/designer-host/</c>, with fresh output: raw bytes through <see cref="GoldenComparer"/> for
/// the behaviour and API files, the source file after replacing only its <c>namespace</c> line and normalising line
/// endings, and containment for the test inventory. Marked <see cref="BaselineInfrastructureAttribute"/> so its own
/// methods never enter the inventory it checks.
/// </summary>
[TestClass]
[BaselineInfrastructure]
public sealed partial class HarnessBaselineTests
{
    /// <summary>The move this directory's provenance describes.</summary>
    public const string Move = "H4-designer-host-factory";

    /// <summary>Logical-name prefix of the embedded baseline directory.</summary>
    public const string ResourcePrefix = "harness-baselines/designer-host/";

    /// <summary>The append-only provenance file of the directory.</summary>
    public const string MetaFile = "baselines.meta.json";

    /// <summary>The repository-relative path of the factory before the move, the only entry of <c>movedPaths</c>.</summary>
    public const string PreMoveSourcePath = "tests/OpaNet.Designer.Host.Tests/DesignerHostFactory.cs";

    /// <summary>The repository-relative path of the factory after the move.</summary>
    public const string MovedSourcePath = "tests/OpaNet.TestFixtures.Designer/DesignerHostFactory.cs";

    private const string MetaSchema = "opanet-harness-baselines/v1";

    private const string CaptureTest = "OpaNet.Designer.Host.Tests.HarnessBaselineCapture.CaptureDesignerHostFactoryBaselines";

    private static readonly Assembly TestAssembly = typeof(HarnessBaselineTests).Assembly;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public TestContext TestContext { get; set; } = null!;

    /// <summary>Gets a value indicating whether the factory already lives outside this test assembly (in <c>OpaNet.TestFixtures.Designer</c>).</summary>
    private static bool FactoryMoved => typeof(DesignerHostFactory).Assembly != TestAssembly;

    [TestMethod]
    public async Task CompareBehavior()
    {
        var expected = ReadBaseline(HarnessBaselineCapture.BehaviorFile);
        string text;
        using (var root = new TempDirFixture())
        {
            text = await DesignerHostBehaviorProbe.DescribeAsync(root.Path);
        }

        var comparison = GoldenComparer.Compare(expected, Utf8NoBom.GetBytes(text), []);

        Assert.IsTrue(comparison.Match, $"{HarnessBaselineCapture.BehaviorFile} differs from the probe of the {(FactoryMoved ? "moved" : "unmoved")} factory: {comparison.Diff}");
    }

    [TestMethod]
    public void CompareApi()
    {
        var expected = ReadBaseline(HarnessBaselineCapture.ApiFile);
        var actual = Utf8NoBom.GetBytes(HarnessBaselineCapture.DescribeApi(HarnessBaselineCapture.ExposedTypes(typeof(DesignerHostFactory))));

        var comparison = GoldenComparer.Compare(expected, actual, []);

        Assert.IsTrue(comparison.Match, $"The public surface of the {(FactoryMoved ? "moved" : "unmoved")} factory is not {HarnessBaselineCapture.ApiFile}: {comparison.Diff}");
    }

    [TestMethod]
    public void CompareSource()
    {
        var expectedText = Utf8NoBom.GetString(ReadBaseline(HarnessBaselineCapture.SourceFile));
        var relative = FactoryMoved ? MovedSourcePath : PreMoveSourcePath;
        if (FactoryMoved)
        {
            Assert.AreEqual(MovedSourcePath, HarnessBaselineCapture.CurrentSourcePath, "the live capture reads the moved factory source");
        }

        var actualText = Utf8NoBom.GetString(File.ReadAllBytes(RepositoryFile(relative)));

        var expectedLine = SingleNamespaceLine(expectedText, HarnessBaselineCapture.SourceFile);
        var actualLine = SingleNamespaceLine(actualText, relative);
        Assert.AreEqual(
            $"namespace {typeof(DesignerHostFactory).Namespace};",
            actualLine.Value,
            $"The namespace line of {relative} does not declare the namespace of the compiled {nameof(DesignerHostFactory)}.");

        // Only the namespace line is replaced; every other byte, the copyright header and usings included, must match.
        var replaced = string.Concat(actualText.AsSpan(0, actualLine.Index), expectedLine.Value, actualText.AsSpan(actualLine.Index + actualLine.Length));
        var comparison = GoldenComparer.Compare(Utf8NoBom.GetBytes(expectedText), Utf8NoBom.GetBytes(replaced), [GoldenNormalization.Newlines]);

        this.TestContext.WriteLine($"source.path={relative} source.namespace={actualLine.Value}");
        Assert.IsTrue(comparison.Match, $"{relative} differs from {HarnessBaselineCapture.SourceFile} by more than its namespace line: {comparison.Diff}");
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
            $"Original designer host tests are missing from {TestAssembly.GetName().Name} ({HarnessBaselineCapture.InventoryFile}):{Environment.NewLine}{string.Join(Environment.NewLine, missing)}");
    }

    [TestMethod]
    public void InfrastructureMarkerIsClosed()
    {
        var marked = TestInventory.InfrastructureTypes(TestAssembly).Select(t => t.FullName).ToList();

        CollectionAssert.AreEqual(
            new[] { typeof(HarnessBaselineCapture).FullName, typeof(HarnessBaselineTests).FullName },
            marked,
            $"[BaselineInfrastructure] may only mark the baseline machinery; marked: {string.Join(", ", marked)}");

        if (FactoryMoved)
        {
            var library = TestInventory.InfrastructureTypes(typeof(DesignerHostFactory).Assembly).Select(t => t.FullName).ToList();
            Assert.AreEqual(0, library.Count, $"The factory's library marks types [BaselineInfrastructure]: {string.Join(", ", library)}");
        }
    }

    [TestMethod]
    public void MetaMatchesFiles()
    {
        using var meta = JsonDocument.Parse(ReadBaseline(MetaFile));
        var root = meta.RootElement;
        Assert.AreEqual(MetaSchema, root.GetProperty("schema").GetString(), "schema");
        Assert.AreEqual(Move, root.GetProperty("move").GetString(), "move");
        CollectionAssert.AreEqual(
            new[] { PreMoveSourcePath },
            root.GetProperty("movedPaths").EnumerateArray().Select(p => p.GetString()).ToArray(),
            "movedPaths");
        Assert.AreEqual(PreMoveSourcePath, HarnessBaselineCapture.MovedSourcePath, "the capture keeps the pre-move provenance path that movedPaths records");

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

            var captureTest = entry.GetProperty("captureTest").GetString();
            if (!string.Equals(captureTest, CaptureTest, StringComparison.Ordinal))
            {
                problems.Add($"{file}: captureTest is '{captureTest}', not {CaptureTest}");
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
            .Where(n => n is not MetaFile);
        problems.AddRange(embedded.Where(n => !listed.Contains(n)).Order(StringComparer.Ordinal).Select(n => $"{n}: no {MetaFile} entry"));
        problems.AddRange(HarnessBaselineCapture.Files.Where(f => !listed.Contains(f)).Select(f => $"{f}: captured file has no {MetaFile} entry"));

        Assert.AreEqual(0, problems.Count, string.Join(Environment.NewLine, problems));
    }

    private static byte[] ReadBaseline(string file)
    {
        using var stream = EmbeddedResources.Open(TestAssembly, ResourcePrefix + file);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    // The absolute path of a repository-relative file in the checkout this assembly was built from (the nearest
    // ancestor of the test output directory that holds OpaNet.sln).
    private static string RepositoryFile(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "OpaNet.sln")))
            {
                var path = Path.Combine([dir.FullName, .. relative.Split('/')]);
                Assert.IsTrue(File.Exists(path), $"{relative} is missing under {dir.FullName}.");
                return path;
            }
        }

        Assert.Fail($"No OpaNet.sln above {AppContext.BaseDirectory}; the source comparison must run from a repository checkout.");
        return string.Empty;
    }

    private static Match SingleNamespaceLine(string text, string name)
    {
        var matches = NamespaceLine().Matches(text);
        Assert.AreEqual(1, matches.Count, $"{name} must declare exactly one file-scoped namespace line.");
        return matches[0];
    }

    [GeneratedRegex("^(?:[0-9a-f]{40}|[0-9a-f]{64})$", RegexOptions.CultureInvariant)]
    private static partial Regex CommitId();

    // A file-scoped namespace line, without its line end (a CRLF file keeps the \r out of the match).
    [GeneratedRegex(@"^namespace [^\r\n]*;(?=\r?$)", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex NamespaceLine();
}
