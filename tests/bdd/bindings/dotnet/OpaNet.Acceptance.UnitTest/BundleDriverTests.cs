// -----------------------------------------------------------------------
// <copyright file="BundleDriverTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Formats.Tar;
using System.IO.Compression;
using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Support;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 4.2: <c>bundle.write</c> and <c>bundle.read</c> over <c>OpaNet.Bundles</c> in the product load context: the
/// round trip on disk, the verbatim and raw entries, product errors as data, and the actions that fail loudly until
/// PG-21 (R-12).
/// </summary>
[TestClass]
public sealed class BundleDriverTests
{
    private const string TwoModules = """
        output: bundle.tar.gz
        files:
          authz/allow.rego: "package authz\nallow if input.admin\n"
          authz/deny.rego: "package authz\ndeny if input.banned\n"
          data.json: { authz: { admins: [alice] } }
          .manifest: { revision: r1, roots: [authz], rego_version: 1 }
        """;

    [TestMethod]
    [DataRow("targz", "bundle.tar.gz")]
    [DataRow("directory", "bundle")]
    public void WriteThenRead_ListsTheSameModulesAndData(string format, string output)
    {
        using var temp = new TempDirFixture();
        var run = Begin(temp);

        var written = Step(run, "bundle.write", TwoModules.Replace("bundle.tar.gz", output, StringComparison.Ordinal) + $"\nformat: {format}");
        var read = Step(run, "bundle.read", $"path: {output}");

        written.Keys.Should().Equal(CaptureBuilder.For("bundle.write").Keys);
        written.Value("path").Should().Be(Path.Combine(temp.Path, output));
        ((IEnumerable<object?>)written.Value("entries")!).Should().Equal(".manifest", "authz/allow.rego", "authz/deny.rego", "data.json");
        read.Value("ok").Should().Be(true);
        read.Keys.Should().NotContain("error");
        ((IEnumerable<object?>)read.Value("modules")!).Should().BeEquivalentTo(["authz/allow.rego", "authz/deny.rego"]);
        JsonText.Write(read.Value("data"), "data").Should().Be("""{"authz":{"admins":["alice"]}}""");
        var manifest = (OrderedMap)read.Value("manifest")!;
        manifest.Value("revision").Should().Be("r1");
        manifest.Value("rego_version").Should().Be(1L);
        ((IEnumerable<object?>)read.Value("warnings")!).Should().BeEmpty();
    }

    [TestMethod]
    public void Write_Source_PacksTheFolderThroughBundleWriter()
    {
        using var temp = new TempDirFixture();
        Directory.CreateDirectory(Path.Combine(temp.Path, "policy"));
        File.WriteAllText(Path.Combine(temp.Path, "policy", "authz.rego"), "package authz\nallow if true\n");
        var run = Begin(temp);

        var written = Step(run, "bundle.write", "output: out/bundle.tar.gz\nsource: policy");
        var read = Step(run, "bundle.read", "path: out/bundle.tar.gz");

        ((IEnumerable<object?>)written.Value("entries")!).Should().Equal(".manifest", "authz.rego", "data.json");
        ((IEnumerable<object?>)read.Value("modules")!).Should().Equal("authz.rego");
    }

    [TestMethod]
    public void Write_SameFilesTwice_IsByteIdentical()
    {
        using var temp = new TempDirFixture();
        var run = Begin(temp);

        Step(run, "bundle.write", TwoModules);
        var first = File.ReadAllBytes(Path.Combine(temp.Path, "bundle.tar.gz"));
        Step(run, "bundle.write", TwoModules);

        File.ReadAllBytes(Path.Combine(temp.Path, "bundle.tar.gz")).Should().Equal(first);
    }

    // A malformed bundle is written as given; the error the reader raises is the capture's error, not a failed step.
    [TestMethod]
    public void Read_RawEntriesWithABadManifest_CapturesTheProductError()
    {
        using var temp = new TempDirFixture();
        var run = Begin(temp);

        var written = Step(run, "bundle.write", """
            output: bad.tar.gz
            rawEntries:
              - { name: .manifest, content: "[1, 2]" }
              - { name: link.rego, content: /etc/passwd, type: symlink }
            """);
        var read = Step(run, "bundle.read", "path: bad.tar.gz");

        ((IEnumerable<object?>)written.Value("entries")!).Should().Equal(".manifest", "link.rego");
        using (var tar = new TarReader(new GZipStream(File.OpenRead(Path.Combine(temp.Path, "bad.tar.gz")), CompressionMode.Decompress)))
        {
            tar.GetNextEntry()!.EntryType.Should().Be(TarEntryType.RegularFile);
            tar.GetNextEntry()!.LinkName.Should().Be("/etc/passwd");
        }

        read.Value("ok").Should().Be(false);
        ((OrderedMap)read.Value("error")!).Value("code").Should().Be("opanet_invalid_bundle");
        ((IEnumerable<object?>)read.Value("modules")!).Should().BeEmpty();
        read.Value("manifest").Should().BeNull();
    }

    [TestMethod]
    [DataRow("bundle.sign", "path: b.tar.gz\nsigningKey: k.pem")]
    [DataRow("bundle.applyDelta", "base: b.tar.gz\ndelta: d.tar.gz")]
    [DataRow("bundle.read", "path: b.tar.gz\nverificationKey: k.pem")]
    [DataRow("bundle.read", "path: b.tar.gz\nverificationKey: k.pem\nskipVerify: false")]
    public void UnsupportedUntilPg21_FailsLoudlyWithoutACapture(string action, string yaml)
    {
        using var temp = new TempDirFixture();
        var run = Begin(temp);

        var act = () => Step(run, action, yaml);

        act.Should().Throw<ActionException>().Which.Message.Should().Be($"{action}: not supported by OpaNet yet (PG-21)");
        Directory.EnumerateFileSystemEntries(temp.Path).Should().BeEmpty();
    }

    [TestMethod]
    public void Read_VerificationKeyWithSkipVerify_ReadsTheBundle()
    {
        using var temp = new TempDirFixture();
        var run = Begin(temp);
        Step(run, "bundle.write", TwoModules);

        var read = Step(run, "bundle.read", "path: bundle.tar.gz\nverificationKey: k.pem\nskipVerify: true");

        read.Value("ok").Should().Be(true);
    }

    [TestMethod]
    public void Write_Files_GoesThroughBundleWriter()
    {
        using var temp = new TempDirFixture();
        var run = Begin(temp);

        var written = Step(run, "bundle.write", """
            output: b.tar.gz
            files:
              authz/allow.rego: "package authz\nallow if input.admin\n"
              authz/data.json: { admins: [alice] }
            """);

        // BundleWriter's shape, not the given one: a .manifest pinning the module's version and one root data.json.
        ((IEnumerable<object?>)written.Value("entries")!).Should().Equal(".manifest", "authz/allow.rego", "data.json");
        var archive = ReadArchive(Path.Combine(temp.Path, "b.tar.gz"));
        archive["data.json"].Should().Be("""{"authz":{"admins":["alice"]}}""");
        archive[".manifest"].Should().Contain("file_rego_versions").And.Contain("authz/allow.rego");
        archive["authz/allow.rego"].Should().Be("package authz\nallow if input.admin\n");
    }

    // Files BundleWriter cannot produce are fixtures written as given, so the case's read meets exactly them.
    [TestMethod]
    [DataRow("files: { authz/data.yaml: 'admins: [alice]' }", "authz/data.yaml")]
    [DataRow("files: { other/data.json: { a: 1 } }\nmanifest: { roots: [authz] }", ".manifest,other/data.json")]
    [DataRow("files: { a.rego: 'package a', README.md: hello }", "README.md,a.rego")]
    public void Write_FilesTheWriterCannotProduce_AreWrittenAsGiven(string files, string expected)
    {
        using var temp = new TempDirFixture();
        var run = Begin(temp);

        var written = Step(run, "bundle.write", "output: b.tar.gz\n" + files);

        ((IEnumerable<object?>)written.Value("entries")!).Should().Equal(expected.Split(','));
        ReadArchive(Path.Combine(temp.Path, "b.tar.gz")).Keys.Should().Equal(expected.Split(','));
    }

    // Validated even without a verificationKey, against a bundle that exists and reads.
    [TestMethod]
    public void Read_InvalidSkipVerify_FailsTheStep()
    {
        using var temp = new TempDirFixture();
        var run = Begin(temp);
        Step(run, "bundle.write", TwoModules);

        var act = () => Step(run, "bundle.read", "path: bundle.tar.gz\nskipVerify: not-a-boolean");

        act.Should().Throw<ActionException>().Which.Message.Should().Contain("skipVerify");
    }

    // case.end owns the workspace: after writes, a read the product rejects and successful reads, nothing holds a
    // file open, so the workspace is deleted and nothing leaks.
    [TestMethod]
    public void CaseEnd_AfterWritesAndReads_DeletesTheWorkspace()
    {
        using var root = new TempDirFixture();
        var run = FakeActionRequest.NewRun(root.Path);
        OpaNetActions.CaseBegin(FakeActionRequest.For("case.begin", string.Empty, run));
        var workspace = ((OrderedMap)OpaNetActions.FixtureWorkspace(FakeActionRequest.For("fixture.workspace", string.Empty, run))!).Text("path")!;

        Step(run, "bundle.write", TwoModules);
        Step(run, "bundle.write", TwoModules.Replace("bundle.tar.gz", "dir", StringComparison.Ordinal) + "\nformat: directory");
        Step(run, "bundle.write", "output: bad.tar.gz\nrawEntries: [{ name: .manifest, content: '[1]' }]");
        File.WriteAllText(Path.Combine(workspace, "corrupt.tar.gz"), "not a gzip stream");
        Step(run, "bundle.read", "path: bundle.tar.gz").Value("ok").Should().Be(true);
        Step(run, "bundle.read", "path: dir").Value("ok").Should().Be(true);
        Step(run, "bundle.read", "path: bad.tar.gz").Value("ok").Should().Be(false);
        Step(run, "bundle.read", "path: corrupt.tar.gz").Value("ok").Should().Be(false);
        foreach (var file in Directory.EnumerateFiles(workspace, "*", SearchOption.AllDirectories))
        {
            using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
            }
        }

        var end = (OrderedMap)OpaNetActions.CaseEnd(FakeActionRequest.For("case.end", string.Empty, run))!;

        Directory.Exists(workspace).Should().BeFalse();
        ((IEnumerable<object?>)end.Value("leaks")!).Should().BeEmpty();
    }

    // A product call that overran the step's budget is a timeout: never a pass, and never a product error recorded as
    // the verdict (FUZ-005's alias bomb reaches BundleReader through both actions).
    [TestMethod]
    [DataRow("bundle.write", "output: out.tar.gz\nfiles: { a.rego: 'package a' }")]
    [DataRow("bundle.write", "output: out.tar.gz\nfiles: { a.rego: 'package' }")]
    [DataRow("bundle.write", "output: out.tar.gz\nsource: policy")]
    [DataRow("bundle.read", "path: bundle.tar.gz")]
    [DataRow("bundle.read", "path: bad.tar.gz")]
    public void CancelledRequest_FailsAsTimedOutWithoutACapture(string action, string yaml)
    {
        using var temp = new TempDirFixture();
        Directory.CreateDirectory(Path.Combine(temp.Path, "policy"));
        File.WriteAllText(Path.Combine(temp.Path, "policy", "authz.rego"), "package authz\nallow if true\n");
        var run = Begin(temp);
        Step(run, "bundle.write", TwoModules);
        Step(run, "bundle.write", "output: bad.tar.gz\nrawEntries: [{ name: .manifest, content: '[1]' }]");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        OrderedMap? capture = null;

        var act = () => capture = Step(run, action, yaml, cancelled.Token);

        var failure = act.Should().Throw<ActionException>().Which;
        failure.Reason.Should().Be(ActionException.TimedOut("x").Reason);
        failure.Message.Should().Contain($"{action}: ").And.Contain("timed out");
        capture.Should().BeNull();
    }

    [TestMethod]
    [DataRow("bundle.write", "output: b.tar.gz", "one of 'source', 'files', 'manifest' or 'rawEntries' is required")]
    [DataRow("bundle.write", "output: b.tar.gz\nsource: src\nfiles: { a.rego: x }", "'source' cannot be combined")]
    [DataRow("bundle.write", "output: b.tar.gz\nrawEntries: [{ name: a }]\nmanifest: { roots: [] }", "'rawEntries' cannot be combined")]
    [DataRow("bundle.write", "output: b\nformat: directory\nrawEntries: [{ name: a }]", "it needs format: targz")]
    [DataRow("bundle.write", "output: b.tar.gz\nrawEntries: [{ name: a, type: fifo }]", "'rawEntries[0].type' is 'fifo'")]
    [DataRow("bundle.write", "output: b.tar.gz\nfiles: { .manifest: {} }\nmanifest: { roots: [] }", "both give the manifest")]
    [DataRow("bundle.write", "output: b\nformat: directory\nfiles: { ../x.rego: x }", "is outside the bundle folder")]
    [DataRow("bundle.write", "output: b.tar.gz\nsource: nowhere", "'source'")]
    [DataRow("bundle.read", "path: nowhere.tar.gz", "does not exist")]
    [DataRow("bundle.read", "path: nowhere.tar.gz\nskipVerify: not-a-boolean", "'skipVerify'")]
    [DataRow("bundle.read", "path: b.tar.gz\nsizeLimitBytes: 10", "not supported by OpaNet yet (PG-21)")]
    public void InvalidParameters_FailTheStep(string action, string yaml, string message)
    {
        using var temp = new TempDirFixture();
        var run = Begin(temp);

        var act = () => Step(run, action, yaml);

        act.Should().Throw<ActionException>().Which.Message.Should().Contain(message);
    }

    private static AcceptanceRun Begin(TempDirFixture temp)
    {
        var run = FakeActionRequest.NewRun();
        run.Begin(CaseKey.From(FakeActionRequest.For("case.begin", string.Empty, run))).AddWorkspace(temp.Path, _ => { });
        return run;
    }

    private static SortedDictionary<string, string> ReadArchive(string path)
    {
        var entries = new SortedDictionary<string, string>(StringComparer.Ordinal);
        using var tar = new TarReader(new GZipStream(File.OpenRead(path), CompressionMode.Decompress));
        while (tar.GetNextEntry() is { } entry)
        {
            using var reader = new StreamReader(entry.DataStream!);
            entries[entry.Name] = reader.ReadToEnd();
        }

        return entries;
    }

    private static OrderedMap Step(AcceptanceRun run, string action, string yaml, CancellationToken cancellation = default)
    {
        var request = FakeActionRequest.For(action, yaml, run, cancellation: cancellation);
        return (OrderedMap)(action switch
        {
            "bundle.write" => OpaNetActions.BundleWrite(request),
            "bundle.read" => OpaNetActions.BundleRead(request),
            "bundle.sign" => OpaNetActions.BundleSign(request),
            "bundle.applyDelta" => OpaNetActions.BundleApplyDelta(request),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
        })!;
    }
}
