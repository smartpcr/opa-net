// -----------------------------------------------------------------------
// <copyright file="AcceptanceExpected.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Cli.Ledger;

using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Bdd.Suite.Execution;
using Bdd.Suite.Model;
using OpaNet.Acceptance.Ledger;

/// <summary>One expanded test a selected ledger case must execute: one per examples row, or one for a case without examples.</summary>
/// <param name="CatalogId">The case's catalog id (<c>PAR-002</c>).</param>
/// <param name="Suite">The suite's <c>suite:</c> key, as the journal records it.</param>
/// <param name="Case">The expanded case name, as the journal and the TRX display name carry it.</param>
/// <param name="Row">The examples row index from 0, or <see langword="null"/> for a case without examples.</param>
/// <param name="Stage">The case's stage tag.</param>
public sealed record ExpectedCaseRow(string CatalogId, string Suite, string Case, int? Row, string? Stage);

/// <summary>One generated MSTest method the selection must report in the TRX.</summary>
/// <param name="TestClass">The generated class (<c>OpaNet.Acceptance.Suites.Suite_&lt;id&gt;</c>).</param>
/// <param name="DisplayName">The method's display name (the TRX <c>testName</c>).</param>
public sealed record ExpectedTrxTest(string TestClass, string DisplayName);

/// <summary>A generated test method as reflection sees it.</summary>
/// <param name="TestClass">The full name of its class.</param>
/// <param name="DisplayName">Its <c>[TestMethod]</c> display name, or the method name when it has none.</param>
/// <param name="Categories">Its <c>[TestCategory]</c> values.</param>
public sealed record GeneratedTestMethod(string TestClass, string DisplayName, IReadOnlyList<string> Categories);

/// <summary>
/// The expected test sets of one selection (architecture 3.7, schema <c>opanet-acceptance-expected/v1</c>): ONE predicate,
/// <c>active</c> plus the selection tag, projects the ledger cases, their expanded rows and the generated methods, and
/// <see cref="Mismatches"/> lists every <c>(suite, case)</c> whose method count differs from its row count.
/// </summary>
public sealed partial class AcceptanceExpected
{
    /// <summary>The schema id written into <c>acceptance-expected.json</c>.</summary>
    public const string Schema = "opanet-acceptance-expected/v1";

    private const string GeneratedNamespace = "OpaNet.Acceptance.Suites";
    private const string TestMethodAttribute = "Microsoft.VisualStudio.TestTools.UnitTesting.TestMethodAttribute";
    private const string TestCategoryAttribute = "Microsoft.VisualStudio.TestTools.UnitTesting.TestCategoryAttribute";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private AcceptanceExpected(
        string selection,
        string? headSha,
        int ledgerCases,
        IReadOnlyList<ExpectedCaseRow> rows,
        IReadOnlyList<ExpectedTrxTest> tests,
        IReadOnlyList<string> mismatches)
    {
        this.Selection = selection;
        this.HeadSha = headSha;
        this.LedgerCases = ledgerCases;
        this.ExpectedCaseRows = rows;
        this.ExpectedTrxTests = tests;
        this.Mismatches = mismatches;
    }

    /// <summary>Gets the selections: the gating tags of tag grammar 3.1.</summary>
    public static IReadOnlyList<string> Selections { get; } = ["gate", "ci-only", "off-gate"];

    /// <summary>Gets the selection: <c>gate</c>, <c>ci-only</c> or <c>off-gate</c>.</summary>
    public string Selection { get; }

    /// <summary>Gets the commit the set was built on, when known.</summary>
    public string? HeadSha { get; }

    /// <summary>Gets the number of selected ledger cases (case-based, comparable with <c>stages.yaml</c>).</summary>
    public int LedgerCases { get; }

    /// <summary>Gets the expanded rows of the selected cases: <c>max(1, examples.Count)</c> per case.</summary>
    public IReadOnlyList<ExpectedCaseRow> ExpectedCaseRows { get; }

    /// <summary>Gets the generated methods carrying <c>active</c> and the selection tag.</summary>
    public IReadOnlyList<ExpectedTrxTest> ExpectedTrxTests { get; }

    /// <summary>Gets one message per <c>(suite, case)</c> whose generated method count differs from its row count, and per selected method no case owns.</summary>
    public IReadOnlyList<string> Mismatches { get; }

    /// <summary>Builds the expected sets of <paramref name="selection"/>.</summary>
    /// <param name="selection">The selection tag.</param>
    /// <param name="suites">The suite files: name without extension and text.</param>
    /// <param name="methods">The generated test methods (see <see cref="Reflect(Assembly)"/>).</param>
    /// <param name="headSha">The commit the set describes, when known.</param>
    /// <returns>The expected sets.</returns>
    /// <exception cref="ArgumentException"><paramref name="selection"/> is not a gating tag.</exception>
    public static AcceptanceExpected Build(
        string selection,
        IEnumerable<(string Name, string Text)> suites,
        IEnumerable<GeneratedTestMethod> methods,
        string? headSha = null)
    {
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(suites);
        ArgumentNullException.ThrowIfNull(methods);
        if (!Selections.Contains(selection, StringComparer.Ordinal))
        {
            throw new ArgumentException($"selection must be one of {string.Join(", ", Selections)}, not '{selection}'", nameof(selection));
        }

        var selectedMethods = methods
            .Where(m => m.Categories.Contains(TagSet.Active, StringComparer.Ordinal) && m.Categories.Contains(selection, StringComparer.Ordinal))
            .OrderBy(m => m.TestClass, StringComparer.Ordinal)
            .ThenBy(m => m.DisplayName, StringComparer.Ordinal)
            .ToList();
        var claimed = new HashSet<GeneratedTestMethod>();
        var rows = new List<ExpectedCaseRow>();
        var mismatches = new List<string>();
        var ledgerCases = 0;
        foreach (var (name, text) in suites)
        {
            var ledger = LedgerSuite.Parse(name, text);
            var root = (OrderedMap)SuiteDocument.Load(text).Value!;
            var suiteKey = root.Text("suite") ?? name;
            var suiteClass = GeneratedClass(suiteKey);
            var expanded = SuiteExpansion.Cases(root);
            foreach (var testCase in ledger.Cases.Where(c => Selects(c.Tags, selection)))
            {
                ledgerCases++;
                var caseRows = expanded
                    .Where(e => Convert.ToInt32(e.Value(SuiteExpansion.TestIndexKey), CultureInfo.InvariantCulture) == testCase.Index)
                    .Select(e => new ExpectedCaseRow(
                        testCase.Tags.CatalogId ?? testCase.Name,
                        suiteKey,
                        e.Text("name") ?? testCase.Name,
                        e.Value(SuiteExpansion.ExamplesRowKey) is { } row ? Convert.ToInt32(row, CultureInfo.InvariantCulture) : null,
                        testCase.Tags.Stages.FirstOrDefault()))
                    .ToList();
                rows.AddRange(caseRows);
                var matching = selectedMethods
                    .Where(m => m.TestClass == suiteClass)
                    .Where(m => m.DisplayName == testCase.Name || m.DisplayName.StartsWith(testCase.Name + " [", StringComparison.Ordinal))
                    .ToList();
                claimed.UnionWith(matching);
                if (matching.Count != caseRows.Count)
                {
                    mismatches.Add($"{suiteKey}/{testCase.Name}: {caseRows.Count} expected row(s) but {matching.Count} generated method(s) of {suiteClass} carry active and {selection}");
                }
            }
        }

        mismatches.AddRange(selectedMethods
            .Where(m => !claimed.Contains(m))
            .Select(m => $"{m.TestClass}: '{m.DisplayName}' carries active and {selection} but no selected ledger case owns it"));
        var tests = selectedMethods.Select(m => new ExpectedTrxTest(m.TestClass, m.DisplayName)).ToArray();
        return new AcceptanceExpected(selection, headSha, ledgerCases, rows, tests, mismatches);
    }

    /// <summary>
    /// The generated class that owns a suite's cases: <c>OpaNet.Acceptance.Suites.Suite_&lt;PascalCase suite key&gt;</c>,
    /// the name <c>suiterun generate</c> gives it (<c>rego-language</c> is <c>Suite_RegoLanguage</c>).
    /// </summary>
    /// <param name="suiteKey">The suite's <c>suite:</c> key.</param>
    /// <returns>The full class name.</returns>
    public static string GeneratedClass(string suiteKey)
    {
        ArgumentNullException.ThrowIfNull(suiteKey);
        var words = NonIdentifier().Split(suiteKey)
            .Where(w => w.Length > 0)
            .Select(w => char.ToUpperInvariant(w[0]) + w[1..]);
        return $"{GeneratedNamespace}.Suite_{string.Concat(words)}";
    }

    /// <summary>Reads the generated <c>Suite_&lt;id&gt;</c> test methods through attribute metadata, without binding to MSTest.</summary>
    /// <param name="generated">The <c>OpaNet.Acceptance.MsTest</c> assembly.</param>
    /// <returns>Every generated test method.</returns>
    public static IReadOnlyList<GeneratedTestMethod> Reflect(Assembly generated)
    {
        ArgumentNullException.ThrowIfNull(generated);
        var methods = new List<GeneratedTestMethod>();
        foreach (var type in generated.GetTypes().Where(t => t.Namespace == GeneratedNamespace && t.Name.StartsWith("Suite_", StringComparison.Ordinal)))
        {
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                var attributes = method.GetCustomAttributesData();
                var testMethod = attributes.FirstOrDefault(a => a.AttributeType.FullName == TestMethodAttribute);
                if (testMethod is null)
                {
                    continue;
                }

                var displayName = testMethod.ConstructorArguments.Select(c => c.Value).OfType<string>().FirstOrDefault() ?? method.Name;
                var categories = attributes
                    .Where(a => a.AttributeType.FullName == TestCategoryAttribute)
                    .SelectMany(a => a.ConstructorArguments.Select(c => c.Value).OfType<string>())
                    .ToArray();
                methods.Add(new GeneratedTestMethod(type.FullName!, displayName, categories));
            }
        }

        return methods;
    }

    /// <summary>The one selection predicate: <c>active</c> plus the selection's gating tag.</summary>
    /// <param name="tags">The case's tags.</param>
    /// <param name="selection">The selection tag.</param>
    /// <returns>True when selected.</returns>
    public static bool Selects(TagSet tags, string selection)
    {
        ArgumentNullException.ThrowIfNull(tags);
        return tags.Switches.Contains(TagSet.Active, StringComparer.Ordinal) && string.Equals(tags.Gating, selection, StringComparison.Ordinal);
    }

    /// <summary>Serializes the set as <c>acceptance-expected.json</c>.</summary>
    /// <returns>The JSON text.</returns>
    public string ToJson() => JsonSerializer.Serialize(
        new
        {
            schema = Schema,
            selection = this.Selection,
            headSha = this.HeadSha,
            ledgerCases = this.LedgerCases,
            expectedCaseRows = this.ExpectedCaseRows,
            expectedTrxTests = this.ExpectedTrxTests,
        },
        JsonOptions);

    [GeneratedRegex("[^A-Za-z0-9]+")]
    private static partial Regex NonIdentifier();
}
