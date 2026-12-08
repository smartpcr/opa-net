// -----------------------------------------------------------------------
// <copyright file="AcceptanceExpectedTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.UnitTest;

using System.Text.Json;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Acceptance.Cli.Ledger;

/// <summary>
/// Stage 1.5: <see cref="AcceptanceExpected"/> over in-memory suites and an in-memory generated-method list
/// (in-process): one predicate, <c>active</c> plus the selection tag, projects all three sets (architecture 3.7).
/// </summary>
[TestClass]
public sealed class AcceptanceExpectedTests
{
    private const string Class = "OpaNet.Acceptance.Suites.Suite_Demo";

    [TestMethod]
    public void EachSelection_ProjectsItsOwnCasesRowsAndMethods()
    {
        var suites = Suites(
            Case("gat-001-two", "GAT-001, p0, in-process, gate, existing, cover, stage-h1, active", rows: 2) +
            Case("cio-001-three", "CIO-001, p0, process, ci-only, existing, cover, stage-h5, active", rows: 3) +
            Case("cio-002-pending", "CIO-002, p0, process, ci-only, existing, cover, stage-h5, pending", rows: 4));
        var methods = Methods("gat-001-two", 2, "active", "gate").Concat(Methods("cio-001-three", 3, "active", "ci-only")).ToList();

        var ciOnly = AcceptanceExpected.Build("ci-only", suites, methods, "abc123");
        var gate = AcceptanceExpected.Build("gate", suites, methods);

        ciOnly.LedgerCases.Should().Be(1);
        ciOnly.ExpectedCaseRows.Should().HaveCount(3).And.OnlyContain(r => r.CatalogId == "CIO-001" && r.Suite == "demo" && r.Stage == "stage-h5");
        ciOnly.ExpectedCaseRows.Select(r => r.Row).Should().Equal(0, 1, 2);
        ciOnly.ExpectedTrxTests.Should().HaveCount(3).And.OnlyContain(t => t.TestClass == Class && t.DisplayName.StartsWith("cio-001-three ["));
        ciOnly.Mismatches.Should().BeEmpty();
        gate.LedgerCases.Should().Be(1);
        gate.ExpectedCaseRows.Should().HaveCount(2).And.OnlyContain(r => r.CatalogId == "GAT-001");
        gate.ExpectedTrxTests.Should().HaveCount(2).And.OnlyContain(t => t.DisplayName.StartsWith("gat-001-two ["));
        gate.Mismatches.Should().BeEmpty();
    }

    [TestMethod]
    public void ExamplesRows_ExpandToOneExpectedRowEach_AndACaseWithoutExamplesToOne()
    {
        var suites = Suites(
            Case("gat-001-five", "GAT-001, p0, in-process, gate, existing, cover, stage-h1, active", rows: 5) +
            Case("gat-002-plain", "GAT-002, p0, in-process, gate, existing, cover, stage-h1, active", rows: 0));
        var methods = Methods("gat-001-five", 5, "active", "gate").Append(new GeneratedTestMethod(Class, "gat-002-plain", ["active", "gate"]));

        var expected = AcceptanceExpected.Build("gate", suites, methods);

        expected.LedgerCases.Should().Be(2);
        expected.ExpectedCaseRows.Should().HaveCount(6);
        expected.ExpectedCaseRows.Should().ContainSingle(r => r.CatalogId == "GAT-002").Which.Should().Be(
            new ExpectedCaseRow("GAT-002", "demo", "gat-002-plain", null, "stage-h1"));
        expected.ExpectedTrxTests.Should().HaveCount(6);
        expected.Mismatches.Should().BeEmpty();
    }

    [TestMethod]
    public void AMissingOrStrayGeneratedMethod_IsAMismatch()
    {
        var suites = Suites(Case("gat-001-two", "GAT-001, p0, in-process, gate, existing, cover, stage-h1, active", rows: 2));
        var methods = Methods("gat-001-two", 1, "active", "gate").Append(new GeneratedTestMethod(Class, "zzz-009-stray", ["active", "gate"]));

        var expected = AcceptanceExpected.Build("gate", suites, methods);

        expected.Mismatches.Should().HaveCount(2);
        expected.Mismatches.Should().Contain(m => m.StartsWith("demo/gat-001-two: 2 expected row(s) but 1 generated method(s)"));
        expected.Mismatches.Should().Contain(m => m.Contains("'zzz-009-stray'"));
    }

    [TestMethod]
    public void AMethodOfAnotherSuiteWithTheCaseName_DoesNotSatisfyTheCase()
    {
        var suites = Suites(Case("gat-001-one", "GAT-001, p0, in-process, gate, existing, cover, stage-h1, active", rows: 0));
        GeneratedTestMethod[] methods = [new("OpaNet.Acceptance.Suites.Suite_WrongSuite", "gat-001-one", ["active", "gate"])];

        var expected = AcceptanceExpected.Build("gate", suites, methods);

        expected.Mismatches.Should().HaveCount(2);
        expected.Mismatches.Should().Contain(m => m.StartsWith("demo/gat-001-one: 1 expected row(s) but 0 generated method(s) of " + Class));
        expected.Mismatches.Should().Contain(m => m.StartsWith("OpaNet.Acceptance.Suites.Suite_WrongSuite: 'gat-001-one'"));
    }

    [TestMethod]
    [DataRow("rego-language", "OpaNet.Acceptance.Suites.Suite_RegoLanguage")]
    [DataRow("application-and-authorization-integration", "OpaNet.Acceptance.Suites.Suite_ApplicationAndAuthorizationIntegration")]
    [DataRow("webassembly", "OpaNet.Acceptance.Suites.Suite_Webassembly")]
    public void TheGeneratedClass_IsThePascalCasedSuiteKey(string suiteKey, string expected) =>
        AcceptanceExpected.GeneratedClass(suiteKey).Should().Be(expected);

    [TestMethod]
    public void TheJson_CarriesTheV1SchemaFields()
    {
        var suites = Suites(Case("gat-001-two", "GAT-001, p0, in-process, gate, existing, cover, stage-h1, active", rows: 0));

        using var json = JsonDocument.Parse(AcceptanceExpected.Build("gate", suites, [], "abc123").ToJson());

        var root = json.RootElement;
        root.GetProperty("schema").GetString().Should().Be(AcceptanceExpected.Schema);
        root.GetProperty("selection").GetString().Should().Be("gate");
        root.GetProperty("headSha").GetString().Should().Be("abc123");
        root.GetProperty("ledgerCases").GetInt32().Should().Be(1);
        root.GetProperty("expectedCaseRows")[0].GetProperty("catalogId").GetString().Should().Be("GAT-001");
        root.GetProperty("expectedCaseRows")[0].GetProperty("row").ValueKind.Should().Be(JsonValueKind.Null);
        root.GetProperty("expectedTrxTests").GetArrayLength().Should().Be(0);
    }

    [TestMethod]
    public void AnUnknownSelection_IsRejected()
    {
        var act = () => AcceptanceExpected.Build("nightly", [], []);

        act.Should().Throw<ArgumentException>().WithMessage("*gate, ci-only, off-gate*");
    }

    private static (string Name, string Text)[] Suites(string cases) =>
        [("demo", $"suite: demo\ntests:\n{cases}")];

    private static string Case(string name, string tags, int rows)
    {
        var examples = rows == 0 ? string.Empty : "    examples:\n" + string.Concat(Enumerable.Range(0, rows).Select(i => $"      - n: {i}\n"));
        return $"  - name: {name}\n    tags: [{tags}]\n{examples}    steps:\n      - action: core.noop\n";
    }

    private static IEnumerable<GeneratedTestMethod> Methods(string name, int rows, params string[] categories) =>
        Enumerable.Range(0, rows).Select(i => new GeneratedTestMethod(Class, $"{name} [n={i}]", categories));
}
