// -----------------------------------------------------------------------
// <copyright file="ExpectedCommandTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Cli.Ledger;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Suites;
using OpaNet.TestFixtures;

/// <summary>
/// Stage 6.7: <c>suiterun expected</c> writes the <c>acceptance-expected.json</c> of a selection from the checked-out
/// suites and the built <c>OpaNet.Acceptance.MsTest.dll</c>, the manifest producer of the <c>ci-only</c> and off-gate
/// runs (<c>scripts/run-acceptance-selection.ps1</c>). The child-process test needs only the <c>dotnet</c> host and the
/// checkout, read-only (not ci-only, HC-9).
/// </summary>
[TestClass]
public sealed class ExpectedCommandTests
{
    private static readonly string[] GitHubVariables = ["GITHUB_EVENT_NAME", "GITHUB_EVENT_PATH", "GITHUB_SHA"];

    private static string GeneratedAssembly => typeof(Suite_RegoLanguage).Assembly.Location;

    [TestMethod]
    public async Task Expected_OffGate_AsChildProcess_WritesTheSelectionOfTheBuiltAssembly_AtTheWorkstationHead()
    {
        using var temp = new TempDirFixture();
        var manifestPath = Path.Combine(temp.Path, "m.json");
        var suiterun = Path.Combine(AppContext.BaseDirectory, "suiterun.dll");
        File.Exists(suiterun).Should().BeTrue("the OpaNet.Acceptance.Cli reference copies suiterun beside the tests");

        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            CreateNoWindow = true,
            WorkingDirectory = RepoPath.Root,
            StandardOutputEncoding = new UTF8Encoding(false),
        };
        foreach (var argument in new[] { suiterun, "expected", "--selection", "off-gate", "--assembly", GeneratedAssembly, "--out", manifestPath })
        {
            start.ArgumentList.Add(argument);
        }

        // The workstation branch of D-12: no GitHub event, so the head is git rev-parse HEAD of the checkout.
        foreach (var variable in GitHubVariables)
        {
            start.Environment.Remove(variable);
        }

        var (exitCode, output, error) = await ChildProcess.RunAsync(start, TimeSpan.FromMinutes(2));

        exitCode.Should().Be(ExpectedCommand.Success, "stdout: {0}\nstderr: {1}", output, error);
        var manifest = JsonNode.Parse(await File.ReadAllTextAsync(manifestPath))!.AsObject();
        ((string?)manifest["selection"]).Should().Be("off-gate");
        ((string?)manifest["headSha"]).Should().Be(await GitHeadAsync());
        manifest["expectedTrxTests"]!.AsArray()
            .Select(t => $"{(string?)t!["testClass"]}::{(string?)t["displayName"]}")
            .Should().BeEquivalentTo(GeneratedTests("off-gate"));
    }

    [TestMethod]
    public void Expected_InProcess_WritesTheSameManifestAsBuild_WithTheGivenHead()
    {
        using var temp = new TempDirFixture();
        var manifestPath = Path.Combine(temp.Path, "nested", "gate.json");
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = ExpectedCommand.Run(
            ["--selection", "gate", "--assembly", GeneratedAssembly, "--out", manifestPath, "--repo", RepoPath.Root],
            output,
            error,
            () => "abc123");

        exitCode.Should().Be(ExpectedCommand.Success, error.ToString());
        var suites = Directory.GetFiles(RepoPath.Resolve("tests/bdd/suites"), "*.yml")
            .Order(StringComparer.Ordinal)
            .Select(path => (Path.GetFileNameWithoutExtension(path), File.ReadAllText(path)))
            .ToArray();
        var built = AcceptanceExpected.Build("gate", suites, AcceptanceExpected.Reflect(typeof(Suite_RegoLanguage).Assembly), "abc123");
        File.ReadAllText(manifestPath).Should().Be(built.ToJson());
        built.ExpectedTrxTests.Should().NotBeEmpty("the gate selection has active cases");
        output.ToString().Should().Contain($"expected gate: {built.LedgerCases} ledger case(s)").And.Contain("headSha abc123");
    }

    [TestMethod]
    [DataRow(new[] { "--selection", "nightly", "--assembly", "a.dll", "--out", "m.json" }, "--selection must be one of gate, ci-only, off-gate, not 'nightly'")]
    [DataRow(new[] { "--selection", "off-gate", "--out", "m.json" }, "--selection, --assembly and --out are required")]
    [DataRow(new[] { "--selection", "off-gate", "--assembly", "a.dll", "--out" }, "option '--out' needs a value")]
    [DataRow(new[] { "--selection", "off-gate", "--assembly", "a.dll", "--out", "m.json", "--force" }, "unknown argument '--force'")]
    public void Expected_UsageError_ExitsTwo_AndWritesNothing(string[] args, string message)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = ExpectedCommand.Run(args, output, error, () => throw new AssertFailedException("a usage error resolves no head"));

        exitCode.Should().Be(ExpectedCommand.Usage);
        error.ToString().Should().Contain($"expected: {message}");
        output.ToString().Should().BeEmpty();
    }

    [TestMethod]
    public void Expected_MissingAssembly_ExitsOne_AndWritesNothing()
    {
        using var temp = new TempDirFixture();
        var manifestPath = Path.Combine(temp.Path, "m.json");
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = ExpectedCommand.Run(
            ["--selection", "off-gate", "--assembly", Path.Combine(temp.Path, "missing.dll"), "--out", manifestPath, "--repo", RepoPath.Root],
            output,
            error,
            () => "abc123");

        exitCode.Should().Be(ExpectedCommand.Failure);
        error.ToString().Should().Contain("build OpaNet.Acceptance.MsTest first");
        File.Exists(manifestPath).Should().BeFalse();
    }

    private static IEnumerable<string> GeneratedTests(string selection) =>
        AcceptanceExpected.Reflect(typeof(Suite_RegoLanguage).Assembly)
            .Where(m => m.Categories.Contains("active") && m.Categories.Contains(selection))
            .Select(m => $"{m.TestClass}::{m.DisplayName}");

    private static async Task<string> GitHeadAsync()
    {
        var start = new ProcessStartInfo("git")
        {
            CreateNoWindow = true,
            WorkingDirectory = RepoPath.Root,
            StandardOutputEncoding = new UTF8Encoding(false),
        };
        start.ArgumentList.Add("rev-parse");
        start.ArgumentList.Add("HEAD");
        var (exitCode, output, error) = await ChildProcess.RunAsync(start, TimeSpan.FromMinutes(1));
        exitCode.Should().Be(0, error);
        return output.Trim();
    }
}
