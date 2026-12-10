// -----------------------------------------------------------------------
// <copyright file="HarnessBaselineCapture.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.TestFixtures;

/// <summary>
/// Capture tooling for the preservation baselines of the conformance runner move (architecture 9.5, move
/// <c>H2-conformance-core</c>). On the gate it writes every baseline file into a <see cref="TempDirFixture"/> and proves
/// the capture is deterministic; off-gate, with <see cref="CaptureDirectoryVariable"/> set, it writes the same files
/// into that directory for <c>testdata/harness-baselines/conformance/</c>. Marked <see cref="BaselineInfrastructureAttribute"/>
/// so it never appears in the moved-test inventory it writes.
/// </summary>
[TestClass]
[BaselineInfrastructure]
public sealed class HarnessBaselineCapture
{
    /// <summary>Directory that receives the baselines off-gate; no workflow sets it, so the gate writes to a temp directory.</summary>
    public const string CaptureDirectoryVariable = "OPANET_CAPTURE_BASELINES";

    /// <summary>The outcome baseline: one line per corpus case, then the summary metrics.</summary>
    public const string OutcomesFile = "conformance-outcomes.v1.txt";

    /// <summary>The public surface of every type that moves.</summary>
    public const string ApiFile = "conformance-api.v1.txt";

    /// <summary>The test inventory of this assembly, without infrastructure classes.</summary>
    public const string InventoryFile = "moved-test-inventory.v1.txt";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Gets the baseline files this capture writes, in write order.</summary>
    public static IReadOnlyList<string> Files { get; } = [OutcomesFile, ApiFile, InventoryFile];

    /// <summary>
    /// Gets the types declared in the files that move to <c>OpaNet.Conformance.Core</c> (the twelve named by
    /// architecture 9.5 and the records and enums declared beside them).
    /// </summary>
    public static IReadOnlyList<Type> MovedTypes { get; } =
    [
        typeof(CaseBuiltins),
        typeof(ComparisonResult),
        typeof(ConformanceActual),
        typeof(ConformanceActualKind),
        typeof(ConformanceCase),
        typeof(ConformanceCaseLoader),
        typeof(ConformanceCorpus),
        typeof(ConformanceOutcome),
        typeof(ConformanceOutcomeKind),
        typeof(ConformanceRunner),
        typeof(ConformanceSummary),
        typeof(EvaluatorConformanceTarget),
        typeof(Exclusion),
        typeof(ExclusionsFile),
        typeof(FacadeConformanceTarget),
        typeof(IConformanceTarget),
        typeof(NotReadyTarget),
        typeof(ResultComparer),
    ];

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void CaptureConformanceBaselines()
    {
        using var scratch = new TempDirFixture();
        var requested = Environment.GetEnvironmentVariable(CaptureDirectoryVariable);
        var target = string.IsNullOrWhiteSpace(requested) ? scratch.Combine("capture") : Path.GetFullPath(requested);
        var rerun = scratch.Combine("rerun");

        WriteBaselines(target);
        WriteBaselines(rerun);

        var problems = new List<string>();
        foreach (var file in Files)
        {
            var first = Path.Combine(target, file);
            var second = Path.Combine(rerun, file);
            if (!File.Exists(first) || !File.Exists(second))
            {
                problems.Add($"{file}: not written");
                continue;
            }

            var bytes = File.ReadAllBytes(first);
            if (bytes.Length == 0)
            {
                problems.Add($"{file}: empty");
                continue;
            }

            var comparison = GoldenComparer.Compare(bytes, File.ReadAllBytes(second), []);
            if (!comparison.Match)
            {
                problems.Add($"{file}: differs between two consecutive runs: {comparison.Diff}");
                continue;
            }

            this.TestContext.WriteLine($"baseline.{file} bytes={bytes.Length} sha256={Convert.ToHexStringLower(SHA256.HashData(bytes))}");
        }

        this.TestContext.WriteLine($"baseline.directory={(string.IsNullOrWhiteSpace(requested) ? "<temp>" : target)}");
        Assert.AreEqual(0, problems.Count, string.Join(Environment.NewLine, problems));
    }

    /// <summary>Writes every baseline file into <paramref name="directory"/> (UTF-8 without BOM, <c>\n</c> line ends).</summary>
    public static void WriteBaselines(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, OutcomesFile), DescribeOutcomes(), Utf8NoBom);
        File.WriteAllText(Path.Combine(directory, ApiFile), ApiSurface.Describe(MovedTypes), Utf8NoBom);
        File.WriteAllText(Path.Combine(directory, InventoryFile), TestInventory.Describe(typeof(HarnessBaselineCapture).Assembly), Utf8NoBom);
    }

    /// <summary>
    /// Runs the whole embedded corpus through <see cref="ConformanceCorpus.Target"/> and returns one
    /// <c>&lt;id&gt;\t&lt;kind&gt;\t&lt;message&gt;</c> line per case (ordinal-sorted; a <see langword="null"/>
    /// message is <c>&lt;null&gt;</c>), then the ordinal-sorted <see cref="ConformanceSummary.MetricLines"/>.
    /// </summary>
    public static string DescribeOutcomes()
    {
        var cases = ConformanceCorpus.Cases;
        var outcomes = cases.Select(c => ConformanceRunner.Run(c, ConformanceCorpus.Target, ConformanceCorpus.Exclusions)).ToList();
        var caseLines = cases
            .Select((c, i) => string.Join('\t', Escape(c.Id), outcomes[i].Kind.ToString(), outcomes[i].Message is { } m ? Escape(m) : "<null>"))
            .Order(StringComparer.Ordinal);
        var metricLines = ConformanceSummary.FromOutcomes(cases, outcomes).MetricLines().Order(StringComparer.Ordinal);

        var builder = new StringBuilder();
        foreach (var line in caseLines.Concat(metricLines))
        {
            builder.Append(line).Append('\n');
        }

        return builder.ToString();
    }

    // One case per line: control characters inside an id or a message are written as escapes.
    private static string Escape(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            _ = c switch
            {
                '\\' => builder.Append("\\\\"),
                '\t' => builder.Append("\\t"),
                '\r' => builder.Append("\\r"),
                '\n' => builder.Append("\\n"),
                _ when char.IsControl(c) => builder.Append(CultureInfo.InvariantCulture, $"\\u{(int)c:x4}"),
                _ => builder.Append(c),
            };
        }

        return builder.ToString();
    }
}
