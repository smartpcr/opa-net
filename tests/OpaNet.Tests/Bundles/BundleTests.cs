// -----------------------------------------------------------------------
// <copyright file="BundleTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Tests.Bundles;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.Bundles;
using OpaNet.Rego.Runtime;
using OpaNet.TestFixtures;

/// <summary>Stage 5.1 bundle reader and writer: A11a (in-process) and A11b (service:local-fs).</summary>
[TestClass]
public sealed class BundleTests
{
    private const string AuthzPolicy = """
        package authz

        allow if input.user.admin
        allow if "alice" in data.authz.admins
        """;

    private const string Manifest = """{"revision":"r1","roots":["authz"],"rego_version":2}""";

    [TestMethod]
    [DataRow("""{"rego_version":1,"file_rego_versions":{"v2/*.rego":2}}""", "v2/a.rego", false, RegoVersion.V2)]
    [DataRow("""{"rego_version":1,"file_rego_versions":{"v2/*.rego":2}}""", "b.rego", false, RegoVersion.V1)]
    [DataRow("{}", "c.rego", true, RegoVersion.V2)]
    [DataRow("{}", "d.rego", false, RegoVersion.V2)]
    [DataRow("""{"rego_version":1}""", "e.rego", true, RegoVersion.V2)]
    public void Read_EffectiveVersion_FollowsPrecedence(string manifest, string path, bool importV2, RegoVersion expected)
    {
        var source = Files((".manifest", manifest), (path, "package p\n" + (importV2 ? "import rego.v2\n" : string.Empty) + "x := 1\n"));

        var bundle = BundleReader.Read(source);

        bundle.Modules.Should().ContainSingle().Which.EffectiveVersion.Should().Be(expected);
    }

    [TestMethod]
    public void Read_FileGlob_WinsOverEngineDefault()
    {
        var source = Files((".manifest", """{"file_rego_versions":{"legacy/**":1}}"""), ("legacy/x/a.rego", "package a\nx := 1\n"));

        BundleReader.Read(source).Modules[0].EffectiveVersion.Should().Be(RegoVersion.V1);
    }

    [TestMethod]
    public void TarGz_RoundTripsInMemory_AndWritesDeterministically()
    {
        var original = BundleReader.Read(Files(
            (".manifest", Manifest),
            ("authz/authz.rego", AuthzPolicy),
            ("authz/helpers/h.rego", "package authz.helpers\n\nyes := true\n"),
            ("authz/data.json", """{"admins":["alice"]}""")));
        using var first = new MemoryStream();
        using var second = new MemoryStream();

        BundleWriter.Write(original, first);
        BundleWriter.Write(original, second);
        first.Position = 0;
        var copy = BundleReader.Read(new TarGzBundleSource(first, leaveOpen: true));

        copy.Manifest.Should().BeEquivalentTo(original.Manifest);
        RegoJson.ToJsonString(copy.Data).Should().Be(RegoJson.ToJsonString(original.Data))
            .And.Be("""{"authz":{"admins":["alice"]}}""");
        copy.Modules.Select(m => (m.Path, m.EffectiveVersion, m.Text))
            .Should().Equal(original.Modules.Select(m => (m.Path, m.EffectiveVersion, m.Text)));
        second.ToArray().Should().Equal(first.ToArray());
    }

    [TestMethod]
    public void Read_DataOutsideRoots_IsRejected()
    {
        var source = Files((".manifest", """{"roots":["authz"]}"""), ("other/data.json", """{"x":1}"""));

        var act = () => BundleReader.Read(source);

        act.Should().Throw<RegoBundleException>()
            .Where(e => e.Code == RegoBundleException.InvalidBundleCode)
            .WithMessage("*[authz]*'/other'*");
    }

    [TestMethod]
    public void Read_PackageOutsideRoots_IsRejected()
    {
        var source = Files((".manifest", """{"roots":["authz"]}"""), ("x.rego", "package other\nx := 1\n"));

        var act = () => BundleReader.Read(source);

        act.Should().Throw<RegoBundleException>().WithMessage("*'package other'*'x.rego'*");
    }

    [TestMethod]
    public void Read_OverlappingRoots_AreRejected()
    {
        var act = () => BundleReader.Read(Files((".manifest", """{"roots":["a","a/b"]}""")));

        act.Should().Throw<RegoBundleException>().WithMessage("*overlapped roots*");
    }

    [TestMethod]
    public async Task AddBundle_DataYaml_MergesLikeJson()
    {
        var bundle = BundleReader.Read(Files(("authz/data.yaml", "admins: [alice]\nlimit: 3\n"), ("authz/policy.rego", AuthzPolicy)));

        var engine = new RegoEngineBuilder().AddBundle(bundle).Build();
        var result = await engine.Prepare("data.authz.admins").EvaluateAsync((RegoValue?)null);

        RegoJson.ToJsonString(result.Results[0].Expressions[0].Value).Should().Be("""["alice"]""");
        RegoJson.ToJsonString(bundle.Data).Should().Be("""{"authz":{"admins":["alice"],"limit":3}}""");
    }

    [TestMethod]
    public async Task AddBundle_CompilesModulesAtTheirEffectiveVersion()
    {
        // `and` is an identifier at V1 but an operator at V2, so this only compiles at the bundle's V1.
        var bundle = BundleReader.Read(Files((".manifest", """{"rego_version":1}"""), ("v1.rego", "package v1\n\nx if {\n\tand := 1\n\tand == 1\n}\n")));

        var engine = new RegoEngineBuilder().AddBundle(bundle).Build();
        var result = await engine.Prepare("data.v1.x").EvaluateAsync((RegoValue?)null);

        bundle.Modules[0].EffectiveVersion.Should().Be(RegoVersion.V1);
        result.Allowed.Should().BeTrue();
    }

    [TestMethod]
    public async Task A11b_DirectoryAndArchiveOnDisk_GiveTheSameDecision()
    {
        using var temp = new TempDirFixture();
        temp.WriteFile("policy/.manifest", Manifest);
        temp.WriteFile("policy/authz/authz.rego", AuthzPolicy);
        temp.WriteFile("policy/authz/data.json", """{"admins":[]}""");
        var fromDirectory = BundleReader.Read(new DirectoryBundleSource(temp.Combine("policy")));
        using (var archive = File.Create(temp.Combine("bundle.tar.gz")))
        {
            BundleWriter.Write(fromDirectory, archive);
        }

        BundleWriter.WriteDirectory(fromDirectory, temp.Combine("written"));

        var fromArchive = BundleReader.Read(new TarGzBundleSource(File.OpenRead(temp.Combine("bundle.tar.gz"))));
        var fromWritten = BundleReader.Read(new DirectoryBundleSource(temp.Combine("written")));
        var decisions = new List<bool>();
        foreach (var bundle in new[] { fromDirectory, fromArchive, fromWritten })
        {
            var query = new RegoEngineBuilder().AddBundle(bundle).Build().Prepare("data.authz.allow");
            decisions.Add((await query.EvaluateAsync(RegoJson.Parse("""{"user":{"admin":true}}"""))).Allowed);
        }

        decisions.Should().Equal(true, true, true);
        File.Exists(temp.Combine("written/.manifest")).Should().BeTrue();
    }

    [TestMethod]
    [DataRow(@"C:\outside\policy.rego")]
    [DataRow("C:/outside/data.json")]
    [DataRow(@"..\outside\policy.rego")]
    [DataRow("a/../../policy.rego")]
    [DataRow("policy.rego:stream")]
    public void Read_PathEscapingTheBundleRoot_IsRejected(string path)
    {
        var act = () => BundleReader.Read(Files((path, "package p\n")));

        act.Should().Throw<RegoBundleException>().WithMessage("*is not a relative path inside the bundle*");
        ((Action)(() => _ = new BundleModule(path, ReadOnlyMemory<byte>.Empty, RegoVersion.V2, null!)))
            .Should().Throw<RegoBundleException>();
    }

    [TestMethod]
    public void WriteDirectory_KeepsEveryFileUnderTheDestination()
    {
        using var temp = new TempDirFixture();
        var bundle = BundleReader.Read(Files(("./a/./b/p.rego", "package a.b\n"), (@"a\data.json", """{"x":1}""")));

        BundleWriter.WriteDirectory(bundle, temp.Combine("out"));

        var root = Path.GetFullPath(temp.Combine("out")) + Path.DirectorySeparatorChar;
        var written = Directory.GetFiles(temp.Path, "*", SearchOption.AllDirectories).Select(Path.GetFullPath).ToArray();
        written.Should().OnlyContain(f => f.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            .And.HaveCount(3);
    }

    [TestMethod]
    public async Task Write_PersistsEngineDefaultVersions_ThroughArchiveAndDirectory()
    {
        // `and` is an identifier only at V1; the manifest does not decide the version, the reader default does.
        var original = BundleReader.Read(
            Files(("v1.rego", "package v1\n\nx if {\n\tand := 1\n\tand == 1\n}\n"), ("[x]/v2.rego", "package v2\n\ny := 1\n")),
            RegoVersion.V1);
        using var temp = new TempDirFixture();
        using var archive = new MemoryStream();
        BundleWriter.Write(original, archive);
        archive.Position = 0;
        BundleWriter.WriteDirectory(original, temp.Combine("out"));

        foreach (var copy in new[] { BundleReader.Read(new TarGzBundleSource(archive)), BundleReader.Read(new DirectoryBundleSource(temp.Combine("out"))) })
        {
            copy.Modules.Select(m => (m.Path, m.EffectiveVersion)).Should().Equal(("[x]/v2.rego", RegoVersion.V1), ("v1.rego", RegoVersion.V1));
            copy.Manifest.FileRegoVersions.Should().BeEquivalentTo(new Dictionary<string, RegoVersion>
            {
                [@"\[x\]/v2.rego"] = RegoVersion.V1,
                ["v1.rego"] = RegoVersion.V1,
            });
            var result = await new RegoEngineBuilder().AddBundle(copy).Build().Prepare("data.v1.x").EvaluateAsync((RegoValue?)null);
            result.Allowed.Should().BeTrue();
        }
    }

    [TestMethod]
    [DataRow("a,b.rego", RegoVersion.V1)]
    [DataRow("abc.rego", RegoVersion.V2)]
    [DataRow("nested/b.rego", RegoVersion.V2)]
    [DataRow("x/p.rego", RegoVersion.V1)]
    [DataRow("y/p.rego", RegoVersion.V1)]
    [DataRow("xy/p.rego", RegoVersion.V2)]
    public void Read_FileGlobComma_IsLiteralOutsideBraces(string path, RegoVersion expected)
    {
        var source = Files((".manifest", """{"file_rego_versions":{"a,b.rego":1,"{x,y}/*.rego":1}}"""), (path, "package p\nx := 1\n"));

        BundleReader.Read(source).Modules.Should().ContainSingle().Which.EffectiveVersion.Should().Be(expected);
    }

    [TestMethod]
    [DataRow("{a,b.rego")]
    [DataRow("a}.rego")]
    [DataRow("[.rego")]
    [DataRow(@"a\")]
    public void Read_MalformedFileGlob_IsRejectedWithoutModules(string glob)
    {
        var manifest = """{"file_rego_versions":{""" + "\"" + glob.Replace(@"\", @"\\") + "\":1}}";

        var act = () => BundleReader.Read(Files((".manifest", manifest)));

        act.Should().Throw<RegoBundleException>().WithMessage($"*glob '{glob}' is invalid*");
    }

    [TestMethod]
    public void Read_DataYamlExplicitTags_OverrideImplicitTyping()
    {
        var source = Files(("data.yaml", "a: !!str 123\nb: !!str true\nc: !!int 7\nd: !!float 1.5\ne: !!null ~\nf: ! 42\ng: 123\n"));

        RegoJson.ToJsonString(BundleReader.Read(source).Data)
            .Should().Be("""{"a":"123","b":"true","c":7,"d":1.5,"e":null,"f":"42","g":123}""");
    }

    [TestMethod]
    [DataRow("a: !!int abc\n")]
    [DataRow("a: !!int 1.5\n")]
    [DataRow("a: !!bool 1\n")]
    [DataRow("a: !!binary aGk=\n")]
    public void Read_DataYamlTagMismatch_IsRejected(string yaml)
    {
        var act = () => BundleReader.Read(Files(("data.yaml", yaml)));

        act.Should().Throw<RegoBundleException>().WithMessage("*data.yaml*");
    }

    [TestMethod]
    [DataRow("r: {\nu: !custom tag\n")]
    [DataRow("p: 2026-01-01\nt: [\nm: ~\n")]
    public void Read_DataYamlUnclosedFlowCollection_IsRejectedNotCrashed(string yaml)
    {
        // Found by the Stage 6.4 yaml fuzz target: YamlDotNet throws InvalidOperationException here, not YamlException.
        var act = () => BundleReader.Read(Files(("data.yaml", yaml)));

        act.Should().Throw<RegoBundleException>().WithMessage("*data.yaml*");
    }

    [TestMethod]
    [DataRow("""{"file_rego_versions":{"a.rego":1,"a.rego":2}}""")]
    [DataRow("""{"metadata":{"k":1,"k":2}}""")]
    [DataRow("""{"revision":"a","revision":"b"}""")]
    public void Read_ManifestDuplicateKeys_AreRejected(string manifest)
    {
        var act = () => BundleReader.Read(Files((".manifest", manifest), ("a.rego", "package a\n")));

        act.Should().Throw<RegoBundleException>().WithMessage("*.manifest is invalid*");
    }

    [TestMethod]
    [DataRow("a: &a [*a]\n")]
    [DataRow("a: &a {b: *a}\n")]
    [DataRow("a: &a [1, {b: [*a]}]\n")]
    public void Read_DataYamlRecursiveAlias_IsRejected(string yaml)
    {
        var act = () => BundleReader.Read(Files(("data.yaml", yaml)));

        act.Should().Throw<RegoBundleException>().WithMessage("*data.yaml*recursive YAML alias*");
    }

    [TestMethod]
    public void Read_DataYamlSharedAlias_IsCopiedNotRejected()
    {
        var source = Files(("data.yaml", "base: &b {x: [1, 2]}\nc1: *b\nc2: {inner: *b}\n"));

        RegoJson.ToJsonString(BundleReader.Read(source).Data)
            .Should().Be("""{"base":{"x":[1,2]},"c1":{"x":[1,2]},"c2":{"inner":{"x":[1,2]}}}""");
    }

    [TestMethod]
    [Timeout(5000)]
    public void Read_DataYamlAliasBomb_FailsFastAsAnInvalidBundle()
    {
        var yaml = new System.Text.StringBuilder("a: &a [x, x, x, x, x, x, x, x, x, x]\n");
        for (var level = 'b'; level <= 'j'; level++)
        {
            var previous = (char)(level - 1);
            yaml.Append($"{level}: &{level} [{string.Join(", ", Enumerable.Repeat($"*{previous}", 10))}]\n");
        }

        var act = () => BundleReader.Read(Files(("x/x.rego", "package x\n\nok := true\n"), ("y/data.yaml", yaml.ToString())));

        act.Should().Throw<RegoBundleException>()
            .Where(ex => ex.Code == RegoBundleException.InvalidBundleCode)
            .WithMessage("*y/data.yaml*YAML alias expansion*");
    }

    [TestMethod]
    public void Read_DataYamlLargeAliasFreeSequence_Loads()
    {
        var yaml = "s: [" + string.Join(", ", Enumerable.Range(0, 200_000)) + "]\n";

        var data = BundleReader.Read(Files(("data.yaml", yaml))).Data;

        ((RegoArray)((RegoObject)data).Get("s")!).Count.Should().Be(200_000);
    }

    [TestMethod]
    public void Read_DataYamlAnchorAliasedThreeTimes_Loads()
    {
        var source = Files(("data.yaml", "a: &a [1, 2, 3]\nb: [*a, *a, *a]\n"));

        RegoJson.ToJsonString(BundleReader.Read(source).Data).Should().Be("""{"a":[1,2,3],"b":[[1,2,3],[1,2,3],[1,2,3]]}""");
    }

    // 100,000 distinct keys sharing one anchored scalar: 200,001 values from 100,002 nodes, far within the 10x ratio.
    [TestMethod]
    public void Read_DataYamlManyKeysAliasingOneScalar_Loads()
    {
        var yaml = new System.Text.StringBuilder("k0: &v 1\n");
        for (var i = 1; i < 100_000; i++)
        {
            yaml.Append(System.Globalization.CultureInfo.InvariantCulture, $"k{i}: *v\n");
        }

        var data = (RegoObject)BundleReader.Read(Files(("data.yaml", yaml.ToString()))).Data;

        data.Count.Should().Be(100_000);
        RegoJson.ToJsonString(data.Get("k99999")!).Should().Be("1");
    }

    [TestMethod]
    public void ResolveInside_AcceptsDescendantsOfVolumeAndDirectoryRoots()
    {
        var sep = Path.DirectorySeparatorChar;
        var volume = Path.GetPathRoot(Path.GetFullPath(Path.GetTempPath()))!; // "C:\" on Windows, "/" elsewhere.
        var directory = Path.Combine(volume, "out");

        BundleWriter.ResolveInside(volume, ".manifest").Should().Be(volume + ".manifest");
        BundleWriter.ResolveInside(volume, "authz/p.rego").Should().Be($"{volume}authz{sep}p.rego");
        BundleWriter.ResolveInside(directory, ".manifest").Should().Be($"{directory}{sep}.manifest");
        BundleWriter.ResolveInside(directory + sep, ".manifest").Should().Be($"{directory}{sep}.manifest");
    }

    [TestMethod]
    public void ResolveInside_RejectsSiblingAndEscapingPaths()
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "out"));

        ((Action)(() => BundleWriter.ResolveInside(root, "../out2/x"))).Should().Throw<RegoBundleException>();
        ((Action)(() => BundleWriter.ResolveInside(root, @"C:\x"))).Should().Throw<RegoBundleException>();
    }

    [TestMethod]
    public void WriteDirectory_RejectsLinkInsideDestination_AndWritesNothingThroughIt()
    {
        using var temp = new TempDirFixture();
        var outside = Directory.CreateDirectory(temp.Combine("outside")).FullName;
        Directory.CreateDirectory(temp.Combine("out"));
        var link = Path.Combine(temp.Combine("out"), "authz");
        CreateDirectoryLink(link, outside);
        var bundle = BundleReader.Read(Files(("authz/p.rego", "package authz\n")));

        try
        {
            ((Action)(() => BundleWriter.WriteDirectory(bundle, temp.Combine("out")))).Should().Throw<RegoBundleException>()
                .WithMessage("*passes through a link*");
            Directory.GetFileSystemEntries(outside).Should().BeEmpty();
        }
        finally
        {
            Directory.Delete(link);
        }
    }

    [TestMethod]
    public void DirectoryBundleSource_RejectsLinkInsideBundle()
    {
        using var temp = new TempDirFixture();
        var outside = Directory.CreateDirectory(temp.Combine("outside")).FullName;
        File.WriteAllText(Path.Combine(outside, "leak.rego"), "package leak\n");
        var bundleDir = Directory.CreateDirectory(temp.Combine("bundle")).FullName;
        File.WriteAllText(Path.Combine(bundleDir, "p.rego"), "package authz\n");
        var link = Path.Combine(bundleDir, "linked");
        CreateDirectoryLink(link, outside);

        try
        {
            ((Action)(() => BundleReader.Read(new DirectoryBundleSource(bundleDir)))).Should().Throw<RegoBundleException>()
                .WithMessage("*'linked' is a link*");
        }
        finally
        {
            Directory.Delete(link);
        }
    }

    [TestMethod]
    public void DirectoryBundleSource_AllowsLinkedBundleRoot()
    {
        using var temp = new TempDirFixture();
        var real = Directory.CreateDirectory(temp.Combine("real")).FullName;
        Directory.CreateDirectory(Path.Combine(real, "authz"));
        File.WriteAllText(Path.Combine(real, "authz", "p.rego"), "package authz\n");
        var link = temp.Combine("bundle");
        CreateDirectoryLink(link, real);

        try
        {
            BundleReader.Read(new DirectoryBundleSource(link)).Modules.Should().ContainSingle();
        }
        finally
        {
            Directory.Delete(link);
        }
    }

    [TestMethod]
    public void WriteDirectory_AllowsLinkedDestinationRoot()
    {
        using var temp = new TempDirFixture();
        var real = Directory.CreateDirectory(temp.Combine("real")).FullName;
        var link = temp.Combine("out");
        CreateDirectoryLink(link, real);
        var bundle = BundleReader.Read(Files(("authz/p.rego", "package authz\n")));

        try
        {
            BundleWriter.WriteDirectory(bundle, link);

            File.Exists(Path.Combine(real, "authz", "p.rego")).Should().BeTrue();
        }
        finally
        {
            Directory.Delete(link);
        }
    }

    // Windows junctions need no symlink privilege; elsewhere a directory symlink is the equivalent.
    private static void CreateDirectoryLink(string link, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }

        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        process.WaitForExit();
        process.ExitCode.Should().Be(0, process.StandardError.ReadToEnd());
    }

    private static InMemoryBundleSource Files(params (string Path, string Text)[] files) =>
        new(files.Select(f => KeyValuePair.Create(f.Path, f.Text)));
}