// -----------------------------------------------------------------------
// <copyright file="ToolDriverIntegrationTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Diagnostics;
using System.Text.RegularExpressions;
using Bdd.Suite.Model;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Hosting;

/// <summary>
/// Stage 6.2 (service:opanet-tool): the packed <c>OpaNet.Cli</c> tool installed offline from the <c>./packages</c> the
/// <c>acceptance-process</c> job packs (<c>BDD_SUITE_OPTION_PACKAGES_DIR</c>, else <c>&lt;repo&gt;/packages</c>), run as
/// its own process through the <c>tool.*</c> handlers, and listed by <c>dotnet tool list</c> with the packed version.
/// ci-only: the project filter keeps it off the gate (HC-9). No step runs <c>opanet --version</c> (D-43 (c)).
/// </summary>
[TestClass]
[TestCategory("ci-only")]
public sealed class ToolDriverIntegrationTests
{
    private static readonly TimeSpan Deadline = TimeSpan.FromMinutes(5);

    [TestMethod]
    public async Task PackedTool_InstallsOffline_EvaluatesOnePlusOne_AndIsListedWithThePackedVersion()
    {
        var packagesDir = Environment.GetEnvironmentVariable("BDD_SUITE_OPTION_PACKAGES_DIR");
        var options = new Dictionary<string, string>();
        if (!string.IsNullOrWhiteSpace(packagesDir))
        {
            options[OpaNetExtension.PackagesDirOption] = packagesDir;
        }

        var run = AcceptanceRun.Start(options, Environment.GetEnvironmentVariable, AppContext.BaseDirectory);
        var context = run.Begin(CaseKey.From(FakeActionRequest.For("case.begin", string.Empty, run)));
        try
        {
            var install = (OrderedMap)OpaNetActions.ToolInstall(FakeActionRequest.For("tool.install", string.Empty, run))!;
            install.Value("exitCode").Should().Be(0L);
            var toolPath = (string)install.Value("toolPath")!;
            var version = (string)install.Value("version")!;
            ToolDriver.PackageVersions(run.PackagesDir).Max(Comparer<string>.Create(ToolDriver.CompareVersions)).Should().Be(
                version, "tool.install picks the newest OpaNet.Cli.<version>.nupkg in {0}", run.PackagesDir);

            var eval = (OrderedMap)OpaNetActions.ToolRun(FakeActionRequest.For(
                "tool.run", $"args: [eval, 1 + 1, --format, json]\ntoolPath: '{toolPath}'", run))!;
            eval.Value("exitCode").Should().Be(0L, "stderr: {0}", eval.Value("stderr"));
            var json = (OrderedMap)eval.Value("json")!;
            var result = (OrderedMap)((IList<object?>)json.Value("result")!)[0]!;
            ((OrderedMap)((IList<object?>)result.Value("expressions")!)[0]!).Value("value").Should().Be(2L);

            var list = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            {
                ArgumentList = { "tool", "list", "--tool-path", toolPath },
            };
            var (exitCode, output, error) = await ChildProcess.RunAsync(list, Deadline);
            exitCode.Should().Be(0, error);
            output.Should().MatchRegex($@"(?im)^opanet\.cli\s+{Regex.Escape(version)}\s+opanet\s*$");
        }
        finally
        {
            (await run.EndAsync(context.Key)).Leaks.Should().BeEmpty("case.end uninstalls the tool and deletes the workspace");
        }
    }
}
