// -----------------------------------------------------------------------
// <copyright file="DesignerHostBehaviorProbeTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Designer.Host.Tests;

using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;
using OpaNet.TestFixtures.Designer;

/// <summary>
/// The architecture 9.5 behaviour probe against the unmoved <see cref="DesignerHostFactory"/>: every key carries the
/// value the factory's branches produce, and the text is independent of the probe root.
/// </summary>
[TestClass]
public sealed class DesignerHostBehaviorProbeTests
{
    [TestMethod]
    public async Task Probe_EmitsEveryKeyWithTheValueOfEachFactoryBranch()
    {
        using var root = new TempDirFixture();
        var probeSha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(DesignerHostBehaviorProbe.ProbeFileContent)));

        var text = await DesignerHostBehaviorProbe.DescribeAsync(root.Path);

        text.Should().Be(
            "default.settings.Harness:Sentinel\t<null>\n" +
            "default.webRootIsProjectWwwroot\ttrue\n" +
            "lsp.connect\tOpen Closed /lsp\n" +
            "services.sentinel\tsame-instance\n" +
            "settings.Harness:Sentinel\ts-1\n" +
            "settings.Workspace:Root\t<root>/ws\n" +
            $"static.probe\t200 {probeSha}\n" +
            "staticWebAssets\t<root>/web/no.staticwebassets.runtime.json\n" +
            "webRoot\t<root>/web\n");
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l[..l.IndexOf('\t', StringComparison.Ordinal)])
            .Should().Equal(DesignerHostBehaviorProbe.Keys);
    }

    [TestMethod]
    public async Task Probe_TextDoesNotDependOnTheRoot()
    {
        using var first = new TempDirFixture();
        using var second = new TempDirFixture();

        var a = await DesignerHostBehaviorProbe.DescribeAsync(first.Path);
        var b = await DesignerHostBehaviorProbe.DescribeAsync(second.Path);

        b.Should().Be(a);
        a.Should().NotContain(first.Path).And.NotContain(first.Path.Replace('\\', '/'));
    }

    [TestMethod]
    public void Relativize_WritesOnlyPathsInsideTheRootWithTheToken()
    {
        using var root = new TempDirFixture();
        using var sibling = new TempDirFixture();

        DesignerHostBehaviorProbe.Relativize(root.Path, root.Path).Should().Be("<root>");
        DesignerHostBehaviorProbe.Relativize(root.Combine(Path.Combine("web", "a.json")), root.Path).Should().Be("<root>/web/a.json");
        DesignerHostBehaviorProbe.Relativize(root.Path + "-web", root.Path).Should().Be((root.Path + "-web").Replace('\\', '/'), "a sibling sharing the root's prefix is outside the root");
        DesignerHostBehaviorProbe.Relativize(sibling.Path, root.Path).Should().Be(sibling.Path.Replace('\\', '/'));
        DesignerHostBehaviorProbe.Relativize(null, root.Path).Should().Be("<null>");
        DesignerHostBehaviorProbe.Relativize(string.Empty, root.Path).Should().Be("<null>");
    }

    [TestMethod]
    public void IsProjectWwwroot_DoesNotDependOnWhetherTheDesignerBundleWasBuilt()
    {
        var content = Path.Combine(Path.GetTempPath(), "content");

        DesignerHostBehaviorProbe.IsProjectWwwroot(null, null, content).Should().BeTrue("ASP.NET Core leaves the default unresolved when wwwroot is absent");
        DesignerHostBehaviorProbe.IsProjectWwwroot(null, Path.Combine(content, "wwwroot"), content).Should().BeTrue();
        DesignerHostBehaviorProbe.IsProjectWwwroot(null, Path.Combine(content, "web"), content).Should().BeFalse();
        DesignerHostBehaviorProbe.IsProjectWwwroot(Path.Combine(content, "wwwroot"), Path.Combine(content, "wwwroot"), content)
            .Should().BeFalse("a configured web root is not the host default, even when it names wwwroot");
    }

    [TestMethod]
    public async Task IsProjectWwwroot_IsFalseForAFactoryGivenAWebRoot()
    {
        using var root = new TempDirFixture();
        await using var factory = new DesignerHostFactory(webRootPath: root.Path);
        var environment = factory.Services.GetRequiredService<IWebHostEnvironment>();
        var configured = factory.Services.GetRequiredService<IConfiguration>()[WebHostDefaults.WebRootKey];

        configured.Should().NotBeNullOrEmpty("UseWebRoot reaches the host configuration the probe reads");
        DesignerHostBehaviorProbe.IsProjectWwwroot(configured, environment.WebRootPath, environment.ContentRootPath).Should().BeFalse();
    }
}
