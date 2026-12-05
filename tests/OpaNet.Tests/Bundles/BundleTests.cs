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

    private static InMemoryBundleSource Files(params (string Path, string Text)[] files) =>
        new(files.Select(f => KeyValuePair.Create(f.Path, f.Text)));
}
