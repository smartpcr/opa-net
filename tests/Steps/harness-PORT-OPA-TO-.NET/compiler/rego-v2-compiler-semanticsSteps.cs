// -----------------------------------------------------------------------
// <copyright file="rego-v2-compiler-semanticsSteps.cs" company="Microsoft Corp.">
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
/// Step definitions for <c>rego-v2-compiler-semantics.feature</c> (Stage 3.4). Modules are parsed at the V1 baseline
/// (as OPA's case runner does) and compiled through <see cref="CompilerPipeline.CreateDefault"/> on the pinned OPA
/// 1.23.0 profile; the corpus scenario reads the cases and <c>exclusions.json</c> embedded in OpaNet.Conformance.
/// </summary>
[Binding]
public sealed class RegoV2CompilerSemanticsSteps
{
    // Committed count of `import rego.v2` corpus cases asserting a compile-time error. OPA 1.23.0's v2 cases assert
    // none, so this is 0 (matching CompileConformanceTests); a corpus bump that changes it must update it deliberately.
    private const int ExpectedV2CompileErrorCaseCount = 0;

    private readonly IReqnrollOutputHelper output;
    private readonly Dictionary<string, Module> modules = new(StringComparer.Ordinal);

    private CompileResult? result;
    private List<ConformanceCase> v2Cases = [];
    private List<ConformanceCase> v2ErrorCases = [];
    private List<(ConformanceCase Case, string Outcome, string? Failure)> classified = [];

    public RegoV2CompilerSemanticsSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    private static CompilerPipeline Pipeline => CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0);

    private CompileResult Result => this.result ?? throw new InvalidOperationException("The modules were not compiled.");

    // ---------------- module setup and compilation ----------------
    [Given(@"^module ""([^""]+)"" in package ""([^""]+)"" with ""import rego\.v2"" and the rule ""(.+)""$")]
    public void GivenV2ModuleInPackage(string name, string package, string rule)
    {
        this.AddModule(name, $"package {package}\nimport rego.v2\n{rule}\n");
    }

    [Given(@"^module ""([^""]+)"" in package ""([^""]+)"" with the rule ""(.+)""$")]
    public void GivenV1ModuleInPackage(string name, string package, string rule)
    {
        this.AddModule(name, $"package {package}\n{rule}\n");
    }

    [Given(@"^a V2 module ""([^""]+)"" with the rule ""(.+)""$")]
    public void GivenV2Module(string name, string rule)
    {
        this.AddModule(name, $"package m\nimport rego.v2\n{rule}\n");
    }

    [When(@"^the v2 semantics modules are compiled together$")]
    public void WhenCompiledTogether()
    {
        this.modules.Should().NotBeEmpty();
        this.result = Pipeline.Compile(this.modules);
        this.Log(this.result);
    }

    // ---------------- per-module negation rewrite ----------------
    [Then(@"^module ""([^""]+)"" has Rego version ""(V\d)"" and module ""([^""]+)"" has Rego version ""(V\d)""$")]
    public void ThenModuleVersions(string a, string aVersion, string b, string bVersion)
    {
        this.modules[a].RegoVersion.Should().Be(Enum.Parse<RegoVersion>(aVersion));
        this.modules[b].RegoVersion.Should().Be(Enum.Parse<RegoVersion>(bVersion));
        this.Result.Modules[a].RegoVersion.Should().Be(Enum.Parse<RegoVersion>(aVersion));
        this.Result.Modules[b].RegoVersion.Should().Be(Enum.Parse<RegoVersion>(bVersion));
    }

    [Then(@"^the v2 semantics compilation raises no error$")]
    public void ThenNoError()
    {
        this.Result.Errors.Should().BeEmpty();
        this.Result.Success.Should().BeTrue();
    }

    [Then(@"^stage ""([^""]+)"" ran during the v2 semantics compilation$")]
    public void ThenStageRan(string stage)
    {
        this.Result.ExecutedStages.Should().Contain(stage);
        StageNames.RewriteNegationV2.Should().Be(stage);
    }

    [Then(@"^the ""([^""]+)"" body of module ""([^""]+)"" is a single implicit-body not wrapper around the non-negated comparison$")]
    public void ThenBodyIsWrapped(string rule, string module)
    {
        var body = this.Body(module, rule);
        var wrapper = body.Exprs.Should().ContainSingle("the whole negated expression is folded into one wrapper").Subject;
        wrapper.Negated.Should().BeFalse("the wrapper replaces the negation flag");
        var not = wrapper.Terms.Should().BeOfType<Not>().Subject;
        not.ExplicitBody.Should().BeFalse("the rewrite produces an implicit body");

        // The inner body carries the comparison and the count() it depends on, none of them negated: the count
        // binding is inside the wrapper rather than hoisted before a negated comparison as at V1.
        not.Body.Exprs.Should().NotBeEmpty();
        not.Body.Exprs.Should().OnlyContain(e => !e.Negated);
        not.Body.Exprs.Should().Contain(e => IsCall(e, "gt"));
        not.Body.Exprs.Should().Contain(e => IsCall(e, "count"));
        this.output.WriteLine($"v2.{module}.{rule}.wrapper_inner_expr_count={not.Body.Exprs.Count}");
    }

    [Then(@"^the ""([^""]+)"" body of module ""([^""]+)"" has no not wrapper and keeps exactly (\d+) negated expressions?$")]
    public void ThenBodyIsNotWrapped(string rule, string module, int negated)
    {
        var body = this.Body(module, rule);
        var all = AllExprs(this.Result.Modules[module]);
        all.Should().NotContain(e => e.Terms is Not);
        body.Exprs.Count(e => e.Negated).Should().Be(negated);
        body.Exprs.Single(e => e.Negated).Should().Match<Expr>(e => IsCall(e, "gt"), "V1 negates only the comparison");
        body.Exprs.Should().Contain(e => !e.Negated && IsCall(e, "count"), "V1 hoists count() before the negated comparison");
    }

    // ---------------- no outward binding ----------------
    // "none" means the rule compiles cleanly: a binding used only inside its own explicit body is safe.
    [Then(@"^the v2 semantics outcome is ""([^""]+)"" with message ""([^""]*)"" at ""([^""]+)"" row (\d+)$")]
    public void ThenOutcome(string code, string message, string file, int row)
    {
        this.modules[file].RegoVersion.Should().Be(RegoVersion.V2);
        if (code == "none")
        {
            this.Result.Errors.Should().BeEmpty();
            this.Result.Success.Should().BeTrue();
            return;
        }

        var error = this.Result.Errors.Should().ContainSingle().Subject;
        error.Code.Should().Be(code);
        error.Message.Should().Be(message);
        error.Location.Should().NotBeNull();
        error.Location!.File.Should().Be(file);
        error.Location.Row.Should().Be(row);
        this.Result.Success.Should().BeFalse();
    }

    // ---------------- v2 corpus cases ----------------
    [Given(@"^every discovered ""import rego\.v2"" corpus case asserting a compile error$")]
    public void GivenV2CompileErrorCases()
    {
        ConformanceCorpus.Cases.Should().NotBeEmpty("the vendored OPA 1.23.0 corpus is embedded");
        var v2Files = ConformanceSummary.DiscoverV2Files(ConformanceCorpus.Cases).ToHashSet(StringComparer.Ordinal);
        v2Files.Should().NotBeEmpty("the embedded corpus has modules importing rego.v2");
        this.v2Cases = ConformanceCorpus.Cases.Where(c => v2Files.Contains(c.File)).ToList();
        this.v2Cases.Should().NotBeEmpty();
        this.v2ErrorCases = this.v2Cases
            .Where(c => c.WantErrorCode is { } code && CompileConformanceTests.CompileTimeCodes.Contains(code))
            .ToList();
        this.output.WriteLine(
            $"conformance.v2_file_count={v2Files.Count} conformance.v2_case_count={this.v2Cases.Count} " +
            $"conformance.v2_compile_error_case_count={this.v2ErrorCases.Count}");
        this.v2ErrorCases.Should().HaveCount(
            ExpectedV2CompileErrorCaseCount,
            "the v2 compile-error case count is pinned for OPA 1.23.0; update ExpectedV2CompileErrorCaseCount when the corpus changes. Cases: {0}",
            string.Join(", ", this.v2ErrorCases.Select(c => $"{c.Id}={c.WantErrorCode}")));
    }

    [When(@"^each v2 case is compiled through the default CompilerPipeline$")]
    public void WhenEachV2CaseIsCompiled()
    {
        this.classified = this.v2ErrorCases.Select(c =>
        {
            var (outcome, failure) = Classify(c);
            return (c, outcome, failure);
        }).ToList();
    }

    [Then(@"^each v2 case matches want_error_code and want_error and none is excluded$")]
    public void ThenEachV2CaseMatches()
    {
        // Stricter than the A4 gate: no exclusions, no unsupported_builtin, and a case with want_error must match its text.
        this.classified
            .Where(x => x.Outcome is not ("error_text_pass" or "code_pass") || (x.Case.WantError is not null && x.Outcome != "error_text_pass"))
            .Select(x => $"{x.Case.Id}: {x.Outcome} {x.Failure}")
            .Should().BeEmpty();
        this.output.WriteLine(
            $"conformance.v2_error_text_pass_count={this.classified.Count(x => x.Outcome == "error_text_pass")} " +
            $"conformance.v2_code_pass_count={this.classified.Count(x => x.Outcome == "code_pass")}");
    }

    [Then(@"^every corpus module importing rego\.v2 is compiled at Rego version V2$")]
    public void ThenV2ModulesAreV2()
    {
        var v2Modules = this.v2Cases.SelectMany(c => c.Modules).Where(m => m.Contains("import rego.v2", StringComparison.Ordinal)).ToList();
        v2Modules.Should().NotBeEmpty();
        v2Modules.Select(m => Lower("v2.rego", m, requireClean: false).RegoVersion).Should().OnlyContain(v => v == RegoVersion.V2);
    }

    [Then(@"^every other v2 corpus case compiles without a compile error$")]
    public void ThenOtherV2CasesCompile()
    {
        var others = this.v2Cases.Except(this.v2ErrorCases)
            .Where(c => c.Modules.Count > 0 && c.WantErrorCode != DiagnosticCodes.ParseError && !ConformanceCorpus.Exclusions.ContainsKey(c.Id))
            .ToList();
        others.Should().NotBeEmpty("the v2 corpus files carry cases that expect no compile error");
        others.Select(c => (Case: c, Result: CompileCase(c)))
            .Where(x => !x.Result.Success)
            .Select(x => $"{x.Case.Id}: {x.Result.Errors[0].Code} {x.Result.Errors[0].Message}")
            .Should().BeEmpty();
        this.output.WriteLine($"conformance.v2_clean_compile_count={others.Count}");
    }

    [Then(@"^the v2 classifier is not vacuous on these control cases$")]
    public void ThenV2ClassifierControls(DataTable table)
    {
        foreach (var row in table.Rows)
        {
            var wantError = string.IsNullOrEmpty(row["want_error"]) ? null : row["want_error"];
            var control = new ConformanceCase
            {
                File = "v2/control.yaml",
                Index = 0,
                Id = "v2/control.yaml#control",
                Note = "control",
                Query = "data.x.p = x",
                Modules = [row["module"].Replace("\\n", "\n", StringComparison.Ordinal)],
                WantErrorCode = row["want_error_code"],
                WantError = wantError,
            };

            Lower("test-0.rego", control.Modules[0], requireClean: true).RegoVersion.Should().Be(RegoVersion.V2);
            var (outcome, failure) = Classify(control);
            this.output.WriteLine($"control {row["want_error_code"]} '{wantError}' -> {outcome} {failure}");
            outcome.Should().Be(row["outcome"], $"control case {row["module"]} / {row["want_error_code"]} / '{wantError}'");
            (failure is null).Should().Be(outcome != "fail");
        }
    }

    // ---------------- helpers ----------------
    // Mirrors OpaNet.Conformance.CompileConformanceTests.Classify: excluded/skipped cases are not compiled; a case whose
    // only errors are undefined namespaced functions is unsupported_builtin; otherwise the first error must carry the
    // wanted code and want_error (when given) must occur in OPA's error text.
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

        var compiled = CompileCase(testCase);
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

    // Upstream's case runner names the modules test-<i>.rego and parses them at the v1 baseline.
    private static CompileResult CompileCase(ConformanceCase testCase)
    {
        var caseModules = new Dictionary<string, Module>(StringComparer.Ordinal);
        for (var i = 0; i < testCase.Modules.Count; i++)
        {
            var name = $"test-{i}.rego";
            caseModules[name] = Lower(name, testCase.Modules[i], requireClean: false);
        }

        return Pipeline.Compile(caseModules);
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

    private static bool IsCall(Expr expr, string op) =>
        expr.Terms is CallTerms { Terms: [{ Value: Ref { Terms: [{ Value: Var v }, ..] } }, ..] } && v.Name == op;

    // Every expression of every rule body, including bodies nested in not wrappers and and/or operands.
    private static List<Expr> AllExprs(Module module)
    {
        var exprs = new List<Expr>();
        void Walk(Body body)
        {
            foreach (var e in body.Exprs)
            {
                exprs.Add(e);
                switch (e.Terms)
                {
                    case Not n:
                        Walk(n.Body);
                        break;
                    case LogicalAnd a:
                        Walk(a.Lhs);
                        Walk(a.Rhs);
                        break;
                    case LogicalOr o:
                        Walk(o.Lhs);
                        Walk(o.Rhs);
                        break;
                }
            }
        }

        foreach (var rule in module.Rules)
        {
            Walk(rule.Body);
        }

        return exprs;
    }

    private Body Body(string module, string rule) =>
        this.Result.Modules[module].Rules.Single(r => r.Head.Name == rule).Body;

    private void AddModule(string name, string source)
    {
        this.modules[name] = Lower(name, source, requireClean: true);
    }

    private void Log(CompileResult compiled)
    {
        foreach (var e in compiled.Errors)
        {
            this.output.WriteLine($"error {e.Code} {e.Location?.File}:{e.Location?.Row} {e.Message}");
        }

        this.output.WriteLine($"executed.count={compiled.ExecutedStages.Count} executed.last={compiled.ExecutedStages.LastOrDefault()}");
    }
}
