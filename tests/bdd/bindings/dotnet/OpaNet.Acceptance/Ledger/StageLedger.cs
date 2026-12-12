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

    private readonly IReadOnlyList<ScalarOffsets> offsets;

    private StageLedger(string text, IReadOnlyList<StageEntry> stages, IReadOnlyList<ScalarOffsets> offsets)
    {
        this.Text = text;
        this.Stages = stages;
        this.offsets = offsets;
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
        var offsets = new List<ScalarOffsets>(list.Count);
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
            offsets.Add(new ScalarOffsets(
                Offset(document, lineStarts, $"/stages/{i}/owes"),
                Offset(document, lineStarts, $"/stages/{i}/status"),
                Offset(document, lineStarts, $"/stages/{i}/closedIn")));
            stages.Add(new StageEntry(
                id,
                map.Text("kind") ?? "harness",
                map.Text("status") ?? "open",
                map.Text("closedIn") is { Length: > 0 } closedIn ? closedIn : null,
                Strings(map, "needs"),
                owes,
                Strings(map, "provides"),
                Strings(map, "fixtures"),
                Strings(map, "cases")));
        }

        return new StageLedger(text, stages, offsets);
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
            var start = this.offsets[i].Owes;
            if (start < 0)
            {
                throw new FormatException($"stages.yaml: stage '{this.Stages[i].Id}' has no 'owes' field");
            }

            var value = owes.GetValueOrDefault(this.Stages[i].Id).ToString(CultureInfo.InvariantCulture);
            text = string.Concat(text.AsSpan(0, start), value, text.AsSpan(ScalarEnd(text, start)));
        }

        return text;
    }

    /// <summary>Returns whether <paramref name="closedIn"/> is a well-formed <c>closedIn</c> value, <c>pr-&lt;number&gt;</c>.</summary>
    /// <param name="closedIn">The value.</param>
    /// <returns>True when it matches <c>^pr-[0-9]+$</c>.</returns>
    public static bool IsClosedInValue(string? closedIn) =>
        closedIn is { Length: > 3 } && closedIn.StartsWith("pr-", StringComparison.Ordinal) && closedIn.AsSpan(3).IndexOfAnyExceptInRange('0', '9') < 0;

    /// <summary>
    /// Returns the text with stage <paramref name="stageId"/> closed: its <c>status: open</c> becomes
    /// <c>status: closed</c> and its <c>closedIn: null</c> becomes <c>closedIn: <paramref name="closedIn"/></c>; every
    /// other byte is unchanged. A stage already closed in <paramref name="closedIn"/> is a repeat of the same closure,
    /// so the text is returned unchanged.
    /// </summary>
    /// <param name="stageId">The stage to close.</param>
    /// <param name="closedIn">The closing PR, <c>pr-&lt;number&gt;</c>.</param>
    /// <returns>The rewritten text.</returns>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="closedIn"/> is not <c>pr-&lt;number&gt;</c>, the stage is unknown, it is already closed in a
    /// different PR, or it is open but already records a <c>closedIn</c>.
    /// </exception>
    /// <exception cref="FormatException">The stage has no plain <c>status: open</c> or <c>closedIn: null</c> to rewrite.</exception>
    public string WithClosed(string stageId, string closedIn)
    {
        ArgumentNullException.ThrowIfNull(stageId);
        ArgumentNullException.ThrowIfNull(closedIn);
        if (!IsClosedInValue(closedIn))
        {
            throw new InvalidOperationException($"closedIn '{closedIn}' must be pr-<number>");
        }

        var index = -1;
        for (var i = 0; i < this.Stages.Count && index < 0; i++)
        {
            index = string.Equals(this.Stages[i].Id, stageId, StringComparison.Ordinal) ? i : -1;
        }

        if (index < 0)
        {
            throw new InvalidOperationException($"stage '{stageId}' has no entry in stages.yaml");
        }

        var stage = this.Stages[index];
        if (stage.IsClosed)
        {
            return string.Equals(stage.ClosedIn, closedIn, StringComparison.Ordinal)
                ? this.Text
                : throw new InvalidOperationException(
                    $"stage '{stageId}' is already closed in {stage.ClosedIn ?? "null"}; it cannot be closed again in {closedIn}");
        }

        if (stage.ClosedIn is not null)
        {
            throw new InvalidOperationException($"stage '{stageId}' is {stage.Status} but records closedIn {stage.ClosedIn}");
        }

        var (_, statusStart, closedInStart) = this.offsets[index];
        var text = this.Text;
        var statusEnd = PlainScalarEnd(text, statusStart, stageId, "status", "open");
        var closedInEnd = PlainScalarEnd(text, closedInStart, stageId, "closedIn", "null");

        // Replace the later scalar first so the earlier offset stays valid.
        foreach (var (start, end, value) in new[] { (statusStart, statusEnd, "closed"), (closedInStart, closedInEnd, closedIn) }
            .OrderByDescending(e => e.Item1))
        {
            text = string.Concat(text.AsSpan(0, start), value, text.AsSpan(end));
        }

        return text;
    }

    /// <summary>
    /// Returns the text with stage <paramref name="stageId"/> reopened, the inverse of <see cref="WithClosed"/>: its
    /// <c>status: closed</c> becomes <c>status: open</c> and its <c>closedIn: pr-&lt;n&gt;</c> becomes <c>closedIn: null</c>;
    /// every other byte is unchanged. A stage already open is returned unchanged.
    /// </summary>
    /// <param name="stageId">The stage to reopen.</param>
    /// <returns>The rewritten text.</returns>
    /// <exception cref="InvalidOperationException">The stage is unknown.</exception>
    /// <exception cref="FormatException">The stage has no plain <c>status: closed</c> or <c>closedIn: pr-&lt;n&gt;</c> to rewrite.</exception>
    public string WithReopened(string stageId)
    {
        ArgumentNullException.ThrowIfNull(stageId);
        var index = -1;
        for (var i = 0; i < this.Stages.Count && index < 0; i++)
        {
            index = string.Equals(this.Stages[i].Id, stageId, StringComparison.Ordinal) ? i : -1;
        }

        if (index < 0)
        {
            throw new InvalidOperationException($"stage '{stageId}' has no entry in stages.yaml");
        }

        var stage = this.Stages[index];
        if (!stage.IsClosed)
        {
            return this.Text;
        }

        if (!IsClosedInValue(stage.ClosedIn))
        {
            throw new FormatException($"stages.yaml: stage '{stageId}' is closed but its closedIn '{stage.ClosedIn ?? "null"}' is not pr-<number>");
        }

        var (_, statusStart, closedInStart) = this.offsets[index];
        var text = this.Text;
        var statusEnd = PlainScalarEnd(text, statusStart, stageId, "status", "closed");
        var closedInEnd = PlainScalarEnd(text, closedInStart, stageId, "closedIn", stage.ClosedIn!);

        // Replace the later scalar first so the earlier offset stays valid.
        foreach (var (start, end, value) in new[] { (statusStart, statusEnd, "open"), (closedInStart, closedInEnd, "null") }
            .OrderByDescending(e => e.Item1))
        {
            text = string.Concat(text.AsSpan(0, start), value, text.AsSpan(end));
        }

        return text;
    }

    private static int Offset(SuiteDocument document, List<int> lineStarts, string pointer) =>
        document.TryAt(pointer, out var position)
            ? lineStarts[position.Value.Line - 1] + position.Value.Column - 1
            : -1;

    private static int ScalarEnd(string text, int start)
    {
        var end = start;
        while (end < text.Length && text[end] is not (' ' or '\t' or '\r' or '\n' or '#'))
        {
            end++;
        }

        return end;
    }

    // Returns the end of the plain scalar at start, which must read expected.
    private static int PlainScalarEnd(string text, int start, string stageId, string key, string expected)
    {
        var end = start < 0 ? -1 : ScalarEnd(text, start);
        if (end < 0 || !text.AsSpan(start, end - start).SequenceEqual(expected))
        {
            throw new FormatException($"stages.yaml: stage '{stageId}' has no plain '{key}: {expected}' to rewrite");
        }

        return end;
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

    // Text offsets of a stage's rewritable scalars; -1 when the field is absent.
    private readonly record struct ScalarOffsets(int Owes, int Status, int ClosedIn);
}
