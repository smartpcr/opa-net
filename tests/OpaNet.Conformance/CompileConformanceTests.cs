// -----------------------------------------------------------------------
// <copyright file="CompileConformanceTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Pipeline;
using OpaNet.Rego.Syntax;

/// <summary>
/// Scenario A4 (E2E-P3-05): the corpus compiled directly through <see cref="CompilerPipeline"/>, without the
/// evaluator. A case expecting a compile-time error code must produce it (and its <c>want_error</c> text is
/// compared verbatim), be in <c>exclusions.json</c>, or be classified <c>unsupported_builtin</c>; every other case
/// expects its modules to compile, because OPA compiled them before evaluating.
/// </summary>
[TestClass]
public sealed class CompileConformanceTests
{
    /// <summary>The error codes the compiler (not the parser or the evaluator) raises.</summary>
    public static readonly IReadOnlySet<string> CompileTimeCodes = new HashSet<string>(StringComparer.Ordinal)
    {
        DiagnosticCodes.CompileError,
        DiagnosticCodes.TypeError,
        DiagnosticCodes.UnsafeVarError,
        DiagnosticCodes.RecursionError,
    };

    private static readonly CompilerPipeline Pipeline = CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0);

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void CompileTimeErrorCases_EachPassesIsExcludedOrIsUnsupported()
    {
        var cases = ConformanceCorpus.Cases.Where(c => c.WantErrorCode is { } code && CompileTimeCodes.Contains(code)).ToList();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var failures = new List<string>();
        foreach (var testCase in cases)
        {
            var (outcome, failure) = Classify(testCase);
            counts[outcome] = counts.GetValueOrDefault(outcome) + 1;
            if (failure is not null)
            {
                failures.Add($"{testCase.Id}: {failure}");
            }
        }

        // OPA 1.23.0's corpus asserts only evaluation-time codes, so this set is empty at the pin; the gate still runs
        // so a re-vendored corpus with compile-time cases is checked without code changes.
        this.TestContext.WriteLine(
            $"conformance.compile_case_count={cases.Count} " + string.Join(' ', counts.OrderBy(k => k.Key).Select(k => $"conformance.{k.Key}_count={k.Value}")));
        failures.Should().BeEmpty();
    }

    [TestMethod]
    public void CasesWithoutCompileTimeErrors_CompileWithoutErrors()
    {
        var cases = ConformanceCorpus.Cases
            .Where(c => c.WantErrorCode is null || !(CompileTimeCodes.Contains(c.WantErrorCode) || c.WantErrorCode == DiagnosticCodes.ParseError))
            .Where(c => c.Modules.Count > 0)
            .ToList();
        cases.Should().NotBeEmpty();

        var failures = new List<string>();
        var excluded = 0;
        var unsupported = 0;
        foreach (var testCase in cases)
        {
            if (ConformanceCorpus.Exclusions.ContainsKey(testCase.Id))
            {
                excluded++;
                continue;
            }

            var result = Compile(testCase);
            if (UnsupportedBuiltin(result) is { } builtin)
            {
                this.TestContext.WriteLine($"{testCase.Id}: {ConformanceActual.UnsupportedBuiltin(builtin).InconclusiveReason}");
                unsupported++;
            }
            else if (!result.Success)
            {
                var first = result.Errors[0];
                failures.Add($"{testCase.Id}: {first.Code} {first.Location?.File}:{first.Location?.Row} {first.Message}");
            }
        }

        this.TestContext.WriteLine(
            $"conformance.compile_clean_count={cases.Count - excluded - unsupported - failures.Count} excluded={excluded} unsupported={unsupported}");
        failures.Should().BeEmpty($"OPA 1.23.0 compiled the modules of all {cases.Count} cases");
    }

    [TestMethod]
    public void V2CompileErrorCases_EachMatchesWantErrorCodeAndWantError()
    {
        // Stage 3.4 / E2E-P3-10: every discovered `import rego.v2` case asserting a compile-time error must pass on
        // both code and text; none may be excluded. OPA 1.23.0's v2 cases assert none, so the count is pinned at 0
        // and a re-vendored corpus that adds some must update it deliberately.
        const int ExpectedV2CompileErrorCaseCount = 0;
        var v2Files = ConformanceSummary.DiscoverV2Files(ConformanceCorpus.Cases).ToHashSet(StringComparer.Ordinal);
        v2Files.Should().NotBeEmpty("the embedded corpus has modules importing rego.v2");
        var v2Cases = ConformanceCorpus.Cases.Where(c => v2Files.Contains(c.File)).ToList();
        var errorCases = v2Cases.Where(c => c.WantErrorCode is { } code && CompileTimeCodes.Contains(code)).ToList();

        var failures = errorCases
            .Select(c => (Case: c, Result: Classify(c)))
            .Where(x => x.Result.Outcome is not ("error_text_pass" or "code_pass") || (x.Case.WantError is not null && x.Result.Outcome != "error_text_pass"))
            .Select(x => $"{x.Case.Id}: {x.Result.Outcome} {x.Result.Failure}")
            .ToList();

        // The gate is not vacuous: the v2 modules really are compiled at V2 and every v2 case that expects no
        // compile error compiles cleanly.
        var v2Modules = v2Cases.SelectMany(c => c.Modules).Where(m => m.Contains("import rego.v2", StringComparison.Ordinal)).ToList();
        v2Modules.Should().NotBeEmpty();
        v2Modules.Select(m => AstLowerer.Lower(Parser.Instance.Parse(SourceText.From(m, "v2.rego"), new ParserOptions(RegoVersion.V1))).Module?.RegoVersion)
            .Should().OnlyContain(v => v == RegoVersion.V2);
        var unclean = v2Cases.Except(errorCases)
            .Where(c => c.Modules.Count > 0 && c.WantErrorCode != DiagnosticCodes.ParseError && !ConformanceCorpus.Exclusions.ContainsKey(c.Id))
            .Select(c => (Case: c, Result: Compile(c)))
            .Where(x => !x.Result.Success)
            .Select(x => $"{x.Case.Id}: {x.Result.Errors[0].Code} {x.Result.Errors[0].Message}")
            .ToList();

        this.TestContext.WriteLine($"conformance.v2_file_count={v2Files.Count} conformance.v2_case_count={v2Cases.Count} conformance.v2_compile_error_case_count={errorCases.Count}");
        failures.Should().BeEmpty();
        unclean.Should().BeEmpty();
        errorCases.Should().HaveCount(
            ExpectedV2CompileErrorCaseCount,
            "the v2 compile-error case count is pinned for OPA 1.23.0. Cases: {0}",
            string.Join(", ", errorCases.Select(c => $"{c.Id}={c.WantErrorCode}")));
    }

    [TestMethod]
    public void Classify_CaseExpectingACompileError_ComparesCodeAndText()
    {
        var unsafeVar = Case("package x\n\np if { x > 1 }\n", DiagnosticCodes.UnsafeVarError, "1 error occurred: test-0.rego:3: rego_unsafe_var_error: var x is unsafe");
        Classify(unsafeVar).Should().Be(("error_text_pass", (string?)null));
        Classify(unsafeVar with { WantError = "var x is unsafe" }).Should().Be(("error_text_pass", (string?)null));
        Classify(unsafeVar with { WantError = "var y is unsafe" }).Outcome.Should().Be("fail");
        Classify(unsafeVar with { WantError = null }).Should().Be(("code_pass", (string?)null));
        Classify(unsafeVar with { WantErrorCode = DiagnosticCodes.TypeError }).Outcome.Should().Be("fail");
        Classify(Case("package x\n\np := 1\n", DiagnosticCodes.CompileError, null)).Failure.Should().Be("compiled without errors, want rego_compile_error");
        Classify(Case("package x\n\np := test.sleep(\"1ms\")\n", DiagnosticCodes.TypeError, null)).Should().Be(("unsupported_builtin", (string?)null));
    }

    // Excluded and skipped cases are not compiled; a case whose required builtins fall outside the supported profile
    // is unsupported_builtin; otherwise the first error must carry the wanted code, and want_error (when given) must
    // occur in OPA's error text.
    private static (string Outcome, string? Failure) Classify(ConformanceCase testCase)
    {
        if (ConformanceCorpus.Exclusions.ContainsKey(testCase.Id))
        {
            return ("excluded", null);
        }

        if (testCase.Skip)
        {
            return ("skipped", null);
        }

        var result = Compile(testCase);
        if (UnsupportedBuiltin(result) is not null)
        {
            return (ConformanceActual.UnsupportedBuiltinPrefix, null);
        }

        if (result.Success)
        {
            return ("fail", $"compiled without errors, want {testCase.WantErrorCode}");
        }

        var first = result.Errors[0];
        if (first.Code != testCase.WantErrorCode)
        {
            return ("fail", $"got {first.Code}: {first.Message}, want {testCase.WantErrorCode}");
        }

        if (testCase.WantError is null)
        {
            return ("code_pass", null);
        }

        var text = ErrorText(result.Errors);
        return text.Contains(testCase.WantError, StringComparison.Ordinal)
            ? ("error_text_pass", null)
            : ("fail", $"error text {text} does not contain {testCase.WantError}");
    }

    // A case calling a function that is neither a rule nor a builtin of the profile (e.g. test.sleep, which only OPA's
    // case runner registers) references a builtin outside it: architecture.md 2.3.1 classifies it unsupported_builtin.
    private static string? UnsupportedBuiltin(CompileResult result)
    {
        const string Prefix = "undefined function ";
        var names = result.Errors.Select(e => e.Code == DiagnosticCodes.TypeError && e.Message.StartsWith(Prefix, StringComparison.Ordinal) ? e.Message[Prefix.Length..] : null).ToList();

        // Rule refs print rooted at data; an undotted name is more likely a typo than a namespaced builtin.
        return names.Count > 0 && names.All(n => n is not null && n.Contains('.') && !n.StartsWith("data.", StringComparison.Ordinal)) ? names[0] : null;
    }

    // ast.Errors.Error(): a single error prints as "file:row: code: message"; several get an "N errors occurred:" header.
    private static string ErrorText(IReadOnlyList<Diagnostic> errors)
    {
        static string One(Diagnostic e) => e.Location is { } l ? $"{l.File}:{l.Row}: {e.Code}: {e.Message}" : $"{e.Code}: {e.Message}";
        return errors.Count == 1
            ? $"1 error occurred: {One(errors[0])}"
            : $"{errors.Count} errors occurred:\n" + string.Join('\n', errors.Select(One));
    }

    // Upstream's case runner names the modules test-<i>.rego and parses them at the v1 baseline.
    private static CompileResult Compile(ConformanceCase testCase)
    {
        var modules = new Dictionary<string, Module>(StringComparer.Ordinal);
        for (var i = 0; i < testCase.Modules.Count; i++)
        {
            var name = $"test-{i}.rego";
            var (module, _) = AstLowerer.Lower(Parser.Instance.Parse(SourceText.From(testCase.Modules[i], name), new ParserOptions(RegoVersion.V1)));
            modules[name] = module ?? throw new InvalidOperationException($"{testCase.Id}: module {i} has no package");
        }

        return Pipeline.Compile(modules);
    }

    private static ConformanceCase Case(string module, string code, string? wantError) => new()
    {
        File = "a4/synthetic.yaml",
        Index = 0,
        Id = "a4/synthetic.yaml#case",
        Note = "case",
        Query = "data.x.p = x",
        Modules = [module],
        WantErrorCode = code,
        WantError = wantError,
    };
}
