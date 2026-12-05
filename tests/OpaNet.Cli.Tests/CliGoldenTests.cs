// -----------------------------------------------------------------------
// <copyright file="CliGoldenTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Cli.Tests;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;

/// <summary>
/// A12a: every command recorded in <c>goldens/cli.meta.json</c> (generated off-gate by
/// <c>scripts/regen-goldens.ps1</c> with <c>opa</c> 1.23.0) produces the committed stdout, stderr and exit code.
/// </summary>
[TestClass]
public sealed class CliGoldenTests
{
    private static readonly GoldenSet Cli = GoldenSet.Load(typeof(CliGoldenTests).Assembly, "cli");

    public static IEnumerable<object[]> Goldens => Cli.Sidecar.Goldens!.Keys.Order(StringComparer.Ordinal).Select(k => new object[] { k });

    [TestMethod]
    public void Goldens_AreNotStale() => Cli.AssertNotStale();

    [TestMethod]
    public void EvalAuthz_MatchesGoldenAndExitsZero()
    {
        var (exit, stdout, _) = Run(["eval", "-d", "policy/", "-i", "input.json", "data.authz.allow", "--format", "json"]);

        stdout.Should().Be(Golden("eval-authz.json"));
        exit.Should().Be(ExitCodes.Ok);
    }

    [TestMethod]
    [DynamicData(nameof(Goldens))]
    public void Command_MatchesGolden(string name)
    {
        var entry = Cli.Sidecar.Goldens![name];

        // The goldens come from opa 1.23.0, whose language is Rego v1; under v2 `not` lowers to a body (parse differs).
        var (exit, stdout, stderr) = Run([.. entry.Args, "--rego-version", "1"]);

        SnapshotAssert.Matches(Golden(name), stdout, name);
        if (entry.Stderr is not null)
        {
            SnapshotAssert.Matches(Golden(entry.Stderr), stderr, entry.Stderr);
        }

        exit.Should().Be(entry.ExitCode, "stderr: {0}", stderr);
    }

    internal static (int Exit, string StdOut, string StdErr) Run(string[] args)
    {
        var files = new InMemoryFileSystemView(Cli.Inputs.Select(i => KeyValuePair.Create(i.Key, EmbeddedCorpus.Text(i.Value))));
        var console = new StringConsole();
        var exit = CliApp.Run(args, console, files);
        return (exit, console.StdOut, console.StdErr);
    }

    private static string Golden(string name) => EmbeddedCorpus.Text(Cli.Goldens[name]);
}
