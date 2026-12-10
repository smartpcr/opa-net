// -----------------------------------------------------------------------
// <copyright file="TestHygieneTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Syntax.Tests;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;

/// <summary>
/// The C-43 hygiene scan (AD-9, S-9, HC-8): <see cref="HygieneScanner.ScanSources"/> over in-memory sources
/// (in-process, C17a), and <see cref="HygieneScanner.Scan"/> over every project under <c>tests/</c> in the checkout,
/// read-only, against the committed allow-list (service:repo-tree, C17b).
/// </summary>
[TestClass]
public sealed class TestHygieneTests
{
    private const string FixturePath = "tests/bdd/bindings/dotnet/OpaNet.Acceptance/Demo.cs";

    private static readonly Lazy<string> RepoRoot = new(() =>
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "OpaNet.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException($"OpaNet.sln was not found above {AppContext.BaseDirectory}.");
    });

    /// <summary>Gets or sets the test context.</summary>
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void ScanSources_FlagsTheRealClock_WithFileAndLine()
    {
        const string Source = """
            namespace Demo;

            [TestClass]
            public sealed class ClockTests
            {
                [TestMethod]
                public void Stamps()
                {
                    var now = DateTime.UtcNow;
                }
            }
            """;

        var findings = HygieneScanner.ScanSources([(FixturePath, Source)], HygieneOptions.Strict);

        findings.Should().ContainSingle().Which.Should().Be(
            new HygieneFinding(FixturePath, 9, HygieneRules.RealClock, "var now = DateTime.UtcNow;"));
    }

    [TestMethod]
    [DataRow("var t = DateTime.Now;", HygieneRules.RealClock)]
    [DataRow("var t = DateTimeOffset.UtcNow;", HygieneRules.RealClock)]
    [DataRow("var t = $\"at {DateTimeOffset.Now:O}\";", HygieneRules.RealClock)]
    [DataRow("var t = Environment.TickCount64;", HygieneRules.TickCount)]
    [DataRow("var r = new Random();", HygieneRules.UnseededRandom)]
    [DataRow("var r = new System.Random( );", HygieneRules.UnseededRandom)]
    [DataRow("var a = System.Net.Dns.GetHostAddresses(name);", HygieneRules.Dns)]
    [DataRow("Thread.Sleep(100);", HygieneRules.RealWait)]
    [DataRow("listener.Listen(IPAddress.Any, 0);", HygieneRules.NonLoopbackBind)]
    [DataRow("options.ListenAnyIP(0);", HygieneRules.NonLoopbackBind)]
    [DataRow("builder.WebHost.UseUrls(\"http://0.0.0.0:0\");", HygieneRules.NonLoopbackBind)]
    [DataRow("builder.WebHost.UseUrls(\"http://+:0\");", HygieneRules.NonLoopbackBind)]
    [DataRow("var uri = new Uri(\"http://localhost:5000/v1\");", HygieneRules.FixedPort)]
    [DataRow("var uri = \"https://127.0.0.1:8181\";", HygieneRules.FixedPort)]
    [DataRow("options.ListenLocalhost(5000);", HygieneRules.FixedPort)]
    [DataRow("var l = new TcpListener(IPAddress.Loopback, 8080);", HygieneRules.FixedPort)]
    [DataRow("var l = new TcpListener(IPAddress.Parse(\"127.0.0.1\"), 8080);", HygieneRules.FixedPort)]
    [DataRow("var l = new TcpListener(IPAddress.Parse(\"192.0.2.1\"), 0);", HygieneRules.NonLoopbackBind)]
    [DataRow("var e = new IPEndPoint(IPAddress.Parse(\"::\"), 0);", HygieneRules.NonLoopbackBind)]
    [DataRow("o.Listen(IPAddress.Parse(\"::1\"), 5001);", HygieneRules.FixedPort)]
    [DataRow("var u = new UdpClient(8080);", HygieneRules.FixedPort)]
    [DataRow("var u = new UdpClient(8080, AddressFamily.InterNetwork);", HygieneRules.FixedPort)]
    [DataRow("var l = TcpListener.Create(8080);", HygieneRules.FixedPort)]
    [DataRow("var l = TcpListener . Create( 5000 );", HygieneRules.FixedPort)]
    [DataRow("var l = new TcpListener(IPAddress.Loopback, 0);", HygieneRules.SocketBind)]
    [DataRow("var l = new TcpListener(IPAddress.Parse(\"127.0.0.1\"), 0);", HygieneRules.SocketBind)]
    [DataRow("var u = new UdpClient(0);", HygieneRules.SocketBind)]
    [DataRow("var u = new UdpClient(0, AddressFamily.InterNetworkV6);", HygieneRules.SocketBind)]
    [DataRow("var l = TcpListener.Create(0);", HygieneRules.SocketBind)]
    [DataRow("o.Listen(IPAddress.Loopback, 0, l => l.UseHttps(cert));", HygieneRules.SocketBind)]
    [DataRow("options.ListenLocalhost(0);", HygieneRules.SocketBind)]
    [DataRow("builder.WebHost.UseUrls(\"http://127.0.0.1:0\");", HygieneRules.SocketBind)]
    [DataRow("socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));", HygieneRules.SocketBind)]
    [DataRow("listenSocket.Bind(address);", HygieneRules.SocketBind)]
    [DataRow("s.Bind(endpoint);", HygieneRules.SocketBind)]
    [DataRow("s.Bind(localEP);", HygieneRules.SocketBind)]
    [DataRow("udp.Client.Bind(ep);", HygieneRules.SocketBind)]
    [DataRow("kestrel.Listen(endpoint);", HygieneRules.SocketBind)]
    [DataRow("kestrel.Listen(new IPEndPoint(IPAddress.Loopback, 0));", HygieneRules.SocketBind)]
    [DataRow("kestrel.Listen(new IPEndPoint(IPAddress.Loopback, 5000));", HygieneRules.FixedPort)]
    [DataRow("var l = new HttpListener();", HygieneRules.SocketBind)]
    [DataRow("l.Prefixes.Add(prefix);", HygieneRules.SocketBind)]
    [DataRow("app.Urls.Add(\"http://127.0.0.1:0\");", HygieneRules.SocketBind)]
    [DataRow("app.Run(\"http://127.0.0.1:0\");", HygieneRules.SocketBind)]
    [DataRow("await app.RunAsync(\"http://localhost:5000\");", HygieneRules.FixedPort)]
    [DataRow("_ = Task.Run(() => new TcpListener(IPAddress.Loopback, 0));", HygieneRules.SocketBind)]
    [DataRow("builder.WebHost.UseKestrel();", HygieneRules.SocketBind)]
    [DataRow("var b = WebApplication.CreateBuilder(args);", HygieneRules.SocketBind)]
    [DataRow("var b = WebApplication.CreateSlimBuilder();", HygieneRules.SocketBind)]
    [DataRow("Host.CreateDefaultBuilder().ConfigureWebHostDefaults(w => w.Configure(_ => { }));", HygieneRules.SocketBind)]
    public void ScanSources_FlagsEachRule(string line, string rule)
    {
        var findings = HygieneScanner.ScanSources([(FixturePath, $"class C\n{{\n    void M()\n    {{\n        {line}\n    }}\n}}\n")], HygieneOptions.Strict);

        findings.Should().ContainSingle().Which.Should().Be(new HygieneFinding(FixturePath, 5, rule, line));
    }

    [TestMethod]
    [DataRow("// DateTime.Now in a comment")]
    [DataRow("/* new Random() */ var x = 1;")]
    [DataRow("/// <see cref=\"DateTime.UtcNow\"/>")]
    [DataRow("var s = \"DateTime.Now and Thread.Sleep(1) and Dns.GetHostName()\";")]
    [DataRow("var s = @\"new Random()\";")]
    [DataRow("var r = new Random(42);")]
    [DataRow("var r = new Random(seed);")]
    [DataRow("var u = new Uri(\"http://127.0.0.1:0\");")]
    [DataRow("var u = new Uri(\"http://localhost/v1\");")]
    [DataRow("var u = new UdpClient(AddressFamily.InterNetwork);")]
    [DataRow("var e = new IPEndPoint(2130706433, 0);")]
    [DataRow("var a = IPAddress.Parse(\"192.0.2.1\");")]
    [DataRow("socket.Listen(10);")]
    [DataRow("configuration.Bind(options);")]
    [DataRow("config.GetSection(\"s\").Bind(step);")]
    [DataRow("using var l = Listen(meter, name, into);")]
    [DataRow("await Task.Run(() => Work());")]
    [DataRow("await runner.RunAsync(\"node\", args);")]
    [DataRow("app.Run(fixture.HandleAsync);")]
    [DataRow("var b = WebApplication.CreateBuilder(); b.WebHost.UseTestServer();")]
    [DataRow("await client.ConnectAsync(IPAddress.Loopback, port);")]
    [DataRow("var d = resolver.IDnsResolver;")]
    [DataRow("var c = '\"'; var t = time.GetUtcNow();")]
    [DataRow("await Task.Delay(TimeSpan.FromSeconds(1), fake);")]
    public void ScanSources_IgnoresCommentsLiteralsSeedsAndPortZero(string line)
    {
        HygieneScanner.ScanSources([(FixturePath, line)], HygieneOptions.Strict).Should().BeEmpty();
    }

    [TestMethod]
    public void ScanSources_MatchesACallSplitAcrossLines_OnTheLineWhereItStarts()
    {
        const string Source = "var r = new Random(\n);\nvar t = DateTime\n    .UtcNow;\nvar l = new TcpListener(\n    IPAddress.Parse(\"192.0.2.1\"),\n    0);\n";

        HygieneScanner.ScanSources([(FixturePath, Source)], HygieneOptions.Strict)
            .Select(f => (f.Line, f.Rule)).Should().Equal(
                (1, HygieneRules.UnseededRandom),
                (3, HygieneRules.RealClock),
                (5, HygieneRules.NonLoopbackBind));
    }

    [TestMethod]
    public void LinkedSources_ExpandsCompileIncludeGlobsOutsideTheProjectFolder()
    {
        using var dir = new TempDirFixture();
        var project = dir.WriteFile(
            "proj/P.csproj",
            """<Project><ItemGroup><Compile Include="..\Shared\**\*.cs" /><Compile Include="$(Out)*.g.cs" /></ItemGroup></Project>""");
        var linked = dir.WriteFile("Shared/deep/Linked.cs", "class L { }");
        dir.WriteFile("Shared/notes.txt", "x");
        dir.WriteFile("Shared/obj/Generated.cs", "class G { }");

        HygieneScanner.LinkedSources(project).Should().Equal(linked);
    }

    [TestMethod]
    public void ScanSources_SeesCodeInsideRawInterpolationHoles_ButNotRawText()
    {
        const string Source = "var a = \"\"\"\n    DateTime.Now\n    \"\"\";\nvar b = $$\"\"\"\n    {{DateTime.Now}} {not a hole}\n    \"\"\";\n";

        HygieneScanner.ScanSources([(FixturePath, Source)], HygieneOptions.Strict)
            .Select(f => (f.Line, f.Rule)).Should().Equal((5, HygieneRules.RealClock));
    }

    [TestMethod]
    public void ScanSources_DropsOnlyTheAllowListedPathAndRule()
    {
        var options = new HygieneOptions { Allow = [new HygieneAllowEntry(FixturePath, HygieneRules.RealClock, "fixture")] };
        (string, string)[] sources =
        [
            (FixturePath, "var a = DateTime.Now;\nvar r = new Random();"),
            ("tests/Other/Other.cs", "var a = DateTime.Now;"),
        ];

        HygieneScanner.ScanSources(sources, options).Select(f => (f.Path, f.Rule)).Should().BeEquivalentTo(
        [
            (FixturePath, HygieneRules.UnseededRandom),
            ("tests/Other/Other.cs", HygieneRules.RealClock),
        ]);
    }

    [TestMethod]
    [DataRow("""{"allow":[{"path":"tests/A.cs","rule":"real-clock"}]}""")]
    [DataRow("""{"allow":[{"path":"tests/A.cs","rule":"real-clock","reason":"  "}]}""")]
    [DataRow("""{"allow":[{"path":"tests/A.cs","rule":"no-such-rule","reason":"r"}]}""")]
    [DataRow("""{"entries":[]}""")]
    public void ParseAllowList_RejectsAnEntryWithoutReasonOrWithAnUnknownRule(string json)
    {
        var act = () => HygieneScanner.ParseAllowList(json);

        act.Should().Throw<InvalidDataException>();
    }

    [TestMethod]
    public void EveryTestProject_IsHygienic()
    {
        var projects = HygieneScanner.Projects(RepoRoot.Value);
        var files = HygieneScanner.SourceFiles(RepoRoot.Value);
        this.TestContext.WriteLine($"scanned {files.Count} file(s) in {projects.Count} project(s): {string.Join(", ", projects)}");

        projects.Should().Contain(["OpaNet.Acceptance", "OpaNet.Acceptance.MsTest", "OpaNet.Acceptance.UnitTest"]);
        files.Should().Contain(f => f.StartsWith("tests/bdd/bindings/dotnet/OpaNet.Acceptance/", StringComparison.Ordinal));
        files.Should().Contain(
            "tests/Steps/harness-PORT-OPA-TO-.NET/release-hardening/playwright-browser-suiteSteps.cs",
            "OpaNet.E2E.Tests compiles tests/Steps through a linked <Compile Include>, so those sources are scanned too");
        HygieneScanner.Scan(RepoRoot.Value, new HygieneOptions { Allow = AllowList() }).Should().BeEmpty(
            "test sources must not read the real clock, DNS or an unseeded random source, wait for real, or bind a fixed or "
            + "non-loopback address (C-43); fix the code, or add an entry with a reason to {0}",
            HygieneScanner.AllowListPath);
    }

    [TestMethod]
    public void EveryAllowListEntry_StillMatchesAFinding()
    {
        var findings = HygieneScanner.Scan(RepoRoot.Value, HygieneOptions.Strict);

        AllowList().Where(entry => !findings.Any(entry.Allows)).Should().BeEmpty(
            "an allow-list entry that no longer matches a finding must be removed from {0}", HygieneScanner.AllowListPath);
    }

    [TestMethod]
    public void SocketBinding_IsAllowListedOnlyInTheLoopbackHttpFixture()
    {
        AllowList().Where(entry => entry.Rule == HygieneRules.SocketBind).Select(entry => entry.Path)
            .Should().Equal("tests/OpaNet.TestFixtures/LoopbackHttpFixture.cs");
        HygieneScanner.Scan(RepoRoot.Value, HygieneOptions.Strict)
            .Where(f => f.Rule == HygieneRules.SocketBind).Select(f => f.Path).Distinct()
            .Should().Equal("tests/OpaNet.TestFixtures/LoopbackHttpFixture.cs");
    }

    private static IReadOnlyList<HygieneAllowEntry> AllowList() =>
        HygieneScanner.ParseAllowList(File.ReadAllText(Path.Combine(RepoRoot.Value, HygieneScanner.AllowListPath)));
}
