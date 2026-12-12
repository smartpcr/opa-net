// -----------------------------------------------------------------------
// <copyright file="RepositoryCheckDriverParityAndPackagesTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.IO.Compression;
using System.Text;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Hosting;
using OpaNet.TestFixtures;
using static OpaNet.Acceptance.UnitTest.RepositoryCheckDriverTests;

/// <summary>Stage 6.6: the <c>parityMap</c> and <c>packages</c> checks of <c>repo.check</c> over temp trees (service:local-fs).</summary>
[TestClass]
public sealed class RepositoryCheckDriverParityAndPackagesTests
{
    private const string ToolSettings = "<DotNetCliTool Version=\"1\"><Commands><Command Name=\"opanet\" EntryPoint=\"OpaNet.Cli.dll\" Runner=\"dotnet\" /></Commands></DotNetCliTool>";

    [TestMethod]
    public void ParityMap_CheckoutCopy_PassesUntilAPageIsDeletedOrAnIdDuplicated()
    {
        using var tree = new TempDirFixture();
        foreach (var page in RepositoryCheckDriver.ParityDefinitionPages.Append(RepositoryCheckDriver.ParityMapPath))
        {
            tree.WriteFile(page, File.ReadAllText(Path.Combine(RepoPath.Root, page)));
        }

        foreach (var suite in Directory.EnumerateFiles(Path.Combine(RepoPath.Root, RepositoryCheckDriver.SuitesPath), "*.yml"))
        {
            tree.WriteFile($"{RepositoryCheckDriver.SuitesPath}/{Path.GetFileName(suite)}", File.ReadAllText(suite));
        }

        var unchanged = Check(tree.Path, "check: parityMap");
        unchanged.Value("findingCount").Should().Be(0L, string.Join("; ", Findings(unchanged).Select(Describe)));
        File.Exists(Path.Combine(tree.Path, "testdata", "opa-1.23.0", "parity", "upstream-features.json")).Should().BeFalse();

        var map = Path.Combine(tree.Path, RepositoryCheckDriver.ParityMapPath);
        var mapText = File.ReadAllText(map);
        File.Delete(map);
        var deleted = Check(tree.Path, "check: parityMap");
        Findings(deleted).Select(f => (f.Value("rule"), f.Value("file"))).Should().Equal([("missing", RepositoryCheckDriver.ParityMapPath)]);
        File.WriteAllText(map, mapText);

        var scenarios = Path.Combine(tree.Path, RepositoryCheckDriver.ParityDefinitionPages[0]);
        File.AppendAllText(scenarios, "\n#### PAR-CLI-01 duplicated\n");
        var duplicated = Check(tree.Path, "check: parityMap");
        Findings(duplicated).Select(f => (f.Value("rule"), f.Value("id"))).Should().Equal([("duplicate", "PAR-CLI-01")]);
    }

    [TestMethod]
    public void ParityMap_ConsistentPages_HaveNoFinding()
    {
        using var tree = ParityTree("| eval | PAR-CLI-01, PAR-CLI-02, PAR-CP-01 |\n", "tags: [PAR-CP-01]\n");

        var capture = Check(tree.Path, "check: parityMap");

        capture.Value("findingCount").Should().Be(0L, string.Join("; ", Findings(capture).Select(Describe)));
    }

    [TestMethod]
    public void ParityMap_DanglingDuplicateRetiredAndUnmappedIds_AreFindings()
    {
        using var tree = ParityTree("| eval | PAR-CLI-01, PAR-CLI-03 |\n", "tags: [PAR-CP-01, PAR-EMB-09]\n", duplicate: true);

        var capture = Check(tree.Path, "check: parityMap");

        Findings(capture).Select(f => (f.Value("id"), f.Value("rule"))).Should().Equal(
            ("PAR-CLI-02", "duplicate"),
            ("PAR-CLI-03", "undefined"),
            ("PAR-EMB-09", "retired"),
            ("PAR-CLI-02", "unreferenced"));
    }

    [TestMethod]
    public void ParityMap_MissingPages_AreFindings()
    {
        using var tree = new TempDirFixture();

        var capture = Check(tree.Path, "check: parityMap");

        Findings(capture).Select(f => f.Value("file")).Should().Equal(
            RepositoryCheckDriver.ParityDefinitionPages[0], RepositoryCheckDriver.ParityDefinitionPages[1], RepositoryCheckDriver.ParityMapPath);
    }

    [TestMethod]
    public void Packages_VerifyPackagesExpectations_ReportEachProblem()
    {
        using var tree = new TempDirFixture();
        Nupkg(tree, "OpaNet.Syntax", ("lib/net10.0/OpaNet.Syntax.dll", "x"));
        Nupkg(tree, "OpaNet.Runtime", ("lib/net462/OpaNet.Runtime.dll", "x"));
        Nupkg(tree, "OpaNet.Cli", ("tools/net10.0/any/OpaNet.Cli.dll", "x"), ("tools/net10.0/any/DotnetToolSettings.xml", ToolSettings.Replace("OpaNet.Cli.dll", "opanet.dll", StringComparison.Ordinal)));
        Nupkg(tree, "Stray", ("lib/net10.0/Stray.dll", "x"));

        var capture = Check(tree.Path, "check: packages\nargs: { expectedPackageId: [OpaNet.Syntax, OpaNet.Runtime, OpaNet.Cli, OpaNet.Compiler] }");

        Findings(capture).Select(f => (string)f.Value("message")!).Should().Equal(
            "OpaNet.Cli.1.0.0.nupkg tools/net10.0/any/DotnetToolSettings.xml: Command EntryPoint is 'opanet.dll'; expected 'OpaNet.Cli.dll'",
            "OpaNet.Runtime.1.0.0.nupkg (library OpaNet.Runtime) is missing lib/net10.0/OpaNet.Runtime.dll",
            "no package for expected id 'OpaNet.Compiler' in './packages'",
            "unexpected package 'Stray' (Stray.1.0.0.nupkg) in './packages'");
    }

    [TestMethod]
    public void Packages_VersionForbiddenOutputAndTargetFramework_AreChecked()
    {
        using var tree = new TempDirFixture();
        var assembly = File.ReadAllBytes(typeof(RepositoryCheckDriver).Assembly.Location);
        Nupkg(tree, "OpaNet.Syntax", version: "0.0.1-lifecycle.1", ("lib/net10.0/OpaNet.Syntax.dll", assembly), ("lib/net462/OpaNet.Syntax.dll", assembly));

        var pass = Check(tree.Path, "check: packages\nargs: { packagesDirectory: ./packages, version: 0.0.1-lifecycle.1, targetFrameworkAttribute: '.NETCoreApp,Version=v10.0' }");
        var fail = Check(tree.Path, "check: packages\nargs: { version: 0.0.2, forbiddenOutput: net462, targetFrameworkAttribute: '.NETCoreApp,Version=v9.0' }");

        pass.Value("findingCount").Should().Be(0L, string.Join("; ", Findings(pass).Select(Describe)));
        Findings(fail).Select(f => (string)f.Value("message")!).Should().Equal(
            "OpaNet.Syntax.0.0.1-lifecycle.1.nupkg has version '0.0.1-lifecycle.1'; expected '0.0.2'",
            "OpaNet.Syntax.0.0.1-lifecycle.1.nupkg carries net462 output (lib/net462/OpaNet.Syntax.dll)",
            "OpaNet.Syntax.0.0.1-lifecycle.1.nupkg lib/net10.0/OpaNet.Syntax.dll targets '.NETCoreApp,Version=v10.0'; expected '.NETCoreApp,Version=v9.0'",
            "OpaNet.Syntax.0.0.1-lifecycle.1.nupkg lib/net462/OpaNet.Syntax.dll targets '.NETCoreApp,Version=v10.0'; expected '.NETCoreApp,Version=v9.0'");
    }

    [TestMethod]
    public void Packages_TargetFramework_IgnoresBundledThirdPartyAssemblies()
    {
        using var tree = new TempDirFixture();
        var assembly = File.ReadAllBytes(typeof(RepositoryCheckDriver).Assembly.Location);
        Nupkg(tree, "OpaNet.Cli", ("tools/net10.0/any/OpaNet.Cli.dll", assembly), ("tools/net10.0/any/YamlDotNet.dll", "not an assembly"),
            ("tools/net10.0/any/DotnetToolSettings.xml", ToolSettings));

        var capture = Check(tree.Path, "check: packages\nargs: { packagesDirectory: ./packages, targetFrameworkAttribute: '.NETCoreApp,Version=v10.0' }");

        capture.Value("findingCount").Should().Be(0L, string.Join("; ", Findings(capture).Select(Describe)));
    }

    [TestMethod]
    public void Packages_OnlySource_AllowsOtherPackagesButNotAMissingDependency()
    {
        using var tree = new TempDirFixture();
        Nupkg(tree, "OpaNet.Cli", ("tools/net10.0/any/OpaNet.Cli.dll", "x"), ("tools/net10.0/any/DotnetToolSettings.xml", ToolSettings));
        Nupkg(tree, "OpaNet.Syntax", ("lib/net10.0/OpaNet.Syntax.dll", "x"));
        Nupkg(tree, "OpaNet", new[] { "OpaNet.Syntax", "OpaNet.Runtime" }, ("lib/net10.0/OpaNet.dll", "x"));

        var tool = Check(tree.Path, "check: packages\nargs: { packagesDirectory: ./packages, expectedPackageId: OpaNet.Cli, onlySource: true }");
        var library = Check(tree.Path, "check: packages\nargs: { expectedPackageId: OpaNet, onlySource: true }");
        var missing = Check(tree.Path, "check: packages\nargs: { packagesDirectory: feed-1, expectedPackageId: OpaNet.Cli }");

        tool.Value("findingCount").Should().Be(0L, string.Join("; ", Findings(tool).Select(Describe)));
        Findings(library).Select(f => (string)f.Value("message")!).Should().Equal(
            "OpaNet.1.0.0.nupkg depends on 'OpaNet.Runtime', which './packages' does not hold (onlySource)");
        Findings(missing).Select(f => (string)f.Value("message")!).Should().Equal("packages directory 'feed-1' does not exist");
    }

    [TestMethod]
    public void Packages_EngineBuild_FlagsAProjectWithoutTheNet10Override()
    {
        using var tree = new TempDirFixture();
        tree.WriteFile("src/Good/Good.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFrameworks>net10.0</TargetFrameworks></PropertyGroup></Project>");
        tree.WriteFile("src/Inherits/Inherits.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        tree.WriteFile("src/Old/Old.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFrameworks>net462;net10.0</TargetFrameworks></PropertyGroup></Project>");
        tree.WriteFile("src/Good/obj/Debug/net462/stale.txt", "x");

        var capture = Check(tree.Path, "check: packages\nargs: { forbiddenOutput: net462 }");

        Findings(capture).Select(f => f.Value("file")).Should().Equal(
            "src/Good/obj/Debug/net462", "src/Inherits/Inherits.csproj", "src/Old/Old.csproj");
    }

    private static TempDirFixture ParityTree(string map, string suite, bool duplicate = false)
    {
        var tree = new TempDirFixture();
        tree.WriteFile(RepositoryCheckDriver.ParityDefinitionPages[0], "# Upstream\n\n#### PAR-CLI-01 eval\n\n#### PAR-CLI-02 fmt\n"
            + (duplicate ? "\n#### PAR-CLI-02 fmt again\n" : string.Empty) + "\nPAR-EMB-09 is retired.\n");
        tree.WriteFile(RepositoryCheckDriver.ParityDefinitionPages[1], "## PAR-CP-01 Control plane\n");
        tree.WriteFile(RepositoryCheckDriver.ParityMapPath, map);
        tree.WriteFile(RepositoryCheckDriver.SuitesPath + "/01-demo.yml", suite);
        return tree;
    }

    private static void Nupkg(TempDirFixture tree, string id, params (string Path, object Content)[] entries) =>
        Nupkg(tree, id, "1.0.0", [], entries);

    private static void Nupkg(TempDirFixture tree, string id, string version, params (string Path, object Content)[] entries) =>
        Nupkg(tree, id, version, [], entries);

    private static void Nupkg(TempDirFixture tree, string id, string[] dependencies, params (string Path, object Content)[] entries) =>
        Nupkg(tree, id, "1.0.0", dependencies, entries);

    private static void Nupkg(TempDirFixture tree, string id, string version, string[] dependencies, (string Path, object Content)[] entries)
    {
        var folder = System.IO.Path.Combine(tree.Path, "packages");
        Directory.CreateDirectory(folder);
        using var archive = ZipFile.Open(System.IO.Path.Combine(folder, $"{id}.{version}.nupkg"), ZipArchiveMode.Create);
        var group = string.Concat(dependencies.Select(d => $"<dependency id=\"{d}\" version=\"1.0.0\" />"));
        var nuspec = $"<?xml version=\"1.0\"?><package xmlns=\"http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd\"><metadata><id>{id}</id><version>{version}</version>"
            + $"<dependencies><group targetFramework=\"net10.0\">{group}</group></dependencies></metadata></package>";
        foreach (var (path, content) in entries.Prepend(($"{id}.nuspec", nuspec)))
        {
            using var stream = archive.CreateEntry(path).Open();
            stream.Write(content as byte[] ?? Encoding.UTF8.GetBytes((string)content));
        }
    }
}
