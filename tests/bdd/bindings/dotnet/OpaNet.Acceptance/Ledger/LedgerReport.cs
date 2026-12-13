// -----------------------------------------------------------------------
// <copyright file="LedgerReport.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Ledger;

using System.Collections.Frozen;
using System.Globalization;
using Bdd.Suite.Actions;

/// <summary>One HC-26 finding of <c>ledger report --stage</c>: an action a case of the stage uses that cannot run yet.</summary>
/// <param name="Action">The action.</param>
/// <param name="Reason"><see cref="NotImplemented"/>, <see cref="ProviderOpen"/> or <see cref="NoProvider"/>.</param>
/// <param name="Provider">The provider stage, or null when no stage provides the action.</param>
/// <param name="Cases">The cases of the stage that use the action, as <c>suite/case</c>.</param>
public sealed record PreflightViolation(string Action, string Reason, string? Provider, IReadOnlyList<string> Cases)
{
    /// <summary>The action is missing from <c>OpaNetActions.Implemented</c>.</summary>
    public const string NotImplemented = "not-implemented";

    /// <summary>The action's provider stage is not closed.</summary>
    public const string ProviderOpen = "provider-open";

    /// <summary>No stage provides the action.</summary>
    public const string NoProvider = "no-provider";

    /// <inheritdoc/>
    public override string ToString() => this.Reason switch
    {
        NotImplemented => $"{this.Action}: not in OpaNetActions.Implemented ({this.Cases.Count} case(s))",
        ProviderOpen => $"{this.Action}: provider stage {this.Provider} is not closed ({this.Cases.Count} case(s))",
        _ => $"{this.Action}: no stage provides it ({this.Cases.Count} case(s))",
    };
}

/// <summary>The counts, consistency check and HC-26 preflight of the ledger tool.</summary>
public static class LedgerReport
{
    /// <summary>The report column of Defer cases.</summary>
    public const string Defer = "defer";

    /// <summary>The report column of Out cases.</summary>
    public const string Out = "out";

    /// <summary>The report column of Cover/Merge cases without a stage tag.</summary>
    public const string Unstaged = "unstaged";

    /// <summary>
    /// Returns, per suite, the count of each column: a stage id for tagged Cover/Merge cases, <see cref="Defer"/>,
    /// <see cref="Out"/>, and <see cref="Unstaged"/>.
    /// </summary>
    /// <param name="suites">The suites.</param>
    /// <returns>Suite name to column to count, suites in input order.</returns>
    public static IReadOnlyList<(string Suite, IReadOnlyDictionary<string, int> Columns)> Count(IEnumerable<LedgerSuite> suites)
    {
        ArgumentNullException.ThrowIfNull(suites);
        var result = new List<(string, IReadOnlyDictionary<string, int>)>();
        foreach (var suite in suites)
        {
            var columns = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var testCase in suite.Cases)
            {
                var column = testCase.Tags.Vote switch
                {
                    "defer" => Defer,
                    "out" => Out,
                    _ => testCase.Tags.Stages.Count == 1 ? testCase.Tags.Stages[0] : Unstaged,
                };
                columns[column] = columns.GetValueOrDefault(column) + 1;
            }

            result.Add((suite.Name, columns));
        }

        return result;
    }

    /// <summary>Returns the number of cases tagged with each stage across <paramref name="suites"/>.</summary>
    /// <param name="suites">The suites.</param>
    /// <returns>Stage id to tagged case count.</returns>
    public static IReadOnlyDictionary<string, int> StageCounts(IEnumerable<LedgerSuite> suites)
    {
        ArgumentNullException.ThrowIfNull(suites);
        return suites.SelectMany(s => s.Cases)
            .Where(c => c.Tags.OwesStage)
            .SelectMany(c => c.Tags.Stages)
            .GroupBy(s => s, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
    }

    /// <summary>
    /// Gets the actions the runtime (<c>Smartpcr.BddSuite</c>) implements itself and OpaNet registers no handler for:
    /// the <c>core.*</c> handlers of <see cref="CoreActions.Registry"/> and <c>wait</c>, which the runner executes.
    /// </summary>
    public static IReadOnlySet<string> RuntimeActions { get; } =
        CoreActions.Registry.Keys.Append("wait").ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// The HC-26 preflight for the cases tagged <paramref name="stageId"/>: every action they use (suite setup,
    /// teardown and hooks included) must be in <paramref name="implemented"/> or <see cref="RuntimeActions"/>, and
    /// its provider stage closed. With <paramref name="assumeClosed"/>
    /// the stage under closure counts as closed and every other provider is read from the ledger unchanged; without
    /// it the committed ledger is applied as is, which is the full check the closing candidate must pass.
    /// </summary>
    /// <param name="suites">The suites.</param>
    /// <param name="ledger">The stage ledger.</param>
    /// <param name="stageId">The stage being closed.</param>
    /// <param name="assumeClosed">Whether to treat <paramref name="stageId"/> alone as closed.</param>
    /// <param name="implemented">The implemented actions, normally <c>OpaNetActions.Implemented</c>.</param>
    /// <returns>One violation per action and reason, ordered by action.</returns>
    public static IReadOnlyList<PreflightViolation> Preflight(
        IEnumerable<LedgerSuite> suites,
        StageLedger ledger,
        string stageId,
        bool assumeClosed,
        IReadOnlySet<string> implemented)
    {
        ArgumentNullException.ThrowIfNull(suites);
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(stageId);
        ArgumentNullException.ThrowIfNull(implemented);
        var found = new SortedDictionary<(string Action, string Reason), (string? Provider, List<string> Cases)>();
        foreach (var testCase in suites.SelectMany(s => s.Cases))
        {
            if (!testCase.Tags.Stages.Contains(stageId, StringComparer.Ordinal))
            {
                continue;
            }

            var caseKey = $"{testCase.Suite}/{testCase.Name}";
            foreach (var action in testCase.AllActions)
            {
                if (!implemented.Contains(action) && !RuntimeActions.Contains(action))
                {
                    Add(found, action, PreflightViolation.NotImplemented, ledger.ProviderOf(action)?.Id, caseKey);
                }

                var provider = ledger.ProviderOf(action);
                if (provider is null)
                {
                    Add(found, action, PreflightViolation.NoProvider, null, caseKey);
                }
                else if (!provider.IsClosed && !(assumeClosed && string.Equals(provider.Id, stageId, StringComparison.Ordinal)))
                {
                    Add(found, action, PreflightViolation.ProviderOpen, provider.Id, caseKey);
                }
            }
        }

        return found.Select(f => new PreflightViolation(f.Key.Action, f.Key.Reason, f.Value.Provider, f.Value.Cases)).ToArray();
    }

    /// <summary>
    /// The consistency rules of the ledger, for local use before the guard: well-formed tag sets with their switch and
    /// stage tags, each stage tag equal to the derived stage and present in the ledger, <c>active</c> only under a
    /// closed stage, <c>owes</c> equal to the tagged count, no closed stage needing an open one, a product stage needing
    /// every harness stage whose <c>fixtures</c> its cases use, one provider stage per action (HC-26) and one product
    /// stage per catalog id.
    /// </summary>
    /// <param name="suites">The suites.</param>
    /// <param name="ledger">The stage ledger.</param>
    /// <returns>One message per broken rule; empty when consistent.</returns>
    public static IReadOnlyList<string> Check(IReadOnlyList<LedgerSuite> suites, StageLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(suites);
        ArgumentNullException.ThrowIfNull(ledger);
        var errors = new List<string>();
        foreach (var suite in suites)
        {
            foreach (var testCase in suite.Cases)
            {
                var where = $"{suite.Name}: {testCase.Name}";
                errors.AddRange(testCase.Tags.Validate(testCase.Name, requireLedgerTags: true).Select(e => $"{where}: {e}"));
                var derivation = LedgerRules.Derive(testCase, ledger);
                errors.AddRange(derivation.Errors.Select(e => $"{where}: {e}"));
                var tagged = testCase.Tags.Stages.Count == 1 ? testCase.Tags.Stages[0] : null;
                if (derivation.Errors.Count == 0 && testCase.Tags.Stages.Count <= 1
                    && !string.Equals(tagged, derivation.StageId, StringComparison.Ordinal))
                {
                    errors.Add($"{where}: tagged {tagged ?? "(no stage)"} but derives {derivation.StageId ?? "(no stage)"}");
                }

                var stage = tagged is null ? null : ledger.Find(tagged);
                if (tagged is not null && stage is null)
                {
                    errors.Add($"{where}: stage '{tagged}' has no entry in stages.yaml");
                }

                if (testCase.Tags.Switches.Contains(TagSet.Active, StringComparer.Ordinal) && stage is not { IsClosed: true })
                {
                    errors.Add($"{where}: 'active' needs a closed stage, but {tagged ?? "(no stage)"} is not closed");
                }

                // A product stage's case derives its stage from the catalog id, not from the fixtures it copies, so the
                // harness stage vendoring those fixtures must be a declared need for --reopen to see the dependency.
                if (stage is { IsHarness: false })
                {
                    foreach (var vendor in ledger.Stages.Where(s => s.IsHarness && !stage.Needs.Contains(s.Id, StringComparer.Ordinal)))
                    {
                        if (vendor.Fixtures.FirstOrDefault(f => testCase.Values.Any(v => v.StartsWith(f, StringComparison.Ordinal))) is { } fixture)
                        {
                            errors.Add($"{where}: uses {fixture}, which {vendor.Id} vendors, but {stage.Id} does not need {vendor.Id}");
                        }
                    }
                }
            }
        }

        var counts = StageCounts(suites);
        foreach (var stage in ledger.Stages)
        {
            var count = counts.GetValueOrDefault(stage.Id);
            if (stage.Owes != count)
            {
                errors.Add($"stages.yaml: {stage.Id} owes {stage.Owes} but {count} case(s) carry its tag");
            }

            if (stage.IsClosed)
            {
                foreach (var need in stage.Needs.Where(n => ledger.Find(n) is not { IsClosed: true }))
                {
                    errors.Add($"stages.yaml: {stage.Id} is closed but needs {need}, which is not closed");
                }
            }

            foreach (var need in stage.Needs.Where(n => ledger.Find(n) is null))
            {
                errors.Add($"stages.yaml: {stage.Id} needs unknown stage {need}");
            }
        }

        foreach (var (action, first, second) in ledger.SharedActions())
        {
            errors.Add($"stages.yaml: '{action}' is provided by both {first} and {second}; HC-26 needs one provider stage per action");
        }

        foreach (var (catalogId, stages) in ledger.SharedCatalogIds())
        {
            errors.Add($"stages.yaml: {catalogId} is listed under more than one product stage: {string.Join(", ", stages)}");
        }

        return errors;
    }

    /// <summary>Writes the per-suite table in the layout of source-plan table 7.1 and the per-stage owes.</summary>
    /// <param name="suites">The suites.</param>
    /// <param name="ledger">The stage ledger.</param>
    /// <param name="output">The writer.</param>
    public static void WriteTable(IReadOnlyList<LedgerSuite> suites, StageLedger ledger, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(suites);
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(output);
        var harness = ledger.Stages.Where(s => s.IsHarness).Select(s => s.Id).ToArray();
        var rows = Count(suites);
        var used = rows.SelectMany(r => r.Columns.Keys).ToHashSet(StringComparer.Ordinal);
        var harnessColumns = harness.Where(used.Contains).ToArray();
        var headers = harnessColumns.Select(h => h.Replace("stage-", string.Empty, StringComparison.Ordinal).ToUpperInvariant())
            .Concat(["Product", "Defer", "Out"])
            .Concat(used.Contains(Unstaged) ? ["Unstaged"] : Array.Empty<string>())
            .Append("Total")
            .ToArray();
        output.WriteLine($"| Suite | {string.Join(" | ", headers)} |");
        output.WriteLine($"| --- |{string.Concat(Enumerable.Repeat(" ---: |", headers.Length))}");
        var totals = new int[headers.Length];
        foreach (var (suite, columns) in rows)
        {
            var values = harnessColumns.Select(h => columns.GetValueOrDefault(h))
                .Append(columns.Where(c => c.Key.StartsWith("stage-pg-", StringComparison.Ordinal)).Sum(c => c.Value))
                .Append(columns.GetValueOrDefault(Defer))
                .Append(columns.GetValueOrDefault(Out))
                .Concat(used.Contains(Unstaged) ? [columns.GetValueOrDefault(Unstaged)] : Array.Empty<int>())
                .Append(columns.Values.Sum())
                .ToArray();
            for (var i = 0; i < values.Length; i++)
            {
                totals[i] += values[i];
            }

            output.WriteLine($"| {suite} | {string.Join(" | ", values.Select(v => v.ToString(CultureInfo.InvariantCulture)))} |");
        }

        output.WriteLine($"| **Total** | {string.Join(" | ", totals.Select(v => $"**{v.ToString(CultureInfo.InvariantCulture)}**"))} |");
        output.WriteLine();
        output.WriteLine("| Stage | Status | Owes | Tagged |");
        output.WriteLine("| --- | --- | ---: | ---: |");
        var counts = StageCounts(suites);
        foreach (var stage in ledger.Stages)
        {
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"| {stage.Id} | {stage.Status} | {stage.Owes} | {counts.GetValueOrDefault(stage.Id)} |"));
        }
    }

    private static void Add(
        SortedDictionary<(string Action, string Reason), (string? Provider, List<string> Cases)> found,
        string action,
        string reason,
        string? provider,
        string caseKey)
    {
        if (!found.TryGetValue((action, reason), out var entry))
        {
            entry = (provider, []);
            found[(action, reason)] = entry;
        }

        if (!entry.Cases.Contains(caseKey, StringComparer.Ordinal))
        {
            entry.Cases.Add(caseKey);
        }
    }
}
