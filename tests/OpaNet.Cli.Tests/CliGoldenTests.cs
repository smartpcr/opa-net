// -----------------------------------------------------------------------
// <copyright file="CliGoldenTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Cli.Tests;

using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;

/// <summary>
/// A12a: every command recorded in <c>goldens/cli.meta.json</c> (generated off-gate by
/// <c>scripts/regen-goldens.ps1</c> with <c>opa</c> 1.23.0), replayed in the directory <c>opa</c> ran in, produces the
/// committed output of the stream the golden holds and the recorded exit code. A golden listed in
/// <c>cli-golden-pending.json</c> belongs to a pending acceptance case whose stage closes the gap; it must still differ.
/// </summary>
[TestClass]
public sealed class CliGoldenTests
{
    private static readonly GoldenSet Cli = GoldenSet.Load(typeof(CliGoldenTests).Assembly, "cli");

    private static readonly Dictionary<string, PendingGolden> Pending = LoadPending();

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

        var (exit, stdout, stderr) = Run(ProductArgs(entry.Args), Files(entry));

        if (Pending.TryGetValue(name, out var pending))
        {
            // The full comparison still runs; the product must not match yet, so a closed gap cannot go unnoticed.
            var compare = () => AssertMatchesGolden(name, entry, exit, stdout, stderr);
            compare.Should().Throw<AssertFailedException>(
                "{0} is listed in cli-golden-pending.json ({1}, {2}: {3}); it now matches opa 1.23.0, so remove its row",
                name,
                pending.Case,
                pending.Stage,
                pending.Reason);
            return;
        }

        AssertMatchesGolden(name, entry, exit, stdout, stderr);
    }

    [TestMethod]
    public void PendingGoldens_NameRecordedGoldensWithCaseStageAndReason()
    {
        Pending.Should().NotBeEmpty();
        foreach (var (name, row) in Pending)
        {
            Cli.Sidecar.Goldens.Should().ContainKey(name, "every pending row names a golden of goldens/cli.meta.json");
            row.Case.Should().MatchRegex("^[a-z]{3}-[0-9]{3}-[a-z0-9-]+$", "{0} names the acceptance case comparing it", name);
            row.Stage.Should().MatchRegex("^stage-(h[0-9]+|pg-[0-9]{2})$", "{0} names the ledger stage that switches the case on", name);
            row.Reason.Should().NotBeNullOrWhiteSpace("{0} says why opanet differs", name);
        }
    }

    [TestMethod]
    public void ProductArgs_MapsCompatibleToRegoVersionAndDefaultsToOpasV1()
    {
        ProductArgs(["parse", "--compatible", "v2", "p.rego"]).Should().Equal("parse", "--rego-version", "2", "p.rego");
        ProductArgs(["parse", "--compatible=v1", "p.rego"]).Should().Equal("parse", "--rego-version", "1", "p.rego");
        ProductArgs(["parse", "p.rego"]).Should().Equal("parse", "p.rego", "--rego-version", "1");
    }

    [TestMethod]
    public void Files_AreKeyedRelativeToTheDirectoryOpaRanIn()
    {
        var cwd = Files(Cli.Sidecar.Goldens!["eval-missing-input.json"]).Select(f => f.Key).ToList();
        cwd.Should().Contain("x.rego").And.NotContain(k => k.StartsWith("eval-missing-input/", StringComparison.Ordinal));
        cwd.Should().NotContain("input.json", "only the files under the command's cwd are reachable");

        var root = Files(Cli.Sidecar.Goldens!["eval-authz.json"]).Select(f => f.Key).ToList();
        root.Should().Contain(["policy/authz.rego", "input.json"]);

        var staged = Files(new GoldenEntry { Inputs = [], Stage = new GoldenStage { From = "policy", To = "set" } }).Select(f => f.Key).ToList();
        staged.Should().Equal("set/authz.rego");
    }

    private static void AssertMatchesGolden(string name, GoldenEntry entry, int exit, string stdout, string stderr)
    {
        switch (entry.Stream)
        {
            case null:
                SnapshotAssert.Matches(Golden(name), stdout, name);
                if (entry.Stderr is not null)
                {
                    SnapshotAssert.Matches(Golden(entry.Stderr), stderr, entry.Stderr);
                }

                break;
            case "stderr":
                SnapshotAssert.Matches(Golden(name), stderr, name);
                stdout.Should().BeEmpty("opa wrote nothing to stdout for {0}", name);
                break;
            case "all":
                SnapshotAssert.Matches(Golden(name), GoldenEntry.FormatAll(exit, stdout, stderr), name);
                break;
            default:
                Assert.Fail($"{name}: unknown golden stream '{entry.Stream}' (stdout, stderr or all).");
                break;
        }

        exit.Should().Be(entry.ExitCode, "stderr: {0}", stderr);
    }

    /// <summary>
    /// Translates an oracle invocation into opanet's: opa's <c>--compatible vN</c> is <c>--rego-version N</c>
    /// (feature-parity PD-7, <c>cli/commands.json</c>), and without either the language is opa 1.23.0's, Rego v1
    /// (opanet defaults to v2, under which <c>not</c> lowers to a body and the parse differs).
    /// </summary>
    internal static string[] ProductArgs(IReadOnlyList<string> args)
    {
        var result = new List<string>(args.Count + 2);
        for (var i = 0; i < args.Count; i++)
        {
            var version = args[i] == "--compatible" && i + 1 < args.Count ? args[++i]
                : args[i].StartsWith("--compatible=", StringComparison.Ordinal) ? args[i]["--compatible=".Length..]
                : null;
            if (version is null)
            {
                result.Add(args[i]);
                continue;
            }

            version.Should().MatchRegex("^v[0-9]+$", "opa's --compatible takes a language version such as v1");
            result.AddRange(["--rego-version", version[1..]]);
        }

        if (!result.Any(a => a == "--rego-version" || a.StartsWith("--rego-version=", StringComparison.Ordinal)))
        {
            result.AddRange(["--rego-version", "1"]);
        }

        return [.. result];
    }

    /// <summary>
    /// The files <c>opa</c> saw, keyed relative to the directory it ran in: the inputs under the entry's
    /// <see cref="GoldenEntry.Cwd"/>, or its <see cref="GoldenEntry.Stage"/> copy, or every input when it ran in the root.
    /// </summary>
    internal static IEnumerable<KeyValuePair<string, string>> Files(GoldenEntry entry)
    {
        var (from, to) = entry.Stage is { } stage ? (stage.From.TrimEnd('/') + "/", stage.To.TrimEnd('/') + "/")
            : entry.Cwd is { Length: > 0 } cwd ? (cwd.TrimEnd('/') + "/", string.Empty)
            : (string.Empty, string.Empty);
        return Cli.Inputs
            .Where(i => i.Key.StartsWith(from, StringComparison.Ordinal))
            .Select(i => KeyValuePair.Create(to + i.Key[from.Length..], EmbeddedCorpus.Text(i.Value)));
    }

    internal static (int Exit, string StdOut, string StdErr) Run(string[] args) =>
        Run(args, Cli.Inputs.Select(i => KeyValuePair.Create(i.Key, EmbeddedCorpus.Text(i.Value))));

    private static (int Exit, string StdOut, string StdErr) Run(string[] args, IEnumerable<KeyValuePair<string, string>> inputs)
    {
        var files = new InMemoryFileSystemView(inputs);
        var console = new StringConsole();
        var exit = CliApp.Run(args, console, files);
        return (exit, console.StdOut, console.StdErr);
    }

    private static string Golden(string name) => EmbeddedCorpus.Text(Cli.Goldens[name]);

    private static Dictionary<string, PendingGolden> LoadPending()
    {
        using var document = JsonDocument.Parse(EmbeddedResources.ReadText(typeof(CliGoldenTests).Assembly, "cli-golden-pending.json"));
        var rows = document.RootElement.GetProperty("pending").Deserialize<List<PendingGolden>>()!;
        var map = new Dictionary<string, PendingGolden>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            map.Add(row.Golden, row);
        }

        return map;
    }

    /// <summary>A row of <c>cli-golden-pending.json</c>: a golden the product does not reproduce yet, and who owns the gap.</summary>
    private sealed record PendingGolden(
        [property: JsonPropertyName("golden")] string Golden,
        [property: JsonPropertyName("case")] string Case,
        [property: JsonPropertyName("stage")] string Stage,
        [property: JsonPropertyName("reason")] string Reason);
}
