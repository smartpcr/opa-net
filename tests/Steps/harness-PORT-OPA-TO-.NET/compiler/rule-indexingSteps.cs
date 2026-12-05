// -----------------------------------------------------------------------
// <copyright file="rule-indexingSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.compiler;

using FluentAssertions;
using OpaNet.Rego;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Indexing;
using OpaNet.Rego.Compiler.Pipeline;
using OpaNet.Rego.Syntax;
using Reqnroll;

/// <summary>
/// Step definitions for <c>rule-indexing.feature</c> (Stage 3.5). One module is parsed at the V1 baseline and compiled
/// through <see cref="CompilerPipeline.CreateDefault"/> on the pinned OPA 1.23.0 profile; the <see cref="IRuleIndex"/>
/// that <c>BuildRuleIndices</c> attached to the ruleset is then queried with an in-memory input.
/// </summary>
[Binding]
public sealed class RuleIndexingSteps
{
    private const string ModuleName = "m.rego";

    private readonly IReqnrollOutputHelper output;

    private string? source;
    private CompileResult? result;
    private Ref? path;
    private IRuleIndex? index;
    private IndexResult? lookup;

    public RuleIndexingSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    private static CompilerPipeline Pipeline => CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0);

    private CompileResult Result => this.result ?? throw new InvalidOperationException("The module was not compiled.");

    private IRuleIndex Index => this.index ?? throw new InvalidOperationException("The index was not queried.");

    private IndexResult Lookup => this.lookup ?? throw new InvalidOperationException("The index was not queried.");

    // ---------------- module setup and compilation ----------------
    [Given(@"^(\d+) rules ""allow if input\.method == <M_i>"" in package ""([^""]+)"" with distinct methods, rule (\d+) using ""([^""]+)""$")]
    public void GivenDistinctMethodRules(int count, string package, int matching, string method)
    {
        matching.Should().BeInRange(0, count - 1);
        var methods = Enumerable.Range(0, count).Select(i => i == matching ? method : $"M{i}").ToList();
        methods.Should().OnlyHaveUniqueItems("every rule must use a distinct method");
        this.source = $"package {package}\n" + string.Concat(methods.Select(m => $"allow if input.method == \"{m}\"\n"));
    }

    [Given(@"^a V2 module in package ""([^""]+)"" with the rules:$")]
    public void GivenV2Module(string package, DataTable rules)
    {
        rules.Rows.Should().NotBeEmpty();
        this.source = $"package {package}\nimport rego.v2\n" + string.Concat(rules.Rows.Select(r => r["rule"] + "\n"));
    }

    [When(@"^the rule-indexing module is compiled$")]
    public void WhenCompiled()
    {
        var text = this.source ?? throw new InvalidOperationException("No module was given.");
        var (module, diagnostics) = AstLowerer.Lower(Parser.Instance.Parse(SourceText.From(text, ModuleName), new ParserOptions(RegoVersion.V1)));
        diagnostics.Should().BeEmpty("the module must parse cleanly");
        module.Should().NotBeNull();

        this.result = Pipeline.Compile(new Dictionary<string, Module>(StringComparer.Ordinal) { [ModuleName] = module! });
        foreach (var e in this.result.Errors)
        {
            this.output.WriteLine($"error {e.Code} {e.Location?.File}:{e.Location?.Row} {e.Message}");
        }

        this.output.WriteLine($"executed.count={this.result.ExecutedStages.Count} hasRuleIndices={this.result.HasRuleIndices}");
    }

    [When(@"^the index of ""([^""]+)"" is queried with input\.method = ""([^""]*)""$")]
    public void WhenQueried(string dataPath, string method)
    {
        this.path = ParsePath(dataPath);
        this.index = this.Result.RuleIndex(this.path);
        this.index.Should().NotBeNull($"BuildRuleIndices must attach an index at {dataPath}");
        this.lookup = this.Index.Lookup(Input(method));
        this.output.WriteLine($"lookup({method}).count={this.lookup.Rules.Count} earlyExit={this.lookup.EarlyExit}");
    }

    // ---------------- assertions ----------------
    [Then(@"^the rule-indexing compilation raises no error and ran stage ""([^""]+)""$")]
    public void ThenNoErrorAndStageRan(string stage)
    {
        this.Result.Errors.Should().BeEmpty();
        this.Result.Success.Should().BeTrue();
        stage.Should().Be(StageNames.BuildRuleIndices);
        this.Result.ExecutedStages.Should().Contain(stage);
        this.Result.HasRuleIndices.Should().BeTrue();
    }

    [Then(@"^the rule-indexing module has Rego version ""(V\d)""$")]
    public void ThenRegoVersion(string version)
    {
        this.Result.Modules[ModuleName].RegoVersion.Should().Be(Enum.Parse<RegoVersion>(version));
    }

    [Then(@"^the ruleset ""([^""]+)"" holds (\d+) rules and the index returns all of them when indexing is bypassed$")]
    public void ThenRulesetSize(string dataPath, int count)
    {
        this.Rules(ParsePath(dataPath)).Should().HaveCount(count);
        this.Index.AllRules(null).Rules.Should().HaveCount(count);
    }

    [Then(@"^exactly (\d+) candidates? (?:is|are) returned and it is rule (\d+)$")]
    public void ThenSingleCandidate(int count, int rule)
    {
        count.Should().Be(1, "this step names exactly one rule");
        this.Lookup.Rules.Should().ContainSingle().Which.Should().BeSameAs(this.RuleAt(rule));
        this.Lookup.Else.Should().BeEmpty();
    }

    [Then(@"^the candidate body compares input\.method with ""([^""]+)""$")]
    public void ThenCandidateCompares(string method)
    {
        var candidate = this.Lookup.Rules.Should().ContainSingle().Subject;
        candidate.Body.Exprs.Any(e => ComparesWith(e, method)).Should().BeTrue(
            $"the returned rule is the one written with input.method == \"{method}\"");
    }

    [Then(@"^querying the index with input\.method = ""([^""]*)"" returns only rule (\d+)$")]
    public void ThenQueryReturnsOnly(string method, int rule)
    {
        this.Index.Lookup(Input(method)).Rules.Should().ContainSingle().Which.Should().BeSameAs(this.RuleAt(rule));
    }

    [Then(@"^querying the index with input\.method = ""([^""]*)"" returns no candidate$")]
    public void ThenQueryReturnsNone(string method)
    {
        this.Index.Lookup(Input(method)).Rules.Should().BeEmpty();
    }

    // ---------------- helpers ----------------
    private static Ref ParsePath(string dataPath)
    {
        var segments = dataPath.Split('.');
        segments[0].Should().Be("data");
        return new([new Term(new Var("data")), .. segments.Skip(1).Select(s => new Term(new StringValue(s)))]);
    }

    private static bool ComparesWith(Expr expr, string method) =>
        expr.Terms is CallTerms call && call.Terms.Skip(1).Any(t => t.Value is StringValue s && s.Value == method);

    private static InputResolver Input(string method) =>
        new(new ObjectValue([new ObjectItem(new Term(new StringValue("method")), new Term(new StringValue(method)))]));

    private List<Rule> Rules(Ref rulesetPath) =>
        this.Result.RuleTree!.Find(rulesetPath.Terms)!.Values.Where(r => !r.Default).ToList();

    private Rule RuleAt(int ordinal)
    {
        var rules = this.Rules(this.path ?? throw new InvalidOperationException("The index was not queried."));
        ordinal.Should().BeInRange(0, rules.Count - 1);
        return rules[ordinal];
    }

    /// <summary>Resolves <c>input.*</c> refs against an input object; anything else is undefined.</summary>
    private sealed class InputResolver(ObjectValue input) : IValueResolver
    {
        public bool TryResolve(Ref reference, out AstValue? value)
        {
            AstValue? current = reference.Terms[0].Value is Var { Name: "input" } ? input : null;
            foreach (var term in reference.Terms.Skip(1))
            {
                current = current is ObjectValue o
                    ? o.Items.FirstOrDefault(i => SameKey(i.Key.Value, term.Value))?.Value.Value
                    : null;
            }

            value = current;
            return true;
        }

        // The steps only build string-keyed inputs and query string-segment refs.
        private static bool SameKey(AstValue key, AstValue segment) =>
            key is StringValue k && segment is StringValue s && k.Value == s.Value;
    }
}
