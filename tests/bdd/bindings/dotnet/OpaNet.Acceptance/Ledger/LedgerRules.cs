// -----------------------------------------------------------------------
// <copyright file="LedgerRules.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Ledger;

using System.Text;

/// <summary>The stage a case belongs to, or why none could be derived.</summary>
/// <param name="StageId">The stage tag the case must carry; null for Defer/Out cases or when derivation failed.</param>
/// <param name="Errors">Why derivation failed; empty on success.</param>
public sealed record StageDerivation(string? StageId, IReadOnlyList<string> Errors);

/// <summary>
/// The ledger rules of the H0 stage (tech-spec 3.2, HC-21, HC-26): which stage a case is owed by, and the
/// node-span rewrite that adds the switch and stage tags without touching any other byte of the suite (AD-6, F-8).
/// </summary>
public static class LedgerRules
{
    /// <summary>The first harness stage that may hold a <c>ci-only</c> case (HC-21).</summary>
    public const int CiOnlyMinimumRank = 5;

    /// <summary>
    /// Derives the stage of <paramref name="testCase"/>: none for Defer/Out; the product stage that lists its
    /// catalog id; otherwise the latest harness stage among the providers of the actions it uses, no earlier than H5
    /// for a <c>ci-only</c> case and no earlier than a stage whose vendored fixtures it references.
    /// </summary>
    /// <param name="testCase">The case.</param>
    /// <param name="ledger">The stage ledger.</param>
    /// <returns>The derived stage.</returns>
    public static StageDerivation Derive(LedgerCase testCase, StageLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(testCase);
        ArgumentNullException.ThrowIfNull(ledger);
        var tags = testCase.Tags;
        if (!tags.OwesStage)
        {
            return new StageDerivation(null, []);
        }

        if (tags.CatalogId is { } catalogId && ledger.ProductStageOf(catalogId) is { } product)
        {
            return new StageDerivation(product.Id, []);
        }

        var errors = new List<string>();
        var rank = 0;
        foreach (var action in testCase.AllActions)
        {
            var provider = ledger.ProviderOf(action);
            if (provider is null)
            {
                errors.Add($"action '{action}' has no provider stage in stages.yaml");
            }
            else if (provider.HarnessRank < 0)
            {
                errors.Add($"action '{action}' is provided by '{provider.Id}', which is not a harness stage");
            }
            else
            {
                rank = Math.Max(rank, provider.HarnessRank);
            }
        }

        if (string.Equals(tags.Gating, "ci-only", StringComparison.Ordinal))
        {
            rank = Math.Max(rank, CiOnlyMinimumRank);
        }

        foreach (var stage in ledger.Stages.Where(s => s.HarnessRank > rank && s.Fixtures.Count > 0))
        {
            if (testCase.Values.Any(v => stage.Fixtures.Any(f => v.StartsWith(f, StringComparison.Ordinal))))
            {
                rank = stage.HarnessRank;
            }
        }

        if (errors.Count > 0)
        {
            return new StageDerivation(null, errors);
        }

        return ledger.Harness(rank) is { } harness
            ? new StageDerivation(harness.Id, [])
            : new StageDerivation(null, [$"no harness stage stage-h{rank} in stages.yaml"]);
    }

    /// <summary>
    /// Rewrites <paramref name="suite"/> so every case carries exactly one switch tag (<c>pending</c> is added when
    /// missing; an existing <c>active</c> is kept) and every Cover/Merge case its derived stage tag, appended after the
    /// vote. Only the <c>tags</c> spans change; a case whose tags are already right is left byte for byte.
    /// </summary>
    /// <param name="suite">The suite.</param>
    /// <param name="ledger">The stage ledger.</param>
    /// <param name="errors">Receives one message per case that could not be rewritten.</param>
    /// <returns>The rewritten text; equal to <see cref="LedgerSuite.Text"/> when nothing changes.</returns>
    public static string Rewrite(LedgerSuite suite, StageLedger ledger, List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(suite);
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(errors);
        var edits = new List<(int Start, int End, string Replacement)>();
        foreach (var testCase in suite.Cases)
        {
            // Stage tags are what the rewrite repairs, so they are left out of the pre-check.
            var problems = TagSet.Parse(testCase.Tags.Tags.Where((_, i) => testCase.Tags.Kinds[i] != TagKind.Stage))
                .Validate(testCase.Name, requireLedgerTags: false);
            var derivation = Derive(testCase, ledger);
            if (problems.Count > 0 || derivation.Errors.Count > 0)
            {
                errors.AddRange(problems.Concat(derivation.Errors).Select(p => $"{suite.Name}: {testCase.Name}: {p}"));
                continue;
            }

            edits.AddRange(CaseEdits(testCase, derivation.StageId));
        }

        return ApplyEdits(suite.Text, edits);
    }

    /// <summary>
    /// Switches on the cases of <paramref name="stageId"/>: every case whose stage tag is <paramref name="stageId"/>
    /// has its <c>pending</c> switch tag replaced by <c>active</c>, in place, so every other byte of the suite is kept.
    /// A case already <c>active</c>, and every case without that stage tag (Defer, Out, other stages), is left alone,
    /// so a second run returns its input unchanged.
    /// </summary>
    /// <param name="suite">The suite.</param>
    /// <param name="stageId">The stage being closed.</param>
    /// <param name="errors">Receives one message per case of the stage whose tag set is not well-formed; such a case is not switched on.</param>
    /// <returns>The rewritten text; equal to <see cref="LedgerSuite.Text"/> when nothing changes.</returns>
    public static string Activate(LedgerSuite suite, string stageId, List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(suite);
        ArgumentNullException.ThrowIfNull(stageId);
        ArgumentNullException.ThrowIfNull(errors);
        var edits = new List<(int Start, int End, string Replacement)>();
        foreach (var testCase in suite.Cases.Where(c => c.Tags.Stages.Contains(stageId, StringComparer.Ordinal)))
        {
            var problems = testCase.Tags.Validate(testCase.Name, requireLedgerTags: true);
            if (problems.Count > 0)
            {
                errors.AddRange(problems.Select(p => $"{suite.Name}: {testCase.Name}: {p}"));
                continue;
            }

            var index = IndexesOf(testCase.Tags.Kinds, TagKind.Switch)[0];
            var item = testCase.TagsSpan.Items[index];
            if (string.Equals(item.Value, TagSet.Pending, StringComparison.Ordinal))
            {
                edits.Add((item.Start, item.End, InQuotesOf(suite.Text, item, TagSet.Active)));
            }
        }

        return ApplyEdits(suite.Text, edits);
    }

    /// <summary>
    /// Switches off the cases of <paramref name="stageId"/>, the inverse of <see cref="Activate"/>: every case whose
    /// stage tag is <paramref name="stageId"/> has its <c>active</c> switch tag replaced by <c>pending</c>, in place, so
    /// every other byte of the suite is kept. A case already <c>pending</c>, and every case without that stage tag, is
    /// left alone (tech-spec section 9).
    /// </summary>
    /// <param name="suite">The suite.</param>
    /// <param name="stageId">The stage being reopened.</param>
    /// <param name="errors">Receives one message per case of the stage whose tag set is not well-formed; such a case is not switched off.</param>
    /// <returns>The rewritten text; equal to <see cref="LedgerSuite.Text"/> when nothing changes.</returns>
    public static string Reopen(LedgerSuite suite, string stageId, List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(suite);
        ArgumentNullException.ThrowIfNull(stageId);
        ArgumentNullException.ThrowIfNull(errors);
        var edits = new List<(int Start, int End, string Replacement)>();
        foreach (var testCase in suite.Cases.Where(c => c.Tags.Stages.Contains(stageId, StringComparer.Ordinal)))
        {
            var problems = testCase.Tags.Validate(testCase.Name, requireLedgerTags: true);
            if (problems.Count > 0)
            {
                errors.AddRange(problems.Select(p => $"{suite.Name}: {testCase.Name}: {p}"));
                continue;
            }

            var index = IndexesOf(testCase.Tags.Kinds, TagKind.Switch)[0];
            var item = testCase.TagsSpan.Items[index];
            if (string.Equals(item.Value, TagSet.Active, StringComparison.Ordinal))
            {
                edits.Add((item.Start, item.End, InQuotesOf(suite.Text, item, TagSet.Pending)));
            }
        }

        return ApplyEdits(suite.Text, edits);
    }

    // The switch tag's replacement keeps the token's quoting ('active', "active" or plain), so a reopen followed by an
    // activation returns the suite byte for byte.
    private static string InQuotesOf(string text, FlowItem item, string value)
    {
        var quote = text[item.Start];
        return quote is '\'' or '"' ? $"{quote}{value}{quote}" : value;
    }

    private static string ApplyEdits(string original, List<(int Start, int End, string Replacement)> edits)
    {
        if (edits.Count == 0)
        {
            return original;
        }

        var text = new StringBuilder(original);
        foreach (var edit in edits.OrderByDescending(e => e.Start).ThenByDescending(e => e.End))
        {
            text.Remove(edit.Start, edit.End - edit.Start);
            text.Insert(edit.Start, edit.Replacement);
        }

        return text.ToString();
    }

    private static IEnumerable<(int Start, int End, string Replacement)> CaseEdits(LedgerCase testCase, string? stageId)
    {
        var items = testCase.TagsSpan.Items;
        var kinds = testCase.Tags.Kinds;
        var vote = IndexesOf(kinds, TagKind.Vote)[0];
        var switches = IndexesOf(kinds, TagKind.Switch);
        var stages = IndexesOf(kinds, TagKind.Stage);
        var insertion = new StringBuilder();
        if (switches.Count == 0)
        {
            insertion.Append(", ").Append(TagSet.Pending);
        }

        var removals = new List<int>();
        if (stageId is null)
        {
            removals.AddRange(stages);
        }
        else if (stages.Count == 0)
        {
            insertion.Append(", ").Append(stageId);
        }
        else
        {
            if (!string.Equals(items[stages[0]].Value, stageId, StringComparison.Ordinal))
            {
                yield return (items[stages[0]].Start, items[stages[0]].End, stageId);
            }

            removals.AddRange(stages.Skip(1));
        }

        foreach (var index in removals)
        {
            yield return index > 0
                ? (items[index - 1].End, items[index].End, string.Empty)
                : (items[index].Start, index + 1 < items.Count ? items[index + 1].Start : items[index].End, string.Empty);
        }

        if (insertion.Length > 0)
        {
            var anchor = switches.Count == 0 ? vote : switches[^1];
            yield return (items[anchor].End, items[anchor].End, insertion.ToString());
        }
    }

    private static List<int> IndexesOf(IReadOnlyList<TagKind> kinds, TagKind kind)
    {
        var result = new List<int>();
        for (var i = 0; i < kinds.Count; i++)
        {
            if (kinds[i] == kind)
            {
                result.Add(i);
            }
        }

        return result;
    }
}
