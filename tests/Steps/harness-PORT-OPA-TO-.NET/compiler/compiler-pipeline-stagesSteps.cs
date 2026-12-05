// -----------------------------------------------------------------------
// <copyright file="compiler-pipeline-stagesSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.compiler;

using FluentAssertions;
using OpaNet.Conformance;
using OpaNet.Rego;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Pipeline;
using OpaNet.Rego.Syntax;
using Reqnroll;

/// <summary>
/// Step definitions for <c>compiler-pipeline-stages.feature</c> (Stage 3.2). Every scenario compiles through
/// <see cref="CompilerPipeline.CreateDefault"/> on the pinned OPA 1.23.0 profile; the A4 scenario reads the corpus and
/// <c>exclusions.json</c> embedded in OpaNet.Conformance.
/// </summary>
[Binding]
public sealed class CompilerPipelineStagesSteps
{
    private const string RewriteNegationV2 = "RewriteNegationV2";

    // Committed count of corpus cases whose want_error_code is compile-time. The pinned OPA 1.23.0 corpus asserts only
    // eval_builtin_error, eval_type_error and eval_conflict_error, so this is 0. A corpus bump or a loader change that
    // alters it must update this value deliberately.
    private const int ExpectedCompileTimeCaseCount = 0;

    // The compiler (not the parser or the evaluator) raises these codes (architecture.md 2.3.1).
    private static readonly IReadOnlySet<string> CompileTimeCodes = new HashSet<string>(StringComparer.Ordinal)
    {
        DiagnosticCodes.CompileError,
        DiagnosticCodes.TypeError,
        DiagnosticCodes.UnsafeVarError,
        DiagnosticCodes.RecursionError,
    };

    private readonly IReqnrollOutputHelper output;
    private readonly Dictionary<string, Module> modules = new(StringComparer.Ordinal);

    private CompilerPipeline pipeline = CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0);
    private IReadOnlyList<string> stageNames = [];
    private CompileResult? result;
    private List<ConformanceCase> corpusCases = [];
    private List<(ConformanceCase Case, string Outcome, string? Failure)> classified = [];

    public CompilerPipelineStagesSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    private CompileResult Result => this.result ?? throw new InvalidOperationException("The modules were not compiled.");

    // ---------------- stage order ----------------
    [Given(@"^the constructed default CompilerPipeline$")]
    public void GivenTheDefaultPipeline()
    {
        this.pipeline = CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0);
    }

    [When(@"^its stage names are listed$")]
    public void WhenStageNamesAreListed()
    {
        this.stageNames = this.pipeline.StageNames;
        this.output.WriteLine($"pipeline.stage_count={this.stageNames.Count} stages={string.Join(",", this.stageNames)}");
    }

    [Then(@"^apart from RewriteNegationV2 they equal the committed upstream list in order$")]
    public void ThenStagesEqualUpstream(DataTable table)
    {
        var expected = table.Rows.Select(r => r["stage"]).ToList();
        expected.Should().HaveCount(35, "compile.go NewCompiler lists 35 stages at commit 7c0ba9d");
        this.stageNames.Where(n => n != RewriteNegationV2).Should().Equal(expected);
        StageNames.Upstream.Should().Equal(expected);
    }

    [Then(@"^RewriteNegationV2 appears at most once and never before ResolveRefs$")]
    public void ThenRewriteNegationV2IsPlaced()
    {
        var positions = this.stageNames.Select((n, i) => (n, i)).Where(p => p.n == RewriteNegationV2).Select(p => p.i).ToList();
        positions.Should().HaveCountLessThanOrEqualTo(1);
        if (positions.Count == 1)
        {
            positions[0].Should().BeGreaterThan(this.stageNames.ToList().IndexOf(StageNames.ResolveRefs));
        }

        this.output.WriteLine($"pipeline.rewrite_negation_v2_index={(positions.Count == 1 ? positions[0] : -1)}");
    }

    [Then(@"^every stage name is unique$")]
    public void ThenStageNamesUnique()
    {
        this.stageNames.Should().OnlyHaveUniqueItems();
    }

    [Then(@"^compiling a valid module executes every listed stage in that order$")]
    public void ThenValidModuleRunsEveryStage()
    {
        this.AddModule("test-0.rego", "package x\n\np := 1\n");
        var compiled = this.pipeline.Compile(this.modules);
        compiled.Errors.Should().BeEmpty();
        compiled.ExecutedStages.Should().Equal(this.stageNames);
    }

    // ---------------- module compilation ----------------
    [Given(@"^a v1 module ""([^""]+)"" whose first line is ""(.*)""$")]
    public void GivenModuleOnOneLine(string name, string line)
    {
        this.AddModule(name, line + "\n");
    }

    [Given(@"^a v1 module ""([^""]+)"" with the lines$")]
    public void GivenModuleWithLines(string name, DataTable table)
    {
        this.AddModule(name, string.Join("\n", table.Rows.Select(r => r["line"])) + "\n");
    }

    [Given(@"^a pipeline with StopAfter\(""([^""]+)""\)$")]
    public void GivenPipelineStoppingAfter(string stage)
    {
        this.pipeline = CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0).StopAfter(stage);
        this.pipeline.StopAfterStage.Should().Be(stage);
    }

    [When(@"^the modules are compiled$")]
    public void WhenCompiled()
    {
        this.modules.Should().NotBeEmpty();
        this.result = this.pipeline.Compile(this.modules);
        foreach (var e in this.result.Errors)
        {
            this.output.WriteLine($"error {e.Code} {e.Location?.File}:{e.Location?.Row} {e.Message}");
        }

        this.output.WriteLine($"executed.last={this.result.ExecutedStages.LastOrDefault()} executed.count={this.result.ExecutedStages.Count}");
    }

    [Then(@"^exactly (\d+) errors? (?:is|are) raised$")]
    public void ThenExactlyErrors(int count)
    {
        this.Result.Errors.Should().HaveCount(count);
    }

    [Then(@"^no error is raised$")]
    public void ThenNoError()
    {
        this.Result.Errors.Should().BeEmpty();
        this.Result.Success.Should().BeTrue();
    }

    [Then(@"^error (\d+) has code ""([^""]+)""$")]
    public void ThenErrorHasCode(int index, string code)
    {
        this.Result.Errors[index - 1].Code.Should().Be(code);
    }

    [Then(@"^error (\d+) has message ""([^""]+)""$")]
    public void ThenErrorHasMessage(int index, string message)
    {
        this.Result.Errors[index - 1].Message.Should().Be(message);
    }

    [Then(@"^error (\d+) is located at ""([^""]+)"" row (\d+)$")]
    public void ThenErrorIsLocated(int index, string file, int row)
    {
        var location = this.Result.Errors[index - 1].Location;
        location.Should().NotBeNull();
        location!.File.Should().Be(file);
        location.Row.Should().Be(row);
    }

    [Then(@"^every error has code ""([^""]+)""$")]
    public void ThenEveryErrorHasCode(string code)
    {
        this.Result.Errors.Should().NotBeEmpty();
        this.Result.Errors.Should().OnlyContain(e => e.Code == code);
    }

    [Then(@"^a recursion error names rule ""([^""]+)"" in the cycle ""([^""]+)""$")]
    public void ThenRecursionErrorNamesRule(string rule, string cycle)
    {
        this.Result.Errors.Select(e => e.Message).Should().Contain($"rule {rule} is recursive: {cycle}");
    }

    [Then(@"^compilation stopped after stage ""([^""]+)""$")]
    public void ThenStoppedAfter(string stage)
    {
        this.Result.ExecutedStages.Should().NotBeEmpty();
        this.Result.ExecutedStages[^1].Should().Be(stage);
    }

    // ---------------- StopAfter ----------------
    [Then(@"^the last executed stage is ""([^""]+)""$")]
    public void ThenLastExecutedStage(string stage) => this.ThenStoppedAfter(stage);

    [Then(@"^stage ""([^""]+)"" did not execute$")]
    public void ThenStageDidNotExecute(string stage)
    {
        this.Result.ExecutedStages.Should().NotContain(stage);
    }

    [Then(@"^no rule index is attached to the result$")]
    public void ThenNoRuleIndex()
    {
        this.Result.HasRuleIndices.Should().BeFalse();
    }

    [Then(@"^no stage after ""([^""]+)"" executed$")]
    public void ThenNoStageAfter(string stage)
    {
        var all = CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0).StageNames.ToList();
        var cut = all.IndexOf(stage);
        cut.Should().BeGreaterThanOrEqualTo(0);
        this.Result.ExecutedStages.Should().Equal(all.Take(cut + 1));

        // BuildRequiredCapabilities runs last upstream; a stopped pipeline never reaches it.
        this.Result.RequiredCapabilities.Should().BeNull();
    }

    // ---------------- A4 corpus ----------------
    [Given(@"^every corpus case asserting want_error_code with a compile-time code$")]
    public void GivenCompileTimeCorpusCases()
    {
        ConformanceCorpus.Cases.Should().NotBeEmpty("the vendored OPA 1.23.0 corpus is embedded");
        this.corpusCases = ConformanceCorpus.Cases
            .Where(c => c.WantErrorCode is { } code && CompileTimeCodes.Contains(code))
            .ToList();

        // With an expected count of 0, a loader that stopped reading want_error_code would also yield 0; require the
        // evaluation-time codes to still be loaded so the filter above is actually exercised.
        ConformanceCorpus.Cases.Should().Contain(
            c => c.WantErrorCode != null,
            "the loader must surface want_error_code (OPA 1.23.0 asserts eval_* codes)");
        this.corpusCases.Should().HaveCount(
            ExpectedCompileTimeCaseCount,
            "the compile-time case count is pinned for OPA 1.23.0; update ExpectedCompileTimeCaseCount when the corpus changes. Cases: {0}",
            string.Join(", ", this.corpusCases.Select(c => $"{c.Id}={c.WantErrorCode}")));
    }

    [When(@"^each case is compiled directly through the default CompilerPipeline$")]
    public void WhenEachCaseIsCompiled()
    {
        this.classified = this.corpusCases.Select(c =>
        {
            var (outcome, failure) = this.Classify(c);
            return (c, outcome, failure);
        }).ToList();
    }

    [Then(@"^each case passes, is excluded with reason and owner, or is classified unsupported_builtin$")]
    public void ThenEachCaseIsAccountedFor()
    {
        var failures = this.classified.Where(x => x.Failure is not null).Select(x => $"{x.Case.Id}: {x.Failure}").ToList();
        failures.Should().BeEmpty();

        foreach (var (testCase, outcome, _) in this.classified.Where(x => x.Outcome == "excluded"))
        {
            var exclusion = ConformanceCorpus.Exclusions[testCase.Id];
            exclusion.Reason.Should().NotBeNullOrWhiteSpace($"exclusion of {testCase.Id} needs a reason");
            exclusion.Owner.Should().NotBeNullOrWhiteSpace($"exclusion of {testCase.Id} needs an owner");
        }

        // The set is empty at the pin (see ExpectedCompileTimeCaseCount); the control cases in a later step prove the
        // classifier itself is live. A corpus-skipped case is not accepted on its own: it must be listed in
        // exclusions.json with a reason and an owner, so it is classified "excluded".
        var accepted = new[] { "error_text_pass", "code_pass", "excluded", ConformanceActual.UnsupportedBuiltinPrefix };
        this.classified.Where(x => !accepted.Contains(x.Outcome)).Select(x => $"{x.Case.Id}: {x.Outcome}").Should().BeEmpty();
    }

    [Then(@"^the error-text pass count is logged separately from code-only passes$")]
    public void ThenCountsAreLogged()
    {
        int Count(string outcome) => this.classified.Count(x => x.Outcome == outcome);
        this.output.WriteLine(
            $"conformance.compile_case_count={this.classified.Count} conformance.error_text_pass_count={Count("error_text_pass")} " +
            $"conformance.code_pass_count={Count("code_pass")} conformance.excluded_count={Count("excluded")} " +
            $"conformance.unsupported_builtin_count={Count(ConformanceActual.UnsupportedBuiltinPrefix)} conformance.skipped_count={Count("skipped")}");
    }

    [Then(@"^the classifier is not vacuous on these control cases$")]
    public void ThenClassifierControls(DataTable table)
    {
        foreach (var row in table.Rows)
        {
            var wantError = string.IsNullOrEmpty(row["want_error"]) ? null : row["want_error"];
            var control = new ConformanceCase
            {
                File = "a4/control.yaml",
                Index = 0,
                Id = "a4/control.yaml#control",
                Note = "control",
                Query = "data.x.p = x",
                Modules = [row["module"].Replace("\\n", "\n", StringComparison.Ordinal)],
                WantErrorCode = row["want_error_code"],
                WantError = wantError,
            };

            var (outcome, failure) = this.Classify(control);
            this.output.WriteLine($"control {row["want_error_code"]} '{wantError}' -> {outcome} {failure}");
            outcome.Should().Be(row["outcome"], $"control case {row["module"]} / {row["want_error_code"]} / '{wantError}'");
            (failure is null).Should().Be(outcome != "fail");
        }
    }

    // Mirrors OpaNet.Conformance.CompileConformanceTests: excluded and skipped cases are not compiled; a case whose only
    // errors are undefined namespaced functions is unsupported_builtin; otherwise the first error must carry the wanted
    // code and want_error (when given) must occur in OPA's error text.
    private (string Outcome, string? Failure) Classify(ConformanceCase testCase)
    {
        if (ConformanceCorpus.Exclusions.ContainsKey(testCase.Id))
        {
            return ("excluded", null);
        }

        if (testCase.Skip)
        {
            return ("skipped", null);
        }

        var compiled = this.CompileCase(testCase);
        if (IsUnsupportedBuiltin(compiled))
        {
            return (ConformanceActual.UnsupportedBuiltinPrefix, null);
        }

        if (compiled.Success)
        {
            return ("fail", $"compiled without errors, want {testCase.WantErrorCode}");
        }

        var first = compiled.Errors[0];
        if (first.Code != testCase.WantErrorCode)
        {
            return ("fail", $"got {first.Code}: {first.Message}, want {testCase.WantErrorCode}");
        }

        if (testCase.WantError is null)
        {
            return ("code_pass", null);
        }

        var text = ErrorText(compiled.Errors);
        return text.Contains(testCase.WantError, StringComparison.Ordinal)
            ? ("error_text_pass", null)
            : ("fail", $"error text {text} does not contain {testCase.WantError}");
    }

    private CompileResult CompileCase(ConformanceCase testCase)
    {
        var caseModules = new Dictionary<string, Module>(StringComparer.Ordinal);
        for (var i = 0; i < testCase.Modules.Count; i++)
        {
            var name = $"test-{i}.rego";
            caseModules[name] = Lower(name, testCase.Modules[i], requireClean: false);
        }

        return CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0).Compile(caseModules);
    }

    private static bool IsUnsupportedBuiltin(CompileResult compiled)
    {
        const string Prefix = "undefined function ";
        var names = compiled.Errors
            .Select(e => e.Code == DiagnosticCodes.TypeError && e.Message.StartsWith(Prefix, StringComparison.Ordinal) ? e.Message[Prefix.Length..] : null)
            .ToList();
        return names.Count > 0 && names.All(n => n is not null && n.Contains('.') && !n.StartsWith("data.", StringComparison.Ordinal));
    }

    // ast.Errors.Error(): one error prints as "1 error occurred: file:row: code: message"; several get an "N errors occurred:" header.
    private static string ErrorText(IReadOnlyList<Diagnostic> errors)
    {
        static string One(Diagnostic e) => e.Location is { } l ? $"{l.File}:{l.Row}: {e.Code}: {e.Message}" : $"{e.Code}: {e.Message}";
        return errors.Count == 1
            ? $"1 error occurred: {One(errors[0])}"
            : $"{errors.Count} errors occurred:\n" + string.Join('\n', errors.Select(One));
    }

    private static Module Lower(string name, string source, bool requireClean)
    {
        var (module, diagnostics) = AstLowerer.Lower(Parser.Instance.Parse(SourceText.From(source, name), new ParserOptions(RegoVersion.V1)));
        if (requireClean)
        {
            diagnostics.Should().BeEmpty($"module {name} must parse cleanly");
        }

        return module ?? throw new InvalidOperationException($"module {name} has no package");
    }

    private void AddModule(string name, string source)
    {
        this.modules[name] = Lower(name, source, requireClean: true);
    }
}
