// -----------------------------------------------------------------------
// <copyright file="bundle-reader-and-writerSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.bundles_and_cli;

using FluentAssertions;
using OpaNet.Rego;
using OpaNet.Rego.Bundles;
using OpaNet.Rego.Runtime;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>bundle-reader-and-writer.feature</c> (Stage 5.1). The in-process scenarios drive
/// <see cref="InMemoryBundleSource"/> and <see cref="TarGzBundleSource"/> over a <see cref="MemoryStream"/>; the
/// A11b scenario uses a real <see cref="TempDirFixture"/> directory (service:local-fs).
/// </summary>
[Binding]
public sealed class BundleReaderAndWriterSteps : IDisposable
{
    /// <summary>Compose-path root of the dedicated tmpfs; unset on the gate.</summary>
    public const string FsRootVariable = "OPANET_E2E_FS_ROOT";

    private readonly Dictionary<string, Bundle> loaded = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ResultSet> results = new(StringComparer.Ordinal);

    private List<KeyValuePair<string, string>>? files;
    private Bundle? original;
    private Bundle? roundTripped;
    private byte[]? archive;
    private TempDirFixture? temp;

    /// <inheritdoc/>
    public void Dispose() => this.temp?.Dispose();

    [Given(@"^an in-memory bundle with these files:$")]
    public void GivenAnInMemoryBundle(DataTable table) => this.files = ReadFiles(table);

    [Given(@"^the in-memory bundle is read with BundleReader$")]
    [When(@"^the in-memory bundle is read with BundleReader$")]
    public void WhenTheInMemoryBundleIsRead()
    {
        this.files.Should().NotBeNull("the in-memory bundle files must be declared first");
        this.original = BundleReader.Read(new InMemoryBundleSource(this.files!));
    }

    [Then(@"^the bundle has exactly (\d+) modules$")]
    public void ThenTheBundleHasModules(int count) => this.Original.Modules.Should().HaveCount(count);

    [Then(@"^the bundle module ""([^""]+)"" has effective Rego version (V1|V2)$")]
    public void ThenTheModuleHasVersion(string path, RegoVersion version) =>
        this.Original.Modules.Should().ContainSingle(m => m.Path == path, $"module '{path}' must be read exactly once")
            .Which.EffectiveVersion.Should().Be(version);

    [When(@"^the bundle is written with BundleWriter to a MemoryStream$")]
    public void WhenWrittenToMemoryStream()
    {
        using var stream = new MemoryStream();
        BundleWriter.Write(this.Original, stream);
        this.archive = stream.ToArray();
    }

    [When(@"^the MemoryStream is read back via TarGzBundleSource$")]
    public void WhenReadBackViaTarGz()
    {
        this.Archive.Should().NotBeEmpty();
        using var stream = new MemoryStream(this.Archive, writable: false);
        this.roundTripped = BundleReader.Read(new TarGzBundleSource(stream));
    }

    [Then(@"^the archive starts with the gzip magic bytes$")]
    public void ThenGzipMagic() => this.Archive.Take(2).Should().Equal((byte)0x1f, (byte)0x8b);

    [Then(@"^the round-tripped bundle has exactly (\d+) modules$")]
    public void ThenRoundTrippedModuleCount(int count) => this.RoundTripped.Modules.Should().HaveCount(count);

    [Then(@"^the round-tripped manifest equals the original manifest$")]
    public void ThenManifestEqual()
    {
        this.RoundTripped.Manifest.Should().BeEquivalentTo(this.Original.Manifest);
        this.RoundTripped.Manifest.Revision.Should().Be("r1");
        this.RoundTripped.Manifest.Roots.Should().Equal("authz");
        this.RoundTripped.Manifest.RegoVersion.Should().Be(RegoVersion.V2);
    }

    [Then(@"^the round-tripped data equals the original data$")]
    public void ThenDataEqual() =>
        RegoJson.ToJsonString(this.RoundTripped.Data).Should().Be(RegoJson.ToJsonString(this.Original.Data));

    [Then(@"^the round-tripped data is '([^']*)'$")]
    public void ThenDataIs(string json) => RegoJson.ToJsonString(this.RoundTripped.Data).Should().Be(json);

    [Then(@"^the round-tripped modules equal the original modules by path, version and text$")]
    public void ThenModulesEqual() =>
        this.RoundTripped.Modules.Select(m => (m.Path, m.EffectiveVersion, m.Text)).OrderBy(m => m.Path, StringComparer.Ordinal)
            .Should().Equal(this.Original.Modules.Select(m => (m.Path, m.EffectiveVersion, m.Text)).OrderBy(m => m.Path, StringComparer.Ordinal));

    [Then(@"^writing the same bundle twice produces byte-identical archives$")]
    public void ThenDeterministic()
    {
        using var second = new MemoryStream();
        BundleWriter.Write(this.Original, second);
        second.ToArray().Should().Equal(this.Archive);
    }

    [Given(@"^a TempDirFixture directory$")]
    public void GivenATempDir()
    {
        this.temp = new TempDirFixture();
        Directory.Exists(this.temp.Path).Should().BeTrue();

        // Compose path: TMPDIR points at the dedicated tmpfs, so the fixture must really live there.
        var fsRoot = Environment.GetEnvironmentVariable(FsRootVariable);
        if (!string.IsNullOrEmpty(fsRoot))
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(fsRoot)) + Path.DirectorySeparatorChar;
            Path.GetFullPath(this.temp.Path).Should().StartWith(root, $"{FsRootVariable} is set, so TempDirFixture must use it");
        }
    }

    [Given(@"^the bundle directory ""([^""]+)"" in it holds these files:$")]
    public void GivenTheBundleDirectory(string directory, DataTable table)
    {
        foreach (var file in ReadFiles(table))
        {
            this.Temp.WriteFile(directory + "/" + file.Key, file.Value);
        }
    }

    [Given(@"^the ""([^""]+)"" directory is written by BundleWriter to ""([^""]+)"" in the TempDirFixture directory$")]
    public void GivenTheArchiveIsWritten(string directory, string archiveName)
    {
        var bundle = BundleReader.Read(new DirectoryBundleSource(this.Temp.Combine(directory)));
        using (var stream = File.Create(this.Temp.Combine(archiveName)))
        {
            BundleWriter.Write(bundle, stream);
        }

        new FileInfo(this.Temp.Combine(archiveName)).Length.Should().BePositive();
    }

    [When(@"^the ""([^""]+)"" directory is loaded with DirectoryBundleSource$")]
    public void WhenDirectoryLoaded(string directory) =>
        this.loaded["directory"] = BundleReader.Read(new DirectoryBundleSource(this.Temp.Combine(directory)));

    [When(@"^""([^""]+)"" is loaded with TarGzBundleSource over File\.OpenRead$")]
    public void WhenArchiveLoaded(string archiveName) =>
        this.loaded["archive"] = BundleReader.Read(new TarGzBundleSource(File.OpenRead(this.Temp.Combine(archiveName))));

    [When(@"^""([^""]+)"" is evaluated against each loaded bundle with input '([^']*)'$")]
    public async Task WhenEvaluatedAgainstEach(string query, string input)
    {
        this.loaded.Keys.Should().BeEquivalentTo("directory", "archive");
        foreach (var (name, bundle) in this.loaded)
        {
            var prepared = new RegoEngineBuilder().AddBundle(bundle).Build().Prepare(query);
            this.results[name] = await prepared.EvaluateAsync(RegoJson.Parse(input));
        }
    }

    [Then(@"^both loaded bundles yield allowed = (true|false)$")]
    public void ThenBothAllowed(bool allowed)
    {
        this.results.Should().HaveCount(2);
        foreach (var (name, result) in this.results)
        {
            result.Allowed.Should().Be(allowed, $"the {name} bundle decides data.authz.allow");
        }
    }

    [Then(@"^both loaded bundles yield the same result set$")]
    public void ThenSameResultSet() =>
        Render(this.results["archive"]).Should().Equal(Render(this.results["directory"]));

    [Then(@"^disposing the TempDirFixture deletes its directory$")]
    public void ThenDisposeDeletes()
    {
        var path = this.Temp.Path;
        this.temp!.Dispose();
        Directory.Exists(path).Should().BeFalse();
    }

    private Bundle Original => this.original ?? throw new InvalidOperationException("No bundle has been read.");

    private Bundle RoundTripped => this.roundTripped ?? throw new InvalidOperationException("No bundle has been round-tripped.");

    private byte[] Archive => this.archive ?? throw new InvalidOperationException("No archive has been written.");

    private TempDirFixture Temp => this.temp ?? throw new InvalidOperationException("No TempDirFixture has been created.");

    private static List<KeyValuePair<string, string>> ReadFiles(DataTable table) =>
        table.Rows.Select(r => KeyValuePair.Create(r["path"], r["content"].Replace("\\n", "\n", StringComparison.Ordinal))).ToList();

    private static List<string> Render(ResultSet set) =>
        set.Results.SelectMany(r => r.Expressions.Select(e => RegoJson.ToJsonString(e.Value))).ToList();
}
