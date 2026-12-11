// -----------------------------------------------------------------------
// <copyright file="CliGoldenTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Cli.Tests;

using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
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

    private static readonly Regex CaseNamePattern = new("^[a-z]{3}-[0-9]{3}-[a-z0-9-]+$", RegexOptions.CultureInvariant);

    private static readonly Regex StageIdPattern = new("^stage-(h[0-9]+|pg-[0-9]{2})$", RegexOptions.CultureInvariant);

    private static readonly IReadOnlyList<PendingGolden> PendingRows =
        ParsePending(EmbeddedResources.ReadText(typeof(CliGoldenTests).Assembly, "cli-golden-pending.json"));

    // Rows repeating a golden are reported by PendingGoldens_NameRecordedGoldensWithCaseStageAndReason; the first one counts here.
    private static readonly Dictionary<string, PendingGolden> Pending =
        PendingRows.Where(r => r.Golden is not null).DistinctBy(r => r.Golden).ToDictionary(r => r.Golden, StringComparer.Ordinal);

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
    public void Command_MatchesGolden(string name) => AssertReplay(name, Pending.GetValueOrDefault(name));

    [TestMethod]
    public void PendingGoldens_NameRecordedGoldensWithCaseStageAndReason() =>
        PendingProblems(PendingRows, Cli.Sidecar.Goldens!).Should().BeEmpty("every cli-golden-pending.json row is well formed (D-31 (d))");

    [TestMethod]
    public void PendingRow_ForAGoldenTheProductMatches_FailsAskingToRemoveIt()
    {
        var row = new PendingGolden("parse-v1-contains.json", "par-014-parse-rego-v1-syntax", "stage-h3", "probe");

        var replay = () => AssertReplay(row.Golden, row);

        replay.Should().Throw<Exception>().WithMessage("*parse-v1-contains.json is listed in cli-golden-pending.json*so remove its row*");
        AssertReplay(row.Golden, pending: null);
    }

    // Controlled outcomes built from the recorded golden, so the check holds with any pending list, an empty one included
    // (D-31 (d)): one row per golden layout (stdout only, stdout plus a .stderr companion, and stream "all").
    [TestMethod]
    [DataRow("eval-authz.json")]
    [DataRow("check-broken.txt")]
    [DataRow("eval-bad-input.error.txt")]
    public void PendingRow_ForAMismatchedOutcome_PassesOnlyWhileListed(string name)
    {
        var entry = Cli.Sidecar.Goldens![name];
        var row = new PendingGolden(name, "cli-001-probe", "stage-h3", "probe");
        var (exit, stdout, stderr) = RecordedOutcome(name, entry);

        AssertOutcome(name, entry, pending: null, exit, stdout, stderr);
        var listedMatch = () => AssertOutcome(name, entry, row, exit, stdout, stderr);
        listedMatch.Should().Throw<Exception>().WithMessage($"*{name} is listed in cli-golden-pending.json*so remove its row*");

        var mismatches = new List<(string What, int Exit, string StdOut, string StdErr)>
        {
            ("exit code", exit + 1, stdout, stderr),
            ("stdout", exit, stdout + "differs\n", stderr),
        };
        if (entry.Stderr is not null || entry.Stream == "all")
        {
            mismatches.Add(("stderr", exit, stdout, stderr + "differs\n"));
        }

        foreach (var (what, e, o, r) in mismatches)
        {
            AssertOutcome(name, entry, row, e, o, r);
            var unlisted = () => AssertOutcome(name, entry, pending: null, e, o, r);
            unlisted.Should().Throw<AssertFailedException>("a differing {0} fails the full comparison of {1}", what, name);
        }
    }

    [TestMethod]
    public void ParsePending_AcceptsAnEmptyListAndRejectsADocumentWithoutPending()
    {
        var empty = ParsePending("""{"pending": []}""");
        empty.Should().BeEmpty();
        PendingProblems(empty, Cli.Sidecar.Goldens!).Should().BeEmpty();

        var missing = () => ParsePending("""{"rows": []}""");
        missing.Should().Throw<FormatException>().WithMessage("*'pending'*");
    }

    [TestMethod]
    [DataRow("""{"golden": "no-such-golden.json", "case": "par-009-parse-reserved-keywords", "stage": "stage-h3", "reason": "r"}""", "no-such-golden.json", "not a golden of goldens/cli.meta.json")]
    [DataRow("""{"golden": "parse-reserved-in-v1.json", "case": "par-009-parse-reserved-keywords", "stage": "stage-h3", "reason": " "}""", "parse-reserved-in-v1.json", "no reason")]
    [DataRow("""{"golden": "parse-reserved-in-v1.json", "case": "par-009-parse-reserved-keywords", "stage": "stage-x", "reason": "r"}""", "parse-reserved-in-v1.json", "stage 'stage-x'")]
    [DataRow("""{"golden": "parse-reserved-in-v1.json", "case": "PAR-009", "stage": "stage-h3", "reason": "r"}""", "parse-reserved-in-v1.json", "case 'PAR-009'")]
    public void PendingProblems_ReportsOneProblemNamingTheGolden(string row, string golden, string problem)
    {
        var problems = PendingProblems(ParsePending($$"""{"pending": [{{row}}]}"""), Cli.Sidecar.Goldens!);

        problems.Should().ContainSingle().Which.Should().StartWith(golden + ":").And.Contain(problem);
    }

    [TestMethod]
    public void PendingProblems_ReportsTwoRowsForOneGolden()
    {
        const string row = """{"golden": "parse-reserved-in-v1.json", "case": "par-009-parse-reserved-keywords", "stage": "stage-h3", "reason": "r"}""";

        var problems = PendingProblems(ParsePending($$"""{"pending": [{{row}}, {{row}}]}"""), Cli.Sidecar.Goldens!);

        problems.Should().ContainSingle().Which.Should().StartWith("parse-reserved-in-v1.json:").And.Contain("listed 2 times");
    }

    /// <summary>
    /// Parses <c>cli-golden-pending.json</c>: its <c>pending</c> rows in file order, duplicates kept for
    /// <see cref="PendingProblems"/>. An empty list is valid (D-31 (d)).
    /// </summary>
    /// <exception cref="FormatException">The document has no <c>pending</c> array.</exception>
    internal static IReadOnlyList<PendingGolden> ParsePending(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("pending", out var pending)
            || pending.ValueKind != JsonValueKind.Array)
        {
            throw new FormatException("cli-golden-pending.json: no 'pending' array");
        }

        return pending.Deserialize<List<PendingGolden>>()!;
    }

    /// <summary>
    /// The problems of the pending rows, each starting with the row's golden: a golden missing from
    /// <paramref name="goldens"/> or listed twice, and a malformed case name, stage id or empty reason.
    /// </summary>
    internal static IReadOnlyList<string> PendingProblems(IReadOnlyList<PendingGolden> pending, IReadOnlyDictionary<string, GoldenEntry> goldens)
    {
        var problems = new List<string>();
        foreach (var row in pending)
        {
            var golden = row.Golden ?? "(no golden)";
            if (row.Golden is null || !goldens.ContainsKey(row.Golden))
            {
                problems.Add($"{golden}: not a golden of goldens/cli.meta.json");
            }

            if (row.Case is null || !CaseNamePattern.IsMatch(row.Case))
            {
                problems.Add($"{golden}: case '{row.Case}' is not an acceptance case name");
            }

            if (row.Stage is null || !StageIdPattern.IsMatch(row.Stage))
            {
                problems.Add($"{golden}: stage '{row.Stage}' is not a ledger stage id (stage-hN or stage-pg-NN)");
            }

            if (string.IsNullOrWhiteSpace(row.Reason))
            {
                problems.Add($"{golden}: no reason says why opanet differs");
            }
        }

        problems.AddRange(pending
            .Where(r => r.Golden is not null)
            .GroupBy(r => r.Golden, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => $"{g.Key}: listed {g.Count()} times"));
        return problems;
    }

    /// <summary>
    /// Replays the golden <paramref name="name"/>. Unless <paramref name="pending"/> is set, it must match; when set, the
    /// full comparison still runs and must fail, so a closed gap cannot go unnoticed.
    /// </summary>
    private static void AssertReplay(string name, PendingGolden? pending)
    {
        var entry = Cli.Sidecar.Goldens![name];

        var (exit, stdout, stderr) = Run(ProductArgs(entry.Args), Files(entry));

        AssertOutcome(name, entry, pending, exit, stdout, stderr);
    }

    /// <summary>
    /// Checks one outcome of the golden <paramref name="name"/>'s command against it: it must match unless
    /// <paramref name="pending"/> is set, and then the full comparison must fail.
    /// </summary>
    private static void AssertOutcome(string name, GoldenEntry entry, PendingGolden? pending, int exit, string stdout, string stderr)
    {
        if (pending is not null)
        {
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

    /// <summary>The outcome <c>opa</c> recorded for the golden <paramref name="name"/>, rebuilt from the golden itself.</summary>
    private static (int Exit, string StdOut, string StdErr) RecordedOutcome(string name, GoldenEntry entry)
    {
        var golden = Golden(name).Replace("\r\n", "\n", StringComparison.Ordinal);
        switch (entry.Stream)
        {
            case null:
                return (entry.ExitCode, golden, entry.Stderr is null ? string.Empty : Golden(entry.Stderr));
            case "stderr":
                return (entry.ExitCode, string.Empty, golden);
            case "all":
                const string Out = "\n--- stdout\n", Err = "\n--- stderr\n";
                var o = golden.IndexOf(Out, StringComparison.Ordinal);
                var r = golden.IndexOf(Err, o + Out.Length, StringComparison.Ordinal);
                (o >= 0 && r >= 0).Should().BeTrue("{0} is in the exit/stdout/stderr layout", name);
                return (entry.ExitCode, golden[(o + Out.Length)..r], golden[(r + Err.Length)..]);
            default:
                throw new AssertFailedException($"{name}: unknown golden stream '{entry.Stream}'.");
        }
    }

    /// <summary>A row of <c>cli-golden-pending.json</c>: a golden the product does not reproduce yet, and who owns the gap.</summary>
    internal sealed record PendingGolden(
        [property: JsonPropertyName("golden")] string Golden,
        [property: JsonPropertyName("case")] string Case,
        [property: JsonPropertyName("stage")] string Stage,
        [property: JsonPropertyName("reason")] string Reason);
}
