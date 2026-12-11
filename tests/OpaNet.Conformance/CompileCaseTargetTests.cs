// -----------------------------------------------------------------------
// <copyright file="CompileCaseTargetTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// The vendored compile cases run through <see cref="ConformanceCorpus.Target"/> with their own <c>strict</c> and
/// <c>print_statements</c> settings and every wanted diagnostic (D-29 (d)), through public members only.
/// </summary>
[TestClass]
public sealed class CompileCaseTargetTests
{
    private const string Imports = "imports/test-imports-rego-v2.yaml#imports/";
    private const string Print = "print/test-print-undeclared-var.yaml#print/";

    public static IEnumerable<object[]> PassingCases =>
    [
        [Imports + "rego-v2-duplicate", new[] { "test-0.rego:4:1: rego_compile_error: import must not shadow import rego.v2" }],
        [Imports + "rego-v2-duplicate-alongside-rego-v1", new[] { "test-0.rego:5:1: rego_compile_error: import must not shadow import rego.v2" }],
        [Print + "undeclared-var-declared-by-some", new[] { "test-0.rego:5:8: rego_compile_error: var x is undeclared" }],
        [
            Print + "undeclared-var-declared-by-some-reports-each-operand",
            new[] { "test-0.rego:5:8: rego_compile_error: var x is undeclared", "test-0.rego:5:11: rego_compile_error: var y is undeclared" },
        ],
        [Print + "undeclared-var-in-every-body-does-not-implicate-key-var", new[] { "test-0.rego:5:9: rego_compile_error: var q is undeclared" }],
    ];

    [TestMethod]
    public void ImportsAndPrint_ThroughTheCorpusTarget_FailNothing()
    {
        var cases = ImportsAndPrint();
        var outcomes = cases.ToDictionary(c => c.Id, c => ConformanceRunner.Run(c, ConformanceCorpus.Target, ConformanceCorpus.Exclusions));

        outcomes.Should().HaveCount(6);
        outcomes.Values.Should().NotContain(o => o.Kind == ConformanceOutcomeKind.Failed || o.Kind == ConformanceOutcomeKind.Inconclusive);
        var strict = outcomes[Imports + "rego-v2-not-reported-unused"];
        strict.Kind.Should().Be(ConformanceOutcomeKind.Unsupported);
        strict.Message.Should().Contain("strict").And.Contain("PG-18");
        outcomes.Where(o => o.Key != Imports + "rego-v2-not-reported-unused").Should().OnlyContain(
            o => o.Value.Kind == ConformanceOutcomeKind.Passed && o.Value.ErrorTextMatched == true);
    }

    [TestMethod]
    [DynamicData(nameof(PassingCases))]
    public void CompileCase_ThroughTheCorpusTarget_ReportsExactlyItsWantedDiagnostics(string id, string[] diagnostics)
    {
        var testCase = ImportsAndPrint().Single(c => c.Id == id);

        var outcome = ConformanceRunner.Run(testCase, ConformanceCorpus.Target, ConformanceCorpus.Exclusions);
        var actual = ConformanceCorpus.Target.Run(testCase);

        outcome.Kind.Should().Be(ConformanceOutcomeKind.Passed, outcome.Message);
        actual.Kind.Should().Be(ConformanceActualKind.Error);
        actual.ErrorCode.Should().Be("rego_compile_error");
        var lines = actual.ErrorMessage!.Split('\n');
        lines[0].Should().Be(diagnostics.Length == 1 ? $"1 error occurred: {diagnostics[0]}" : $"{diagnostics.Length} errors occurred:");
        if (diagnostics.Length > 1)
        {
            lines.Skip(1).Should().Equal(diagnostics);
        }
    }

    [TestMethod]
    public void PrintCases_WithPrintStatementsOff_CompileWithoutErrorAndFail()
    {
        var print = CompileCaseLoader.LoadAll(typeof(ConformanceCorpus).Assembly)
            .Where(c => c.File.StartsWith("print/", StringComparison.Ordinal))
            .ToList();

        print.Should().HaveCount(3).And.OnlyContain(c => c.PrintStatements);
        foreach (var compileCase in print)
        {
            var testCase = (compileCase with { PrintStatements = false }).ToConformanceCase();

            var outcome = ConformanceRunner.Run(testCase, ConformanceCorpus.Target, ConformanceCorpus.Exclusions);

            ConformanceCorpus.Target.Run(testCase).Kind.Should().Be(ConformanceActualKind.Result, "{0} compiles once print() is erased", testCase.Id);
            outcome.Kind.Should().Be(ConformanceOutcomeKind.Failed, testCase.Id);
            outcome.Message.Should().Contain("but got success");
        }
    }

    [TestMethod]
    public void ExhaustiveCase_WithAnUnwantedExtraDiagnostic_Fails()
    {
        var compileCase = CompileCaseLoader.LoadAll(typeof(ConformanceCorpus).Assembly)
            .Single(c => c.Note == "print/undeclared-var-declared-by-some-reports-each-operand");
        var oneWanted = compileCase with { WantErrors = compileCase.WantErrors.Take(1).ToList() };

        var outcome = ConformanceRunner.Run(oneWanted.ToConformanceCase(), ConformanceCorpus.Target, ConformanceCorpus.Exclusions);
        var relaxed = ConformanceRunner.Run((oneWanted with { Exhaustive = false }).ToConformanceCase(), ConformanceCorpus.Target, ConformanceCorpus.Exclusions);

        outcome.Kind.Should().Be(ConformanceOutcomeKind.Failed);
        outcome.Message.Should().Contain("unexpected (exhaustive) test-0.rego:5:11: rego_compile_error: var y is undeclared");
        relaxed.Kind.Should().Be(ConformanceOutcomeKind.Passed, "a non-exhaustive case allows extra diagnostics");
    }

    [TestMethod]
    public void CompileCase_WithAWrongPosition_FailsWithoutMatchingTheText()
    {
        var compileCase = CompileCaseLoader.LoadAll(typeof(ConformanceCorpus).Assembly)
            .Single(c => c.Note == "print/undeclared-var-declared-by-some");
        var moved = compileCase with { WantErrors = [compileCase.WantErrors[0] with { Row = 6 }] };

        var outcome = ConformanceRunner.Run(moved.ToConformanceCase(), ConformanceCorpus.Target, ConformanceCorpus.Exclusions);
        var actual = ConformanceCorpus.Target.Run(moved.ToConformanceCase());

        outcome.Kind.Should().Be(ConformanceOutcomeKind.Failed);
        outcome.Message.Should().Contain("expected error code \"rego_compile_error\" but got \"opanet_compile_case_mismatch\"");
        actual.ErrorMessage.Should().Contain("missing want_errors[0] (rego_compile_error at test-0.rego:6:8)")
            .And.Contain("unexpected (exhaustive) test-0.rego:5:8: rego_compile_error: var x is undeclared");
    }

    private static List<ConformanceCase> ImportsAndPrint() =>
        ConformanceCorpus.Load(ConformanceSource.CompileCases)
            .Where(c => c.File.StartsWith("imports/", StringComparison.Ordinal) || c.File.StartsWith("print/", StringComparison.Ordinal))
            .ToList();
}
