// -----------------------------------------------------------------------
// <copyright file="GuardRules.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Bdd.Suite.Model;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Ledger;

/// <summary>A suite read for the guard: its ledger view and its parsed root mapping.</summary>
/// <param name="Name">The suite file name without extension.</param>
/// <param name="Ledger">The ledger view (cases, tags, actions).</param>
/// <param name="Root">The parsed suite document.</param>
public sealed record GuardSuite(string Name, LedgerSuite Ledger, OrderedMap Root)
{
    /// <summary>Parses suite text.</summary>
    /// <param name="name">The suite file name without extension.</param>
    /// <param name="text">The suite text.</param>
    /// <returns>The suite.</returns>
    public static GuardSuite Parse(string name, string text) =>
        new(name, LedgerSuite.Parse(name, text), (OrderedMap)SuiteDocument.Load(text).Value!);
}

/// <summary>A test class seen by the ci-only rule: its name and its class-level categories.</summary>
/// <param name="Name">The class name.</param>
/// <param name="Categories">The class-level <c>[TestCategory]</c> values.</param>
public sealed record TestClassShape(string Name, IReadOnlyList<string> Categories);

/// <summary>The already-loaded documents the guard rules run over (architecture 2.8, 4.5).</summary>
public sealed class GuardDocuments
{
    /// <summary>Gets the suites.</summary>
    public required IReadOnlyList<GuardSuite> Suites { get; init; }

    /// <summary>Gets the stage ledger.</summary>
    public required StageLedger Stages { get; init; }

    /// <summary>Gets the action names of <c>actions.catalog.yaml</c>.</summary>
    public required IReadOnlySet<string> CatalogActions { get; init; }

    /// <summary>Gets the action names <c>OpaNetExtension.Actions</c> registers.</summary>
    public required IReadOnlySet<string> RegisteredActions { get; init; }

    /// <summary>Gets the OpaNet action names of <c>suite.schema.json</c> (runtime actions excluded).</summary>
    public required IReadOnlySet<string> SchemaActions { get; init; }

    /// <summary>Gets <c>OpaNetActions.Implemented</c>.</summary>
    public required IReadOnlySet<string> ImplementedActions { get; init; }

    /// <summary>Gets a predicate telling whether a repository-relative path exists as a file or directory.</summary>
    public required Func<string, bool> PathExists { get; init; }
}

/// <summary>
/// The acceptance guard rules (architecture 2.8): pure functions over in-memory documents, so each rule is unit-tested
/// without file I/O and <c>AcceptanceGuardTests</c> applies the same functions to the checked-out tree. Every rule
/// returns one message per violation; an empty list means the rule holds.
/// </summary>
public static partial class GuardRules
{
    /// <summary>The MSTest category that keeps a test class off the gate (Stage 1.1).</summary>
    public const string CiOnly = "ci-only";

    private const string TestData = "testdata/";

    private static readonly OrderedMap Empty = new();

    /// <summary>Gets the repository-relative files that must state the HD-10 stage switch-on rule (Stage 1.7).</summary>
    public static IReadOnlyList<string> ProcessTextFiles { get; } = [".github/PULL_REQUEST_TEMPLATE.md", "CLAUDE.md"];

    /// <summary>
    /// Gets the clauses of the HD-10 stage switch-on rule, compared after code spans are unwrapped and whitespace runs
    /// are collapsed: one closing candidate, the activation command, stubs implemented, the stage closed in the same
    /// PR, the gate green on the PR head, and the harness stages under the same rule.
    /// </summary>
    public static IReadOnlyList<string> SwitchOnRuleClauses { get; } =
    [
        "PR completing PG-NN is a single closing candidate",
        "flips every stage-pg-NN case to active",
        "suiterun ledger apply --activate stage-pg-NN --closed-in pr-<number>",
        "implements any stub those cases reach",
        "closes stage-pg-NN in tests/bdd/stages.yaml in the same PR",
        "merges only with the gate (and acceptance-process when a ci-only case is activated) green on the PR's head commit",
        "The same rule applies to the harness switch-on stages",
    ];

    /// <summary>
    /// Gets the evidence clauses the same rule states, checked like <see cref="SwitchOnRuleClauses"/>: the green gate is
    /// recorded in the PR body by finalize-closing-pr.ps1 (D-13), and closedIn is checked against the PR number (D-14).
    /// </summary>
    public static IReadOnlyList<string> SwitchOnRuleEvidenceClauses { get; } =
    [
        "as recorded in the PR body by scripts/finalize-closing-pr.ps1 -Phase PreMerge",
        "with closedIn checked against the PR number",
    ];

    /// <summary>Runs every document rule.</summary>
    /// <param name="documents">The documents.</param>
    /// <returns>Every violation.</returns>
    public static IReadOnlyList<string> Evaluate(GuardDocuments documents)
    {
        ArgumentNullException.ThrowIfNull(documents);
        var ledgerSuites = documents.Suites.Select(s => s.Ledger).ToArray();
        return
        [
            .. ActionSetsAgree(documents.CatalogActions, documents.RegisteredActions, documents.SchemaActions),
            .. ActiveActionsImplemented(ledgerSuites, documents.ImplementedActions),
            .. ActiveStagesClosed(ledgerSuites, documents.Stages),
            .. ActiveProvidersClosed(ledgerSuites, documents.Stages),
            .. LedgerReport.Check(ledgerSuites, documents.Stages),
            .. ClosedInMatchesStatus(documents.Stages),
            .. ClosedHarnessStagesHaveNoPendingCase(ledgerSuites, documents.Stages),
            .. SuiteHooks(documents.Suites),
            .. ActiveFixtureCopiesExist(documents.Suites, documents.PathExists),
        ];
    }

    /// <summary>Catalog actions = registered actions = schema actions.</summary>
    /// <param name="catalog">The catalog's action names.</param>
    /// <param name="registered">The registered action names.</param>
    /// <param name="schema">The schema's OpaNet action names.</param>
    /// <returns>One message per action missing from a set.</returns>
    public static IReadOnlyList<string> ActionSetsAgree(IReadOnlySet<string> catalog, IReadOnlySet<string> registered, IReadOnlySet<string> schema)
    {
        var sets = new (string Name, IReadOnlySet<string> Actions)[] { ("catalog", catalog), ("registrations", registered), ("schema", schema) };
        return sets.SelectMany(s => s.Actions)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .SelectMany(action => sets.Where(s => !s.Actions.Contains(action))
                .Select(s => $"action '{action}' is missing from the {s.Name} ({string.Join(", ", sets.Where(o => o.Actions.Contains(action)).Select(o => o.Name))} list it)"))
            .ToArray();
    }

    /// <summary>Every action an <c>active</c> case reaches (hooks included) is implemented or a runtime action.</summary>
    /// <param name="suites">The suites.</param>
    /// <param name="implemented">The implemented actions.</param>
    /// <returns>One message per case and action.</returns>
    public static IReadOnlyList<string> ActiveActionsImplemented(IEnumerable<LedgerSuite> suites, IReadOnlySet<string> implemented) =>
        ActiveCases(suites)
            .SelectMany(c => c.AllActions
                .Where(a => !implemented.Contains(a) && !LedgerReport.RuntimeActions.Contains(a))
                .Select(a => $"{Where(c)}: active case uses '{a}', which is not in OpaNetActions.Implemented"))
            .ToArray();

    /// <summary>Every <c>active</c> case carries one gating tag and one stage tag, and that stage is closed.</summary>
    /// <param name="suites">The suites.</param>
    /// <param name="ledger">The stage ledger.</param>
    /// <returns>One message per violation.</returns>
    public static IReadOnlyList<string> ActiveStagesClosed(IEnumerable<LedgerSuite> suites, StageLedger ledger)
    {
        var errors = new List<string>();
        foreach (var testCase in ActiveCases(suites))
        {
            if (testCase.Tags.Gating is null)
            {
                errors.Add($"{Where(testCase)}: active case has no gate, ci-only or off-gate tag");
            }

            if (testCase.Tags.Stages.Count != 1)
            {
                errors.Add($"{Where(testCase)}: active case needs exactly one stage tag, found {testCase.Tags.Stages.Count}");
                continue;
            }

            var stageId = testCase.Tags.Stages[0];
            if (ledger.Find(stageId) is not { IsClosed: true })
            {
                errors.Add($"{Where(testCase)}: active case belongs to {stageId}, which is not closed");
            }
        }

        return errors;
    }

    /// <summary>HC-26: every action an <c>active</c> case reaches has a provider stage, and that stage is closed.</summary>
    /// <param name="suites">The suites.</param>
    /// <param name="ledger">The stage ledger.</param>
    /// <returns>One message per case and action.</returns>
    public static IReadOnlyList<string> ActiveProvidersClosed(IEnumerable<LedgerSuite> suites, StageLedger ledger)
    {
        var errors = new List<string>();
        foreach (var testCase in ActiveCases(suites))
        {
            foreach (var action in testCase.AllActions)
            {
                var provider = ledger.ProviderOf(action);
                if (provider is null)
                {
                    errors.Add($"{Where(testCase)}: '{action}' has no provider stage in stages.yaml (HC-26)");
                }
                else if (!provider.IsClosed)
                {
                    errors.Add($"{Where(testCase)}: '{action}' is provided by {provider.Id}, which is not closed (HC-26)");
                }
            }
        }

        return errors;
    }

    /// <summary><c>closedIn</c> is non-null if and only if the stage is closed, and a closed stage's matches <c>^pr-[0-9]+$</c>.</summary>
    /// <param name="ledger">The stage ledger.</param>
    /// <returns>One message per stage.</returns>
    public static IReadOnlyList<string> ClosedInMatchesStatus(StageLedger ledger) =>
        ledger.Stages
            .Where(s => s.IsClosed ? s.ClosedIn is null || !ClosedInPattern().IsMatch(s.ClosedIn) : s.ClosedIn is not null)
            .Select(s => s.IsClosed
                ? $"stages.yaml: {s.Id} is closed but closedIn '{s.ClosedIn ?? "null"}' is not pr-<number>"
                : $"stages.yaml: {s.Id} is {s.Status} but closedIn is '{s.ClosedIn}'; only a closed stage has one")
            .ToArray();

    /// <summary>
    /// The HD-10 stage switch-on rule (Stage 1.7): <paramref name="file"/> states, in prose, every clause of
    /// <see cref="SwitchOnRuleClauses"/> and <see cref="SwitchOnRuleEvidenceClauses"/>. Line wrapping, repeated
    /// whitespace and Markdown code spans do not matter.
    /// </summary>
    /// <param name="file">The repository-relative file name, for the message.</param>
    /// <param name="text">The file's text.</param>
    /// <returns>One message per missing clause, naming the file.</returns>
    public static IReadOnlyList<string> SwitchOnRuleStated(string file, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var prose = Whitespace().Replace(text.Replace("`", string.Empty, StringComparison.Ordinal), " ");
        return SwitchOnRuleClauses
            .Concat(SwitchOnRuleEvidenceClauses)
            .Where(clause => !prose.Contains(clause, StringComparison.Ordinal))
            .Select(clause => $"{file}: the stage-pg-NN switch-on rule (HD-10) is missing \"{clause}\"")
            .ToArray();
    }

    /// <summary>
    /// Gets the PR-body markers <c>scripts/finalize-closing-pr.ps1</c> counts by plain text search (D-13): the generated
    /// <c>gate-evidence</c> block and the reviewed <c>budget-overrun-note</c>. Markdown code spans do not hide them.
    /// </summary>
    public static IReadOnlyList<string> FinalizerBodyMarkers { get; } =
    [
        "<!-- gate-evidence:begin -->",
        "<!-- gate-evidence:end -->",
        "<!-- budget-overrun-note:begin -->",
        "<!-- budget-overrun-note:end -->",
    ];

    /// <summary>
    /// Gets the <c>scripts/finalize-closing-pr.ps1</c> variables that hold <see cref="FinalizerBodyMarkers"/>, in the
    /// same order.
    /// </summary>
    public static IReadOnlyList<string> FinalizerMarkerVariables { get; } = ["GateBegin", "GateEnd", "NoteBegin", "NoteEnd"];

    /// <summary>
    /// <c>scripts/finalize-closing-pr.ps1</c> assigns each of <see cref="FinalizerMarkerVariables"/> exactly once, as a
    /// single-quoted literal equal to the matching <see cref="FinalizerBodyMarkers"/> entry (D-13). Without it, a marker
    /// renamed in the script would leave <see cref="NoFinalizerBodyMarker"/> checking a stale string.
    /// </summary>
    /// <param name="file">The repository-relative file name, for the message.</param>
    /// <param name="text">The script's text.</param>
    /// <returns>One message per variable that is missing, assigned more than once, or holds another marker.</returns>
    public static IReadOnlyList<string> FinalizerMarkersMatchScript(string file, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var assignments = MarkerAssignment().Matches(text)
            .ToLookup(m => m.Groups["name"].Value, m => m.Groups["value"].Value, StringComparer.Ordinal);
        var messages = new List<string>();
        for (var i = 0; i < FinalizerMarkerVariables.Count; i++)
        {
            var name = FinalizerMarkerVariables[i];
            var expected = FinalizerBodyMarkers[i];
            var values = assignments[name].ToArray();
            if (values.Length != 1)
            {
                messages.Add($"{file}: assigns ${name} as a single-quoted literal {values.Length} time(s), expected once with '{expected}' (D-13)");
            }
            else if (!string.Equals(values[0], expected, StringComparison.Ordinal))
            {
                messages.Add($"{file}: ${name} is '{values[0]}' but GuardRules.FinalizerBodyMarkers expects '{expected}' (D-13)");
            }
        }

        return messages;
    }

    /// <summary>
    /// The PR template holds none of <see cref="FinalizerBodyMarkers"/> (Stage 1.7, D-13). A closing PR's body is the
    /// template plus the evidence record with its one <c>gate-evidence</c> placeholder block, and the finalizer
    /// refuses a body with a second marker pair or an empty note pair that would count as a reviewed note.
    /// </summary>
    /// <param name="file">The repository-relative file name, for the message.</param>
    /// <param name="text">The file's text.</param>
    /// <returns>One message per marker found, naming the file.</returns>
    public static IReadOnlyList<string> NoFinalizerBodyMarker(string file, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return FinalizerBodyMarkers
            .Where(marker => text.Contains(marker, StringComparison.Ordinal))
            .Select(marker => $"{file}: holds the finalize-closing-pr.ps1 body marker '{marker}'; a closing PR body built from it would carry it twice (D-13)")
            .ToArray();
    }

    /// <summary>A closed harness stage has no case of its own still <c>pending</c>: activation and closure land together.</summary>
    /// <param name="suites">The suites.</param>
    /// <param name="ledger">The stage ledger.</param>
    /// <returns>One message per pending case.</returns>
    public static IReadOnlyList<string> ClosedHarnessStagesHaveNoPendingCase(IEnumerable<LedgerSuite> suites, StageLedger ledger) =>
        suites.SelectMany(s => s.Cases)
            .Where(c => c.Tags.Switches.Contains(TagSet.Pending, StringComparer.Ordinal))
            .SelectMany(c => c.Tags.Stages
                .Select(ledger.Find)
                .Where(stage => stage is { IsClosed: true, IsHarness: true })
                .Select(stage => $"{Where(c)}: {stage!.Id} is closed ({stage.ClosedIn}) but the case is still pending; activation and closure land in one PR"))
            .ToArray();

    /// <summary>Every suite calls <c>case.begin</c> first in <c>beforeEach</c> and <c>case.end</c> last in <c>afterEach</c>, and has no suite-level <c>teardown</c> (AD-2).</summary>
    /// <param name="suites">The suites.</param>
    /// <returns>One message per violation.</returns>
    public static IReadOnlyList<string> SuiteHooks(IEnumerable<GuardSuite> suites)
    {
        var errors = new List<string>();
        foreach (var suite in suites)
        {
            if (StepAction(suite.Root.List("beforeEach")?.FirstOrDefault()) != "case.begin")
            {
                errors.Add($"{suite.Name}: beforeEach must start with case.begin");
            }

            if (StepAction(suite.Root.List("afterEach")?.LastOrDefault()) != "case.end")
            {
                errors.Add($"{suite.Name}: afterEach must end with case.end");
            }

            if (suite.Root.Has("teardown"))
            {
                errors.Add($"{suite.Name}: suite-level teardown is not allowed; per-case cleanup belongs in case.end (AD-2)");
            }
        }

        return errors;
    }

    /// <summary>
    /// Every <c>testdata/</c> path an <c>active</c> case copies with <c>fixture.copy</c> exists in the checkout. The case's
    /// steps, its hooks and every meta step they reach (nested, cycle-safe) are walked; a <c>${row.&lt;column&gt;}</c> or
    /// <c>${param.&lt;name&gt;}</c> in <c>from</c> is expanded once per <c>examples</c> or step <c>table</c> row, and only a
    /// reference no row or parameter binds falls back to its last literal directory.
    /// </summary>
    /// <param name="suites">The suites.</param>
    /// <param name="pathExists">Whether a repository-relative path exists.</param>
    /// <returns>One message per case and missing path.</returns>
    public static IReadOnlyList<string> ActiveFixtureCopiesExist(IEnumerable<GuardSuite> suites, Func<string, bool> pathExists) =>
        FixtureCopiesExist(suites, pathExists, IsActive);

    /// <summary>
    /// Every <c>testdata/</c> path a case <paramref name="selects"/> copies with <c>fixture.copy</c> exists in the
    /// checkout, walked as <see cref="ActiveFixtureCopiesExist"/> walks an active case.
    /// </summary>
    /// <param name="suites">The suites.</param>
    /// <param name="pathExists">Whether a repository-relative path exists.</param>
    /// <param name="selects">Which cases to check.</param>
    /// <returns>One message per case, step and missing path, naming all three.</returns>
    public static IReadOnlyList<string> FixtureCopiesExist(IEnumerable<GuardSuite> suites, Func<string, bool> pathExists, Func<LedgerCase, bool> selects)
    {
        ArgumentNullException.ThrowIfNull(pathExists);
        return
        [
            .. suites
                .SelectMany(suite => FixtureCopySources(suite, selects))
                .Where(source => source.Path.StartsWith(TestData, StringComparison.Ordinal) && !pathExists(source.Path))
                .Select(source => source.Path == source.From
                    ? $"{Where(source.Case)}: {source.Step}: fixture.copy from '{source.From}' does not exist in the checkout"
                    : $"{Where(source.Case)}: {source.Step}: fixture.copy from '{source.From}' resolves to '{source.Path}', which does not exist in the checkout"),
        ];
    }

    /// <summary>
    /// Collects the <c>fixture.copy</c> sources of the cases of <paramref name="suite"/> that <paramref name="selects"/>:
    /// the case's steps, its hooks and every meta step they reach (nested, cycle-safe), with <c>${row.&lt;column&gt;}</c>
    /// and <c>${param.&lt;name&gt;}</c> in <c>from</c> expanded once per row; one entry per case, step and path.
    /// </summary>
    /// <param name="suite">The suite.</param>
    /// <param name="selects">Which cases to walk.</param>
    /// <returns>The sources.</returns>
    public static IReadOnlyList<FixtureCopySource> FixtureCopySources(GuardSuite suite, Func<LedgerCase, bool> selects) =>
        [.. WalkCases(suite, selects).SelectMany(w => w.Walker.Sources.Distinct().Select(s => new FixtureCopySource(w.Case, s.Step, s.From, s.Path)))];

    /// <summary>
    /// Collects the <c>golden.compare</c> steps of the cases of <paramref name="suite"/> that <paramref name="selects"/>,
    /// walked as <see cref="FixtureCopySources"/> walks them, with <c>${row.&lt;column&gt;}</c> and
    /// <c>${param.&lt;name&gt;}</c> in <c>kind</c> and <c>name</c> expanded once per row; one entry per case, step and golden.
    /// </summary>
    /// <param name="suite">The suite.</param>
    /// <param name="selects">Which cases to walk.</param>
    /// <returns>The golden references.</returns>
    public static IReadOnlyList<GoldenCompareRef> GoldenCompareRefs(GuardSuite suite, Func<LedgerCase, bool> selects) =>
        [.. WalkCases(suite, selects).SelectMany(w => w.Walker.Goldens.Distinct().Select(g => new GoldenCompareRef(w.Case, g.Step, g.Kind, g.Name)))];

    private static IEnumerable<(LedgerCase Case, CopyWalker Walker)> WalkCases(GuardSuite suite, Func<LedgerCase, bool> selects)
    {
        ArgumentNullException.ThrowIfNull(suite);
        ArgumentNullException.ThrowIfNull(selects);
        var tests = suite.Root.List("tests") ?? [];
        var metaSteps = (suite.Root.List("metaSteps") ?? []).OfType<OrderedMap>()
            .Where(m => m.Text("name") is { Length: > 0 })
            .GroupBy(m => m.Text("name")!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var suiteParams = Params(suite.Root.List("params"), null);

        foreach (var testCase in suite.Ledger.Cases.Where(selects))
        {
            var caseMap = tests[testCase.Index] as OrderedMap;
            var walker = new CopyWalker(metaSteps);
            walker.Walk(suite.Root.List("setup"), new CopyScope(Empty, suiteParams), "suite setup");

            var caseParams = Params(caseMap?.List("params"), suiteParams);
            var rows = (caseMap?.List("examples") ?? []).OfType<OrderedMap>().ToArray();
            foreach (var row in rows.Length == 0 ? [Empty] : rows)
            {
                var scope = new CopyScope(row, caseParams);
                walker.Walk(suite.Root.List("beforeEach"), scope, "beforeEach");
                walker.WalkCase(caseMap, scope);
                walker.Walk(suite.Root.List("afterEach"), scope, "afterEach");
            }

            yield return (testCase, walker);
        }
    }

    /// <summary>Every <c>*IntegrationTests</c> class and <c>CiOnlyFilterCanaryTests</c> carries <c>[TestCategory("ci-only")]</c>.</summary>
    /// <param name="classes">The test classes.</param>
    /// <returns>One message per class missing the category.</returns>
    public static IReadOnlyList<string> CiOnlyClasses(IEnumerable<TestClassShape> classes) =>
        classes
            .Where(c => c.Name.EndsWith("IntegrationTests", StringComparison.Ordinal) || c.Name == "CiOnlyFilterCanaryTests")
            .Where(c => !c.Categories.Contains(CiOnly, StringComparer.Ordinal))
            .Select(c => $"{c.Name} must carry [TestCategory(\"{CiOnly}\")] so the gate's project filter keeps it off the gate")
            .ToArray();

    /// <summary>Reads every <c>[TestClass]</c> of <paramref name="assembly"/> with its class-level categories.</summary>
    /// <param name="assembly">A test assembly.</param>
    /// <returns>The test classes.</returns>
    public static IReadOnlyList<TestClassShape> TestClasses(Assembly assembly) =>
        assembly.GetTypes()
            .Where(t => t.GetCustomAttribute<TestClassAttribute>() is not null)
            .Select(t => new TestClassShape(t.Name, t.GetCustomAttributes<TestCategoryAttribute>().SelectMany(a => a.TestCategories).ToArray()))
            .ToArray();

    /// <summary>The generated assembly carries no <c>ParallelizeAttribute</c> (AD-12, HC-10).</summary>
    /// <param name="assemblyName">The assembly name, for the message.</param>
    /// <param name="attributeTypeNames">The full names of the assembly-level attributes.</param>
    /// <returns>One message per parallelization attribute.</returns>
    public static IReadOnlyList<string> NoParallelize(string assemblyName, IEnumerable<string> attributeTypeNames) =>
        attributeTypeNames
            .Where(n => n == "Microsoft.VisualStudio.TestTools.UnitTesting.ParallelizeAttribute")
            .Select(n => $"{assemblyName} carries [assembly: {n}]; the acceptance assembly must run its cases serially (AD-12, HC-10)")
            .ToArray();

    /// <summary>Reads the action names of <c>actions.catalog.yaml</c>.</summary>
    /// <param name="catalogText">The catalog text.</param>
    /// <returns>The names.</returns>
    public static IReadOnlySet<string> CatalogActionNames(string catalogText) =>
        (((OrderedMap)SuiteDocument.Load(catalogText).Value!).List("actions") ?? [])
            .OfType<OrderedMap>()
            .Select(a => a.Text("name")!)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>Reads the OpaNet action names of <c>suite.schema.json</c>: the step <c>action</c> enum minus runtime actions.</summary>
    /// <param name="schemaJson">The schema text.</param>
    /// <returns>The names.</returns>
    public static IReadOnlySet<string> SchemaActionNames(string schemaJson)
    {
        using var schema = JsonDocument.Parse(schemaJson);
        return schema.RootElement.GetProperty("$defs").GetProperty("step").GetProperty("properties").GetProperty("action").GetProperty("enum")
            .EnumerateArray()
            .Select(e => e.GetString()!)
            .Where(a => !LedgerReport.RuntimeActions.Contains(a))
            .ToHashSet(StringComparer.Ordinal);
    }

    private static IEnumerable<LedgerCase> ActiveCases(IEnumerable<LedgerSuite> suites) =>
        suites.SelectMany(s => s.Cases).Where(IsActive);

    private static bool IsActive(LedgerCase testCase) => testCase.Tags.Switches.Contains(TagSet.Active, StringComparer.Ordinal);

    private static string Where(LedgerCase testCase) => $"{testCase.Suite}: {testCase.Tags.CatalogId ?? "(no id)"} {testCase.Name}";

    private static string? StepAction(object? step) => (step as OrderedMap)?.Text("action");

    private static IReadOnlyDictionary<string, object?> Params(List<object?>? declarations, IReadOnlyDictionary<string, object?>? parent)
    {
        var values = parent is null ? new Dictionary<string, object?>(StringComparer.Ordinal) : new Dictionary<string, object?>(parent, StringComparer.Ordinal);
        foreach (var declaration in (declarations ?? []).OfType<OrderedMap>())
        {
            if (declaration.Text("name") is not { Length: > 0 } name)
            {
                continue;
            }

            if (declaration.Has("value"))
            {
                values[name] = declaration.Value("value");
            }
            else if (declaration.Has("default"))
            {
                values[name] = declaration.Value("default");
            }
        }

        return values;
    }

    private static string Substitute(string template, CopyScope scope) =>
        Reference().Replace(template, m =>
        {
            var name = m.Groups["name"].Value;
            object? value = null;
            var bound = m.Groups["root"].Value == "row" ? scope.Row.TryGet(name, out value) : scope.Params.TryGetValue(name, out value);
            return bound && value is not null and not OrderedMap and not List<object?> ? Scalar(value) : m.Value;
        });

    private static string Scalar(object value) => value switch
    {
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };

    // A reference nothing binds (a capture, a var, an expression) is checked up to its last literal directory.
    private static string StaticPrefix(string from)
    {
        var template = from.IndexOf("${", StringComparison.Ordinal);
        if (template < 0)
        {
            return from;
        }

        var slash = from.LastIndexOf('/', template);
        return slash < 0 ? string.Empty : from[..(slash + 1)];
    }

    [GeneratedRegex("^pr-[0-9]+$")]
    private static partial Regex ClosedInPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"^[ \t]*\$(?<name>[A-Za-z]+(?:Begin|End))[ \t]*=[ \t]*'(?<value>[^'\r\n]*)'[ \t]*\r?$", RegexOptions.Multiline)]
    private static partial Regex MarkerAssignment();

    [GeneratedRegex(@"\$\{\s*(?<root>row|param)\.(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*\}")]
    private static partial Regex Reference();

    private sealed record CopyScope(OrderedMap Row, IReadOnlyDictionary<string, object?> Params);

    // Collects every fixture.copy source a case runs. Only executable step lists are walked -- the suite hooks, the
    // case's setup/steps/cleanup, a wait's forStep and the steps of every meta step reached through `- meta:` -- so
    // action-shaped data inside a parameter (fixture.writeFiles content, an expected document) is never a step. A
    // step that carries a `table` runs once per row. Each source carries the step that copies it, such as "steps[2]"
    // or "setup[0] > meta seed-corpus steps[1]".
    private sealed class CopyWalker(IReadOnlyDictionary<string, OrderedMap> metaSteps)
    {
        private static readonly string[] CaseStepLists = ["setup", "steps", "cleanup"];

        private readonly Stack<string> expanding = new();

        public List<(string Step, string From, string Path)> Sources { get; } = [];

        public List<(string Step, string Kind, string Name)> Goldens { get; } = [];

        public void WalkCase(OrderedMap? testCase, CopyScope scope)
        {
            foreach (var list in CaseStepLists)
            {
                this.Walk(testCase?.List(list), scope, list);
            }
        }

        public void Walk(List<object?>? steps, CopyScope scope, string list)
        {
            var index = 0;
            foreach (var item in steps ?? [])
            {
                var at = string.Create(CultureInfo.InvariantCulture, $"{list}[{index++}]");
                if (item is not OrderedMap step)
                {
                    continue;
                }

                if (step.List("table") is { Count: > 0 } table)
                {
                    foreach (var row in table.OfType<OrderedMap>())
                    {
                        this.Visit(step, scope with { Row = row }, at);
                    }
                }
                else
                {
                    this.Visit(step, scope, at);
                }
            }
        }

        private void Visit(OrderedMap map, CopyScope scope, string at)
        {
            if (map.Text("meta") is { Length: > 0 } name)
            {
                if (metaSteps.TryGetValue(name, out var definition) && !this.expanding.Contains(name))
                {
                    var values = new Dictionary<string, object?>(Params(definition.List("params"), scope.Params), StringComparer.Ordinal);
                    if (map.Value("with") is OrderedMap with)
                    {
                        foreach (var key in with.Keys)
                        {
                            values[key] = with.Value(key) is string text ? Substitute(text, scope) : with.Value(key);
                        }
                    }

                    this.expanding.Push(name);
                    this.Walk(definition.List("steps"), scope with { Params = values }, $"{at} > meta {name} steps");
                    this.expanding.Pop();
                }

                return;
            }

            if (map.Text("action") == "fixture.copy" && map.Text("from") is { Length: > 0 } from)
            {
                this.Sources.Add((at, from, StaticPrefix(Substitute(from, scope))));
            }

            if (map.Text("action") == "golden.compare")
            {
                this.Goldens.Add((at, Substitute(map.Text("kind") ?? string.Empty, scope), Substitute(map.Text("name") ?? string.Empty, scope)));
            }

            if (map.Value("forStep") is OrderedMap polled)
            {
                this.Visit(polled, scope, $"{at}.forStep");
            }
        }
    }
}

/// <summary>One <c>fixture.copy</c> source a case runs (<see cref="GuardRules.FixtureCopySources"/>).</summary>
/// <param name="Case">The case.</param>
/// <param name="Step">The step that copies it: its list and index, through any meta step, such as <c>setup[1]</c>.</param>
/// <param name="From">The <c>from</c> parameter as written.</param>
/// <param name="Path">The repository-relative path <c>from</c> resolves to for one row.</param>
public sealed record FixtureCopySource(LedgerCase Case, string Step, string From, string Path);

/// <summary>One <c>golden.compare</c> step a case runs (<see cref="GuardRules.GoldenCompareRefs"/>).</summary>
/// <param name="Case">The case.</param>
/// <param name="Step">The step: its list and index, through any meta step, such as <c>steps[3]</c>.</param>
/// <param name="Kind">The golden kind for one row.</param>
/// <param name="Name">The golden name for one row.</param>
public sealed record GoldenCompareRef(LedgerCase Case, string Step, string Kind, string Name);
