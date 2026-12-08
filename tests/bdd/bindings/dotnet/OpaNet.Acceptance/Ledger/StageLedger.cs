// -----------------------------------------------------------------------
// <copyright file="StageLedger.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Ledger;

using System.Globalization;
using Bdd.Suite.Model;

/// <summary>One stage of <c>tests/bdd/stages.yaml</c> (architecture 3.2).</summary>
/// <param name="Id">The stage tag value, <c>stage-hN</c> or <c>stage-pg-NN</c>.</param>
/// <param name="Kind"><c>harness</c> or <c>product</c>.</param>
/// <param name="Status"><c>open</c> or <c>closed</c>.</param>
/// <param name="ClosedIn">The <c>pr-NNN</c> of the closing PR, or null.</param>
/// <param name="Needs">The stages that must be closed first.</param>
/// <param name="Owes">The Cover/Merge cases tagged with the stage.</param>
/// <param name="Provides">The actions whose handler the stage makes real (HC-26); <c>group.*</c> matches a whole group.</param>
/// <param name="Fixtures">Repository paths the stage vendors; a case referencing one belongs no earlier than this stage.</param>
/// <param name="Cases">For product stages, the catalog ids the stage switches on (source plan 7.2).</param>
public sealed record StageEntry(
    string Id,
    string Kind,
    string Status,
    string? ClosedIn,
    IReadOnlyList<string> Needs,
    int Owes,
    IReadOnlyList<string> Provides,
    IReadOnlyList<string> Fixtures,
    IReadOnlyList<string> Cases)
{
    /// <summary>Gets a value indicating whether the stage is closed.</summary>
    public bool IsClosed => string.Equals(this.Status, "closed", StringComparison.Ordinal);

    /// <summary>Gets a value indicating whether the stage is a harness stage.</summary>
    public bool IsHarness => string.Equals(this.Kind, "harness", StringComparison.Ordinal);

    /// <summary>Gets the harness stage number (<c>stage-h3</c> is 3), or -1 for a product stage.</summary>
    public int HarnessRank =>
        this.IsHarness && this.Id.StartsWith("stage-h", StringComparison.Ordinal)
            && int.TryParse(this.Id.AsSpan("stage-h".Length), NumberStyles.None, CultureInfo.InvariantCulture, out var rank)
            ? rank
            : -1;

    /// <summary>Returns whether the stage provides <paramref name="action"/>.</summary>
    /// <param name="action">An action name.</param>
    /// <returns>True when listed by name or by a <c>group.*</c> pattern.</returns>
    public bool ProvidesAction(string action) =>
        this.Provides.Any(p => p.EndsWith(".*", StringComparison.Ordinal)
            ? action.StartsWith(p[..^1], StringComparison.Ordinal)
            : string.Equals(p, action, StringComparison.Ordinal));
}

/// <summary>The stage ledger, <c>tests/bdd/stages.yaml</c>: read for derivation and reports, and its <c>owes</c> rewritten in place.</summary>
public sealed class StageLedger
{
    private readonly Dictionary<string, StageEntry> byId;

    private readonly IReadOnlyList<int> owesOffsets;

    private StageLedger(string text, IReadOnlyList<StageEntry> stages, IReadOnlyList<int> owesOffsets)
    {
        this.Text = text;
        this.Stages = stages;
        this.owesOffsets = owesOffsets;
        this.byId = stages.ToDictionary(s => s.Id, StringComparer.Ordinal);
    }

    /// <summary>Gets the file text exactly as read.</summary>
    public string Text { get; }

    /// <summary>Gets the stages in file order.</summary>
    public IReadOnlyList<StageEntry> Stages { get; }

    /// <summary>Reads a stages file.</summary>
    /// <param name="path">The file.</param>
    /// <returns>The ledger.</returns>
    public static StageLedger Load(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Parse(File.ReadAllText(path));
    }

    /// <summary>Parses stages text.</summary>
    /// <param name="text">The YAML text.</param>
    /// <returns>The ledger.</returns>
    /// <exception cref="FormatException">The text has no <c>stages</c> list, a stage lacks an id, or an id repeats.</exception>
    public static StageLedger Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var document = SuiteDocument.Load(text);
        if (document.Value is not OrderedMap root || root.List("stages") is not { } list)
        {
            throw new FormatException("stages.yaml: no 'stages' list");
        }

        var lineStarts = new List<int> { 0 };
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                lineStarts.Add(i + 1);
            }
        }

        var stages = new List<StageEntry>(list.Count);
        var owesOffsets = new List<int>(list.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] is not OrderedMap map || map.Text("id") is not { Length: > 0 } id)
            {
                throw new FormatException($"stages.yaml: stages[{i}] has no id");
            }

            if (!seen.Add(id))
            {
                throw new FormatException($"stages.yaml: stage '{id}' appears twice");
            }

            var owes = map.TryGet("owes", out var owesValue) && owesValue is not null
                ? Convert.ToInt32(owesValue, CultureInfo.InvariantCulture)
                : 0;
            owesOffsets.Add(document.TryAt($"/stages/{i}/owes", out var position)
                ? lineStarts[position.Value.Line - 1] + position.Value.Column - 1
                : -1);
            stages.Add(new StageEntry(
                id,
                map.Text("kind") ?? "harness",
                map.Text("status") ?? "open",
                map.Text("closedIn"),
                Strings(map, "needs"),
                owes,
                Strings(map, "provides"),
                Strings(map, "fixtures"),
                Strings(map, "cases")));
        }

        return new StageLedger(text, stages, owesOffsets);
    }

    /// <summary>Returns the stage with <paramref name="id"/>, or null.</summary>
    /// <param name="id">A stage id.</param>
    /// <returns>The stage or null.</returns>
    public StageEntry? Find(string id) => this.byId.GetValueOrDefault(id);

    /// <summary>Returns the stage that provides <paramref name="action"/>, or null when no stage does.</summary>
    /// <param name="action">An action name.</param>
    /// <returns>
    /// The providing stage (the earliest, when several list it; <see cref="SharedActions"/> reports that case, which
    /// HC-26 forbids).
    /// </returns>
    public StageEntry? ProviderOf(string action) => this.Stages.FirstOrDefault(s => s.ProvidesAction(action));

    /// <summary>Returns the product stage that lists <paramref name="catalogId"/> among its cases, or null.</summary>
    /// <param name="catalogId">A catalog id.</param>
    /// <returns>The product stage (the earliest, when several list it; <see cref="SharedCatalogIds"/> reports that case).</returns>
    public StageEntry? ProductStageOf(string catalogId) =>
        this.Stages.FirstOrDefault(s => !s.IsHarness && s.Cases.Contains(catalogId, StringComparer.Ordinal));

    /// <summary>
    /// Returns every action, or <c>group.*</c> pattern, that the <c>provides</c> of two stages both cover, such as
    /// <c>engine.evalMany</c> under one stage's <c>engine.*</c> and another's <c>engine.evalMany</c>. HC-26 needs exactly
    /// one provider per action, and any action two stages provide is covered by an overlapping pair of entries, so
    /// checking the entries checks every action.
    /// </summary>
    /// <returns>One (action, earlier stage, later stage) per overlapping pair, in file order.</returns>
    public IReadOnlyList<(string Action, string First, string Second)> SharedActions()
    {
        var result = new List<(string, string, string)>();
        for (var i = 0; i < this.Stages.Count; i++)
        {
            for (var j = i + 1; j < this.Stages.Count; j++)
            {
                foreach (var p in this.Stages[i].Provides)
                {
                    foreach (var q in this.Stages[j].Provides)
                    {
                        if (Overlap(p, q) is { } action && !result.Contains((action, this.Stages[i].Id, this.Stages[j].Id)))
                        {
                            result.Add((action, this.Stages[i].Id, this.Stages[j].Id));
                        }
                    }
                }
            }
        }

        return result;
    }

    /// <summary>Returns every catalog id that more than one product stage lists among its cases.</summary>
    /// <returns>One (catalog id, product stages in file order) per shared id, ordered by id.</returns>
    public IReadOnlyList<(string CatalogId, IReadOnlyList<string> Stages)> SharedCatalogIds() =>
        this.Stages.Where(s => !s.IsHarness)
            .SelectMany(s => s.Cases.Distinct(StringComparer.Ordinal).Select(c => (CatalogId: c, Stage: s.Id)))
            .GroupBy(e => e.CatalogId, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => (g.Key, (IReadOnlyList<string>)g.Select(e => e.Stage).ToArray()))
            .ToArray();

    /// <summary>Returns the harness stage with the given number, or null.</summary>
    /// <param name="rank">The harness stage number.</param>
    /// <returns>The stage or null.</returns>
    public StageEntry? Harness(int rank) => this.Stages.FirstOrDefault(s => s.HarnessRank == rank);

    /// <summary>
    /// Returns the text with each stage's <c>owes</c> scalar replaced by <paramref name="owes"/> (0 for stages it
    /// omits); every other byte is unchanged.
    /// </summary>
    /// <param name="owes">The new count per stage id.</param>
    /// <returns>The rewritten text.</returns>
    /// <exception cref="FormatException">A stage has no <c>owes</c> field to rewrite.</exception>
    public string WithOwes(IReadOnlyDictionary<string, int> owes)
    {
        ArgumentNullException.ThrowIfNull(owes);
        var text = this.Text;
        for (var i = this.Stages.Count - 1; i >= 0; i--)
        {
            var start = this.owesOffsets[i];
            if (start < 0)
            {
                throw new FormatException($"stages.yaml: stage '{this.Stages[i].Id}' has no 'owes' field");
            }

            var end = start;
            while (end < text.Length && text[end] is not (' ' or '\t' or '\r' or '\n' or '#'))
            {
                end++;
            }

            var value = owes.GetValueOrDefault(this.Stages[i].Id).ToString(CultureInfo.InvariantCulture);
            text = string.Concat(text.AsSpan(0, start), value, text.AsSpan(end));
        }

        return text;
    }

    // Returns the more specific of two provides entries when some action matches both, or null.
    private static string? Overlap(string p, string q)
    {
        var pGroup = p.EndsWith(".*", StringComparison.Ordinal);
        var qGroup = q.EndsWith(".*", StringComparison.Ordinal);
        return (pGroup, qGroup) switch
        {
            (false, false) => string.Equals(p, q, StringComparison.Ordinal) ? p : null,
            (true, false) => q.StartsWith(p[..^1], StringComparison.Ordinal) ? q : null,
            (false, true) => p.StartsWith(q[..^1], StringComparison.Ordinal) ? p : null,
            _ => p.StartsWith(q[..^1], StringComparison.Ordinal) ? p : q.StartsWith(p[..^1], StringComparison.Ordinal) ? q : null,
        };
    }

    private static string[] Strings(OrderedMap map, string key) =>
        map.List(key)?.Select(v => Convert.ToString(v, CultureInfo.InvariantCulture) ?? string.Empty).ToArray() ?? [];
}
