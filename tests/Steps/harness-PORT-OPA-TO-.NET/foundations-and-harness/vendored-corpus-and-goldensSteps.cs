// -----------------------------------------------------------------------
// <copyright file="vendored-corpus-and-goldensSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.foundations_and_harness;

using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>vendored-corpus-and-goldens.feature</c> (Stage 1.2). The corpus, capabilities and
/// goldens are compiled into this assembly by <c>testdata/opa-1.23.0/Embedded.props</c>; every step reads them
/// through <see cref="EmbeddedCorpus"/> / <see cref="GoldenSet"/> in memory, with no file-system access.
/// </summary>
[Binding]
public sealed class VendoredCorpusAndGoldensSteps
{
    private static readonly Assembly TestAssembly = typeof(VendoredCorpusAndGoldensSteps).Assembly;

    private readonly IReqnrollOutputHelper output;

    private byte[]? archiveBytes;
    private IReadOnlyDictionary<string, byte[]>? corpus;
    private string? loggedCountLine;

    private byte[]? capabilitiesBytes;
    private CapabilitiesDocument? capabilities;

    private GoldenSet? goldenSet;
    private Exception? staleFailure;
    private bool staleCheckRan;

    public VendoredCorpusAndGoldensSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    // ---------------- corpus integrity ----------------
    [Given(@"^the embedded corpus archive ""([^""]+)""$")]
    public void GivenTheEmbeddedCorpusArchive(string name)
    {
        this.archiveBytes = EmbeddedCorpus.ReadBytes(TestAssembly, EmbeddedCorpus.ResourcePrefix + name);
        this.archiveBytes.Should().NotBeEmpty();
    }

    // Load() reads Assembly.GetCallingAssembly(); in Release the JIT would otherwise inline this step into Reqnroll's
    // dynamic-method invoker, making the caller 'Anonymously Hosted DynamicMethods Assembly' instead of this one.
    [When(@"^EmbeddedCorpus\.Load\(\) runs$")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void WhenEmbeddedCorpusLoadRuns()
    {
        this.corpus = EmbeddedCorpus.Load();
        this.loggedCountLine = $"corpus.entry_count={this.corpus.Count}";
        this.output.WriteLine(this.loggedCountLine);
        Console.WriteLine(this.loggedCountLine);
    }

    [Then(@"^it yields (\d+) entries$")]
    public void ThenItYieldsEntries(int expected)
    {
        this.corpus.Should().NotBeNull().And.HaveCount(expected);
    }

    [Then(@"^every corpus entry name ends with ""([^""]+)"" and has content$")]
    public void ThenEveryCorpusEntryNameEndsWithAndHasContent(string suffix)
    {
        this.corpus!.Keys.Should().OnlyContain(k => k.EndsWith(suffix, StringComparison.Ordinal));
        this.corpus.Values.Should().OnlyContain(v => v.Length > 0);
        this.corpus.Keys.Should().BeInAscendingOrder(StringComparer.Ordinal);
    }

    [Then(@"^the archive SHA-256 equals the ""([^""]+)"" recorded in SOURCE\.txt$")]
    public void ThenTheArchiveShaEqualsSourceTxt(string key)
    {
        var source = EmbeddedCorpus.ReadSource(TestAssembly);
        source.Should().ContainKey(key);
        EmbeddedCorpus.Sha256Hex(this.archiveBytes).Should().Be(source[key]);
    }

    [Then(@"^SOURCE\.txt records ""([^""]+)"" as (\d+)$")]
    public void ThenSourceTxtRecords(string key, int expected)
    {
        var source = EmbeddedCorpus.ReadSource(TestAssembly);
        source[key].Should().Be(expected.ToString(CultureInfo.InvariantCulture));
        source[key].Should().Be(this.corpus!.Count.ToString(CultureInfo.InvariantCulture));
    }

    [Then(@"^SOURCE\.txt records ""([^""]+)"" as ""([^""]+)""$")]
    public void ThenSourceTxtRecordsText(string key, string expected)
    {
        EmbeddedCorpus.ReadSource(TestAssembly).Should().ContainKey(key).WhoseValue.Should().Be(expected);
    }

    [Then(@"^SOURCE\.txt records ""([^""]+)"" starting with ""([^""]+)""$")]
    public void ThenSourceTxtRecordsStartingWith(string key, string prefix)
    {
        EmbeddedCorpus.ReadSource(TestAssembly).Should().ContainKey(key).WhoseValue.Should().StartWith(prefix);
    }

    [Then(@"^the corpus entry count is written to the test log$")]
    public void ThenTheCorpusEntryCountIsWrittenToTheTestLog()
    {
        this.loggedCountLine.Should().Be($"corpus.entry_count={this.corpus!.Count}");
    }

    // ---------------- pinned capabilities ----------------
    [Given(@"^the embedded ""capabilities\.json""$")]
    public void GivenTheEmbeddedCapabilitiesJson()
    {
        this.capabilitiesBytes = EmbeddedCorpus.ReadBytes(TestAssembly, EmbeddedCorpus.CapabilitiesResource);
        this.capabilitiesBytes.Should().NotBeEmpty();
    }

    [When(@"^the capabilities document is deserialized$")]
    public void WhenTheCapabilitiesDocumentIsDeserialized()
    {
        this.capabilities = JsonSerializer.Deserialize<CapabilitiesDocument>(this.capabilitiesBytes);
        this.capabilities.Should().NotBeNull();
    }

    [Then(@"^it lists (\d+) builtins with unique names$")]
    public void ThenItListsBuiltinsWithUniqueNames(int expected)
    {
        var names = this.capabilities!.Builtins.Select(b => b.Name).ToList();
        names.Should().HaveCount(expected).And.OnlyHaveUniqueItems().And.OnlyContain(n => !string.IsNullOrEmpty(n));
    }

    [Then(@"^its features are exactly$")]
    public void ThenItsFeaturesAreExactly(DataTable table)
    {
        var expected = table.Rows.Select(r => r["Feature"]).ToList();
        this.capabilities!.Features.Should().HaveCount(expected.Count).And.BeEquivalentTo(expected);
    }

    [Then(@"^the capabilities SHA-256 equals the ""([^""]+)"" recorded in SOURCE\.txt$")]
    public void ThenTheCapabilitiesShaEqualsSourceTxt(string key)
    {
        var source = EmbeddedCorpus.ReadSource(TestAssembly);
        EmbeddedCorpus.Sha256Hex(this.capabilitiesBytes).Should().Be(source[key]);
    }

    // ---------------- stale golden detection ----------------
    [Given(@"^the embedded ""([^""]+)"" goldens with their sidecar$")]
    public void GivenTheEmbeddedGoldensWithTheirSidecar(string kind)
    {
        this.goldenSet = GoldenSet.Load(TestAssembly, kind);
        this.goldenSet.Sidecar.Kind.Should().Be(kind);
        this.goldenSet.Sidecar.InputRoot.Should().Be(GoldenSidecar.CorpusInputRoot);
        this.goldenSet.Goldens.Should().NotBeEmpty();
    }

    [Given(@"^the corpus input ""([^""]+)"" is recorded in the sidecar$")]
    public void GivenTheCorpusInputIsRecordedInTheSidecar(string input)
    {
        this.goldenSet!.Inputs.Should().ContainKey(input);
        this.goldenSet.Sidecar.Inputs.Should().ContainKey(input);
        this.goldenSet.Sidecar.Inputs[input].Should().Be(EmbeddedCorpus.Sha256Hex(this.goldenSet.Inputs[input]));
    }

    [When(@"^the sidecar SHA-256 is replaced with zeros for ""([^""]+)""$")]
    public void WhenTheSidecarShaIsReplacedWithZeros(string input)
    {
        var set = this.goldenSet!;
        var inputs = new Dictionary<string, string>(set.Sidecar.Inputs, StringComparer.Ordinal) { [input] = new string('0', 64) };
        this.goldenSet = set with { Sidecar = set.Sidecar with { Inputs = inputs } };
    }

    [When(@"^a byte is appended to the corpus input for ""([^""]+)""$")]
    public void WhenAByteIsAppendedToTheCorpusInput(string input)
    {
        var set = this.goldenSet!;
        var inputs = set.Inputs.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        inputs[input] = [.. inputs[input], (byte)'\n'];
        this.goldenSet = set with { Inputs = inputs };
    }

    [When(@"^the stale golden check runs$")]
    public void WhenTheStaleGoldenCheckRuns()
    {
        try
        {
            this.goldenSet!.AssertNotStale();
        }
        catch (Exception ex)
        {
            this.staleFailure = ex;
        }

        this.staleCheckRan = true;
    }

    [Then(@"^the stale golden check fails naming ""([^""]+)""$")]
    public void ThenTheStaleGoldenCheckFailsNaming(string input)
    {
        this.staleCheckRan.Should().BeTrue();
        this.staleFailure.Should().BeOfType<AssertFailedException>()
            .Which.Message.Should().Contain($"{input}: input SHA-256 is")
            .And.Contain("scripts/regen-goldens.ps1");
    }

    [Then(@"^the failure names no other corpus input$")]
    public void ThenTheFailureNamesNoOtherCorpusInput()
    {
        this.staleFailure!.Message.Should().Contain("(1 problem(s))");
    }

    [Then(@"^the stale golden check passes$")]
    public void ThenTheStaleGoldenCheckPasses()
    {
        this.staleCheckRan.Should().BeTrue();
        this.staleFailure.Should().BeNull();
    }

    [Then(@"^the sidecar records the SHA-256 of every corpus input$")]
    public void ThenTheSidecarRecordsTheShaOfEveryCorpusInput()
    {
        var set = this.goldenSet!;
        set.Sidecar.Inputs.Keys.Should().BeEquivalentTo(EmbeddedCorpus.Load(TestAssembly).Keys);
        set.Sidecar.Opa.Should().Be(EmbeddedCorpus.OpaVersion);
    }

    private sealed record CapabilitiesDocument
    {
        [JsonPropertyName("builtins")]
        public required IReadOnlyList<CapabilitiesBuiltin> Builtins { get; init; }

        [JsonPropertyName("features")]
        public required IReadOnlyList<string> Features { get; init; }
    }

    private sealed record CapabilitiesBuiltin
    {
        [JsonPropertyName("name")]
        public required string Name { get; init; }
    }
}
