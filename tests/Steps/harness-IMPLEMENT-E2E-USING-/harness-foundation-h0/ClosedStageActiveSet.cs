// -----------------------------------------------------------------------
// <copyright file="ClosedStageActiveSet.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:IMPLEMENT-E2E-USING-" is not a legal C# identifier (':' and '-'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_IMPLEMENT_E2E_USING_.harness_foundation_h0;

using System.Text.RegularExpressions;
using FluentAssertions;

/// <summary>
/// The switch-on state the gate-run scenarios start from: a case carries <c>active</c> exactly when its stage tag names a
/// stage that <c>tests/bdd/stages.yaml</c> marks <c>closed</c> (HD-10). H0 closed with no case switched on; from the H1
/// closing candidate (Stage 2.4) on, the active set is the cases of the closed stages, so the gate-run counts are the
/// expansion of that set rather than zero.
/// </summary>
internal static class ClosedStageActiveSet
{
    // A flow list may wrap over several lines (CLI-003), so it is matched over the whole file.
    private static readonly Regex TagList = new(@"^[ \t]+tags:[ \t]*\[(?<tags>[^\]]*)\]", RegexOptions.CultureInvariant | RegexOptions.Multiline);

    /// <summary>The ids of the stages whose <c>status</c> is <c>closed</c>.</summary>
    /// <param name="stagesPath">The path of <c>stages.yaml</c>.</param>
    /// <returns>The closed stage ids.</returns>
    public static HashSet<string> ClosedStages(string stagesPath)
    {
        var closed = new HashSet<string>(StringComparer.Ordinal);
        string? current = null;
        foreach (var line in File.ReadLines(stagesPath))
        {
            if (Regex.Match(line, @"^\s+- id:\s*(?<id>\S+)") is { Success: true } id)
            {
                current = id.Groups["id"].Value;
            }
            else if (current is not null && Regex.IsMatch(line, @"^\s+status:\s*closed\s*$"))
            {
                closed.Add(current);
            }
        }

        closed.Should().Contain("stage-h0", "stages.yaml was read and H0 is closed");
        return closed;
    }

    /// <summary>
    /// Asserts that the cases under <paramref name="suitesDirectory"/> carrying <paramref name="tag"/> are exactly the
    /// cases whose stage tag names a closed stage, and that there are <paramref name="expected"/> of them.
    /// </summary>
    /// <param name="suitesDirectory">The suites directory.</param>
    /// <param name="stagesPath">The path of <c>stages.yaml</c>.</param>
    /// <param name="tag">The switch tag, <c>active</c>.</param>
    /// <param name="expected">The number of cases of the closed stages.</param>
    public static void AssertTaggedCasesAreTheClosedStageCases(string suitesDirectory, string stagesPath, string tag, int expected)
    {
        var closed = ClosedStages(stagesPath);
        var suites = Directory.GetFiles(suitesDirectory, "*.yml");
        suites.Should().NotBeEmpty();
        var tagLists = suites
            .SelectMany(file =>
            {
                var text = File.ReadAllText(file);
                return TagList.Matches(text).Select(m => (Case: $"{Path.GetFileName(file)}:{text.AsSpan(0, m.Index).Count('\n') + 1}", Match: m));
            })
            .Select(t => (t.Case, Tags: t.Match.Groups["tags"].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)))
            .ToList();
        tagLists.Should().Contain(t => t.Tags.Contains("pending"), "the case tag lists were read");
        var tagged = tagLists.Where(t => t.Tags.Contains(tag, StringComparer.Ordinal)).Select(t => t.Case).ToList();
        var ofClosedStages = tagLists.Where(t => t.Tags.Any(closed.Contains)).Select(t => t.Case).ToList();
        tagged.Should().BeEquivalentTo(ofClosedStages, "a case is switched on exactly when its stage is closed ({0})", string.Join(", ", closed.Order(StringComparer.Ordinal)));
        tagged.Should().HaveCount(expected, "the closed stages owe {0} cases", expected);
    }
}
