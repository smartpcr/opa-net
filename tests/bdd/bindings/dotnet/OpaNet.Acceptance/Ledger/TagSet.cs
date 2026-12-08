// -----------------------------------------------------------------------
// <copyright file="TagSet.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Ledger;

using System.Text.RegularExpressions;

/// <summary>The field of the case tag set (architecture 3.1) a tag belongs to.</summary>
public enum TagKind
{
    /// <summary>A tag outside the vocabulary.</summary>
    Unknown,

    /// <summary>The catalog id, for example <c>STO-001</c>.</summary>
    CatalogId,

    /// <summary><c>p0</c>, <c>p1</c> or <c>p2</c>.</summary>
    Priority,

    /// <summary>An OpaNet scenario id, <c>PAR-*</c> or <c>E2E-P*</c>.</summary>
    ScenarioId,

    /// <summary>The proof tier, for example <c>in-process</c>.</summary>
    Tier,

    /// <summary><c>gate</c>, <c>ci-only</c> or <c>off-gate</c>.</summary>
    Gating,

    /// <summary><c>existing</c>, <c>planned</c>, <c>new</c> or <c>scope-gated</c>.</summary>
    Coverage,

    /// <summary><c>cover</c>, <c>defer</c>, <c>merge</c> or <c>out</c>.</summary>
    Vote,

    /// <summary><c>stage-hN</c> or <c>stage-pg-NN</c>.</summary>
    Stage,

    /// <summary><c>pending</c> or <c>active</c>.</summary>
    Switch,
}

/// <summary>
/// A case's own tags classified by vocabulary (architecture 3.1, AD-6): no field is found by its position, so the
/// ledger tags can be appended after the vote without breaking the other readers.
/// </summary>
public sealed partial class TagSet
{
    /// <summary>The switch tag of a case that has not been switched on.</summary>
    public const string Pending = "pending";

    /// <summary>The switch tag of a case that runs on the gate.</summary>
    public const string Active = "active";

    private static readonly HashSet<string> Priorities = new(StringComparer.Ordinal) { "p0", "p1", "p2" };

    private static readonly HashSet<string> TierTags = new(StringComparer.Ordinal)
    {
        "in-process", "golden", "local-fs", "loopback-http", "designer-host", "process", "container",
    };

    private static readonly HashSet<string> GatingTags = new(StringComparer.Ordinal) { "gate", "ci-only", "off-gate" };

    private static readonly HashSet<string> CoverageTags = new(StringComparer.Ordinal) { "existing", "planned", "new", "scope-gated" };

    private static readonly HashSet<string> VoteTags = new(StringComparer.Ordinal) { "cover", "defer", "merge", "out" };

    private static readonly HashSet<string> SwitchTags = new(StringComparer.Ordinal) { Pending, Active };

    private TagSet(IReadOnlyList<string> tags)
    {
        this.Tags = tags;
        this.Kinds = tags.Select(Classify).ToArray();
    }

    /// <summary>Gets the tags in suite order.</summary>
    public IReadOnlyList<string> Tags { get; }

    /// <summary>Gets the field of each tag, index for index with <see cref="Tags"/>.</summary>
    public IReadOnlyList<TagKind> Kinds { get; }

    /// <summary>Gets the catalog id, or null when there is none or more than one.</summary>
    public string? CatalogId => this.Single(TagKind.CatalogId);

    /// <summary>Gets the priority, or null when there is none or more than one.</summary>
    public string? Priority => this.Single(TagKind.Priority);

    /// <summary>Gets the OpaNet scenario ids.</summary>
    public IReadOnlyList<string> ScenarioIds => this.All(TagKind.ScenarioId);

    /// <summary>Gets the proof tiers.</summary>
    public IReadOnlyList<string> Tiers => this.All(TagKind.Tier);

    /// <summary>Gets the gating tag, or null when there is none or more than one.</summary>
    public string? Gating => this.Single(TagKind.Gating);

    /// <summary>Gets the coverage tags.</summary>
    public IReadOnlyList<string> Coverage => this.All(TagKind.Coverage);

    /// <summary>Gets the vote, or null when there is none or more than one.</summary>
    public string? Vote => this.Single(TagKind.Vote);

    /// <summary>Gets the stage tags (well-formed sets have at most one).</summary>
    public IReadOnlyList<string> Stages => this.All(TagKind.Stage);

    /// <summary>Gets the switch tags (well-formed sets have exactly one).</summary>
    public IReadOnlyList<string> Switches => this.All(TagKind.Switch);

    /// <summary>Gets the tags outside the vocabulary.</summary>
    public IReadOnlyList<string> Unknown => this.All(TagKind.Unknown);

    /// <summary>Gets a value indicating whether the vote is <c>cover</c> or <c>merge</c>, so the case owes a stage.</summary>
    public bool OwesStage => this.Vote is "cover" or "merge";

    /// <summary>Classifies <paramref name="tags"/> by vocabulary.</summary>
    /// <param name="tags">The case's own tags in suite order.</param>
    /// <returns>The classified tag set.</returns>
    public static TagSet Parse(IEnumerable<string> tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        return new TagSet(tags.ToArray());
    }

    /// <summary>Returns the field <paramref name="tag"/> belongs to.</summary>
    /// <param name="tag">One tag.</param>
    /// <returns>Its field, or <see cref="TagKind.Unknown"/>.</returns>
    public static TagKind Classify(string tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        if (Priorities.Contains(tag))
        {
            return TagKind.Priority;
        }

        if (TierTags.Contains(tag))
        {
            return TagKind.Tier;
        }

        if (GatingTags.Contains(tag))
        {
            return TagKind.Gating;
        }

        if (CoverageTags.Contains(tag))
        {
            return TagKind.Coverage;
        }

        if (VoteTags.Contains(tag))
        {
            return TagKind.Vote;
        }

        if (SwitchTags.Contains(tag))
        {
            return TagKind.Switch;
        }

        if (IsStageTag(tag))
        {
            return TagKind.Stage;
        }

        if (CatalogIdPattern().IsMatch(tag))
        {
            return TagKind.CatalogId;
        }

        return ScenarioIdPattern().IsMatch(tag) ? TagKind.ScenarioId : TagKind.Unknown;
    }

    /// <summary>Returns whether <paramref name="tag"/> is a stage tag, <c>stage-hN</c> or <c>stage-pg-NN</c>.</summary>
    /// <param name="tag">One tag.</param>
    /// <returns>True for a stage tag.</returns>
    public static bool IsStageTag(string tag) => StagePattern().IsMatch(tag);

    /// <summary>
    /// Checks the set against the cardinalities of architecture 3.1. With <paramref name="requireLedgerTags"/> the
    /// switch and stage tags are required too (after <c>ledger apply</c>); without it they are only checked when present.
    /// </summary>
    /// <param name="caseName">The case name, whose prefix must be the catalog id.</param>
    /// <param name="requireLedgerTags">Whether the switch and stage tags must be present.</param>
    /// <returns>One message per broken rule; empty when the set is well-formed.</returns>
    public IReadOnlyList<string> Validate(string? caseName, bool requireLedgerTags)
    {
        var errors = new List<string>();
        foreach (var duplicate in this.Tags.GroupBy(t => t, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            errors.Add($"tag '{duplicate.Key}' appears {duplicate.Count()} times");
        }

        foreach (var unknown in this.Unknown)
        {
            errors.Add($"tag '{unknown}' is outside the case tag vocabulary");
        }

        this.ExpectCount(errors, TagKind.CatalogId, "catalog id", 1, 1);
        this.ExpectCount(errors, TagKind.Priority, "priority", 1, 1);
        this.ExpectCount(errors, TagKind.Tier, "tier", 1, int.MaxValue);
        this.ExpectCount(errors, TagKind.Gating, "gating", 1, 1);
        this.ExpectCount(errors, TagKind.Coverage, "coverage", 1, 2);
        this.ExpectCount(errors, TagKind.Vote, "vote", 1, 1);

        if (this.CatalogId is { } catalogId && caseName is not null
            && !caseName.StartsWith(catalogId.ToLowerInvariant() + "-", StringComparison.Ordinal))
        {
            errors.Add($"catalog id '{catalogId}' is not the prefix of the case name '{caseName}'");
        }

        var switches = this.Switches.Count;
        if (switches > 1 || (requireLedgerTags && switches == 0))
        {
            errors.Add($"expected exactly one switch tag (pending or active), found {switches}");
        }

        if (this.Vote is "defer" or "out" && this.Switches.Contains(Active, StringComparer.Ordinal))
        {
            errors.Add($"a '{this.Vote}' case cannot be active");
        }

        var stages = this.Stages.Count;
        if (this.OwesStage)
        {
            if (stages > 1 || (requireLedgerTags && stages == 0))
            {
                errors.Add($"a '{this.Vote}' case needs exactly one stage tag, found {stages}");
            }
        }
        else if (stages > 0)
        {
            errors.Add($"a '{this.Vote ?? "unvoted"}' case must not carry a stage tag, found {string.Join(", ", this.Stages)}");
        }

        return errors;
    }

    [GeneratedRegex(@"^[A-Z][A-Z0-9]*-\d{3}$", RegexOptions.CultureInvariant)]
    private static partial Regex CatalogIdPattern();

    [GeneratedRegex(@"^(PAR-[A-Z]+(-[A-Z]+)*-\d+|E2E-P\d+-\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex ScenarioIdPattern();

    [GeneratedRegex(@"^stage-(h\d+|pg-\d{2,})$", RegexOptions.CultureInvariant)]
    private static partial Regex StagePattern();

    private string? Single(TagKind kind)
    {
        var all = this.All(kind);
        return all.Count == 1 ? all[0] : null;
    }

    private IReadOnlyList<string> All(TagKind kind)
    {
        var result = new List<string>();
        for (var i = 0; i < this.Tags.Count; i++)
        {
            if (this.Kinds[i] == kind)
            {
                result.Add(this.Tags[i]);
            }
        }

        return result;
    }

    private void ExpectCount(List<string> errors, TagKind kind, string field, int min, int max)
    {
        var count = this.All(kind).Count;
        if (count < min || count > max)
        {
            var expected = min == max ? $"exactly {min}" : max == int.MaxValue ? $"at least {min}" : $"{min} to {max}";
            errors.Add($"expected {expected} {field} tag(s), found {count}");
        }
    }
}
