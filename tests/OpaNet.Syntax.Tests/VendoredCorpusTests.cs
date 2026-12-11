// -----------------------------------------------------------------------
// <copyright file="VendoredCorpusTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Syntax.Tests;

using System.Formats.Tar;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;

/// <summary>
/// The vendored OPA 1.23.0 corpus and capabilities (D3, C-1) are read from embedded bytes only
/// (E2E-P1-04, E2E-P1-05).
/// </summary>
[TestClass]
public sealed class VendoredCorpusTests
{
    private const int ExpectedCorpusEntries = 1208;

    private const string LicenseResource = EmbeddedCorpus.ResourcePrefix + "LICENSE";

    private static readonly Assembly TestAssembly = typeof(VendoredCorpusTests).Assembly;

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void Load_YieldsEveryCorpusYamlEntry_AndLogsTheCount()
    {
        var corpus = EmbeddedCorpus.Load();

        this.TestContext.WriteLine($"corpus.entry_count={corpus.Count}");
        corpus.Should().HaveCount(ExpectedCorpusEntries);
        corpus.Keys.Should().OnlyContain(k => k.EndsWith(".yaml", StringComparison.Ordinal));
        corpus.Keys.Should().BeInAscendingOrder(StringComparer.Ordinal);
        corpus.Should().ContainKey("logic_operators/rego_v2_import.yaml");
        corpus.Values.Should().OnlyContain(v => v.Length > 0);
    }

    [TestMethod]
    public void Archive_MatchesSourceTxt_TagCommitHashAndCount()
    {
        var source = EmbeddedCorpus.ReadSource(TestAssembly);
        var archive = EmbeddedCorpus.ReadBytes(TestAssembly, EmbeddedCorpus.CasesResource);

        source["tag"].Should().Be("v1.23.0");
        source["commit"].Should().StartWith("7c0ba9d");
        source["corpus_path"].Should().Be("v1/test/cases/testdata/v1");
        source["corpus_entries"].Should().Be(ExpectedCorpusEntries.ToString(System.Globalization.CultureInfo.InvariantCulture));
        EmbeddedCorpus.Sha256Hex(archive).Should().Be(source["archive_sha256"]);
    }

    [TestMethod]
    [DataRow(EmbeddedCorpus.CapabilitiesResource, "capabilities.json_sha256")]
    [DataRow(EmbeddedCorpus.BuiltinMetadataResource, "builtin_metadata.json_sha256")]
    [DataRow(LicenseResource, "LICENSE_sha256")]
    public void VendoredFile_MatchesSourceTxtHash(string resource, string key)
    {
        var source = EmbeddedCorpus.ReadSource(TestAssembly);

        EmbeddedCorpus.Sha256Hex(EmbeddedCorpus.ReadBytes(TestAssembly, resource)).Should().Be(source[key]);
    }

    [TestMethod]
    public void SourceTxt_EveryRecordedFileHash_IsEnforced()
    {
        var source = EmbeddedCorpus.ReadSource(TestAssembly);
        var fileKeys = source.Keys
            .Where(k => k.EndsWith("_sha256", StringComparison.Ordinal) && k != "archive_sha256")
            .ToList();

        fileKeys.Should().BeEquivalentTo(
        [
            "capabilities.json_sha256", "builtin_metadata.json_sha256", "LICENSE_sha256",
            "compilecases/imports/test-imports-rego-v2.yaml_sha256",
            "compilecases/print/test-print-undeclared-var.yaml_sha256",
            "compilecases/safety/test-safety-unsafe-var-cascade.yaml_sha256",
            "compilecases/safety/test-safety-unsafe-var-shared-lines.yaml_sha256",
            "compilecases/safety/test-safety-unsafe-var.yaml_sha256",
            "scheduler/scheduler_test.go_sha256",
            "scheduler/testdata/data_10nodes_30pods.json_sha256",
        ]);

        // LoadDirectory normalizes the '\' that %(RecursiveDir) puts into logical names on Windows.
        var embedded = EmbeddedCorpus.LoadDirectory(TestAssembly, EmbeddedCorpus.ResourcePrefix);
        foreach (var key in fileKeys)
        {
            embedded.Should().ContainKey(key[..^"_sha256".Length], key);
            EmbeddedCorpus.Sha256Hex(embedded[key[..^"_sha256".Length]]).Should().Be(source[key], key);
        }
    }

    [TestMethod]
    public void SourceTxt_RecordsTheVendoredCompileCasesAndScheduler()
    {
        var source = EmbeddedCorpus.ReadSource(TestAssembly);
        var compileCases = EmbeddedCorpus.LoadDirectory(TestAssembly, EmbeddedCorpus.ResourcePrefix + "compilecases/");

        source["compilecases_path"].Should().Be("v1/test/compilecases/testdata/v1");
        source["scheduler_path"].Should().Be("v1/test/scheduler");
        compileCases.Should().HaveCount(int.Parse(source["compilecases_entries"], System.Globalization.CultureInfo.InvariantCulture));
        compileCases.Keys.Should().OnlyContain(k => k.EndsWith(".yaml", StringComparison.Ordinal));
    }

    [TestMethod]
    public void Capabilities_List207Builtins_AndExactlyThePinnedFeatures()
    {
        using var document = JsonDocument.Parse(EmbeddedCorpus.ReadBytes(TestAssembly, EmbeddedCorpus.CapabilitiesResource));
        var root = document.RootElement;

        var builtins = root.GetProperty("builtins").EnumerateArray().Select(b => b.GetProperty("name").GetString()!).ToList();
        var features = root.GetProperty("features").EnumerateArray().Select(f => f.GetString()!).ToList();

        builtins.Should().HaveCount(207).And.OnlyHaveUniqueItems();
        features.Should().BeEquivalentTo(["keywords_in_refs", "rego_v1", "rego_v2", "rego_v2_import", "template_strings"]);
        features.Should().HaveCount(5);
    }

    [TestMethod]
    public void ParseSource_RejectsRepeatedKeysAndMalformedLines()
    {
        EmbeddedCorpus.ParseSource("# c\n\ntag: v1\r\ncommit: abc\n").Should()
            .Equal(new Dictionary<string, string> { ["tag"] = "v1", ["commit"] = "abc" });
        FluentActions.Invoking(() => EmbeddedCorpus.ParseSource("tag: a\ntag: b\n")).Should().Throw<FormatException>().WithMessage("*tag*");
        FluentActions.Invoking(() => EmbeddedCorpus.ParseSource("no separator\n")).Should().Throw<FormatException>();
    }

    [TestMethod]
    public void ReadArchive_SkipsDirectories_NormalizesDotSlash_AndSortsOrdinally()
    {
        var archive = BuildArchive(
            (TarEntryType.Directory, "./b/", null),
            (TarEntryType.RegularFile, "./b/z.yaml", "z"),
            (TarEntryType.RegularFile, "B.yaml", "upper"),
            (TarEntryType.RegularFile, "a.yaml", string.Empty));

        var entries = EmbeddedCorpus.ReadArchive(new MemoryStream(archive));

        entries.Keys.Should().Equal("B.yaml", "a.yaml", "b/z.yaml");
        EmbeddedCorpus.Text(entries["b/z.yaml"]).Should().Be("z");
        entries["a.yaml"].Should().BeEmpty();
    }

    [TestMethod]
    [DataRow("../escape.yaml")]
    [DataRow("a/../../escape.yaml")]
    [DataRow("/abs.yaml")]
    [DataRow("a//b.yaml")]
    public void ReadArchive_RejectsUnsafeEntryNames(string name)
    {
        var archive = BuildArchive((TarEntryType.RegularFile, name, "x"));

        FluentActions.Invoking(() => EmbeddedCorpus.ReadArchive(new MemoryStream(archive)))
            .Should().Throw<InvalidDataException>().WithMessage($"*{name}*");
    }

    [TestMethod]
    public void ReadArchive_RejectsDuplicateNamesAfterNormalization()
    {
        var archive = BuildArchive((TarEntryType.RegularFile, "a.yaml", "1"), (TarEntryType.RegularFile, "./a.yaml", "2"));

        FluentActions.Invoking(() => EmbeddedCorpus.ReadArchive(new MemoryStream(archive)))
            .Should().Throw<InvalidDataException>().WithMessage("*duplicate*a.yaml*");
    }

    [TestMethod]
    public void ReadArchive_RejectsLinks()
    {
        var archive = BuildArchive((TarEntryType.SymbolicLink, "link.yaml", null));

        FluentActions.Invoking(() => EmbeddedCorpus.ReadArchive(new MemoryStream(archive)))
            .Should().Throw<InvalidDataException>().WithMessage("*link.yaml*SymbolicLink*");
    }

    [TestMethod]
    public void Load_ReturnsIndependentCopies()
    {
        var first = EmbeddedCorpus.Load(TestAssembly);
        var key = first.Keys.First();
        var original = first[key][0];
        first[key][0] ^= 0xFF;

        EmbeddedCorpus.Load(TestAssembly)[key][0].Should().Be(original);
    }

    private static byte[] BuildArchive(params (TarEntryType Type, string Name, string? Content)[] entries)
    {
        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
        using (var writer = new TarWriter(gzip, TarEntryFormat.Pax, leaveOpen: true))
        {
            foreach (var (type, name, content) in entries)
            {
                var entry = new PaxTarEntry(type, name);
                if (type == TarEntryType.SymbolicLink)
                {
                    entry.LinkName = "target.yaml";
                }

                if (content is not null)
                {
                    entry.DataStream = new MemoryStream(Encoding.UTF8.GetBytes(content));
                }

                writer.WriteEntry(entry);
            }
        }

        return buffer.ToArray();
    }
}
