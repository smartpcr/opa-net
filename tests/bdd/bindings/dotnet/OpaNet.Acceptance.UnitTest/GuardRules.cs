// -----------------------------------------------------------------------
// <copyright file="GuardRules.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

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

    /// <summary><c>closedIn</c> matches <c>^pr-[0-9]+$</c> if and only if the stage is closed.</summary>
    /// <param name="ledger">The stage ledger.</param>
    /// <returns>One message per stage.</returns>
    public static IReadOnlyList<string> ClosedInMatchesStatus(StageLedger ledger) =>
        ledger.Stages
            .Where(s => s.IsClosed != (s.ClosedIn is not null && ClosedInPattern().IsMatch(s.ClosedIn)))
            .Select(s => s.IsClosed
                ? $"stages.yaml: {s.Id} is closed but closedIn '{s.ClosedIn ?? "null"}' is not pr-<number>"
                : $"stages.yaml: {s.Id} is {s.Status} but closedIn is '{s.ClosedIn}'; only a closed stage has one")
            .ToArray();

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

    /// <summary>Every <c>testdata/</c> path an <c>active</c> case copies with <c>fixture.copy</c> exists in the checkout.</summary>
    /// <param name="suites">The suites.</param>
    /// <param name="pathExists">Whether a repository-relative path exists.</param>
    /// <returns>One message per case and missing path.</returns>
    public static IReadOnlyList<string> ActiveFixtureCopiesExist(IEnumerable<GuardSuite> suites, Func<string, bool> pathExists)
    {
        ArgumentNullException.ThrowIfNull(pathExists);
        var errors = new List<string>();
        foreach (var suite in suites)
        {
            var tests = suite.Root.List("tests") ?? [];
            var hookSources = new List<string>();
            foreach (var list in new[] { "setup", "beforeEach", "afterEach" })
            {
                CollectCopySources(suite.Root.List(list), hookSources);
            }

            foreach (var testCase in ActiveCases([suite.Ledger]))
            {
                var sources = new List<string>(hookSources);
                CollectCopySources(tests[testCase.Index], sources);
                foreach (var from in sources.Distinct(StringComparer.Ordinal))
                {
                    var path = StaticPrefix(from);
                    if (path.StartsWith(TestData, StringComparison.Ordinal) && !pathExists(path))
                    {
                        errors.Add($"{Where(testCase)}: fixture.copy from '{from}' does not exist in the checkout");
                    }
                }
            }
        }

        return errors;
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
        suites.SelectMany(s => s.Cases).Where(c => c.Tags.Switches.Contains(TagSet.Active, StringComparer.Ordinal));

    private static string Where(LedgerCase testCase) => $"{testCase.Suite}: {testCase.Tags.CatalogId ?? "(no id)"} {testCase.Name}";

    private static string? StepAction(object? step) => (step as OrderedMap)?.Text("action");

    private static void CollectCopySources(object? node, List<string> into)
    {
        switch (node)
        {
            case OrderedMap map:
                if (map.Text("action") == "fixture.copy" && map.Text("from") is { Length: > 0 } from)
                {
                    into.Add(from);
                }

                foreach (var key in map.Keys)
                {
                    CollectCopySources(map.Value(key), into);
                }

                break;
            case List<object?> list:
                foreach (var item in list)
                {
                    CollectCopySources(item, into);
                }

                break;
        }
    }

    // A templated source (testdata/.../${row.set}) is checked up to its last literal directory.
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
}
