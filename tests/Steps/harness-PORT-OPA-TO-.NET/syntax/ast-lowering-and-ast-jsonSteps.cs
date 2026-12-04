// -----------------------------------------------------------------------
// <copyright file="ast-lowering-and-ast-jsonSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.syntax;

using System.Text.Json.Nodes;
using FluentAssertions;
using OpaNet.Conformance;
using OpaNet.Rego;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Syntax;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>ast-lowering-and-ast-json.feature</c> (Stage 2.3). Inputs are the embedded OPA 1.23.0
/// corpus, the committed <c>goldens/parse.tar.gz</c> (generated off-gate by <c>scripts/regen-goldens.ps1</c>) and
/// inline Rego text.
/// </summary>
// Scoped so steps shared in wording with formatter.feature ("the Rego module", the corpus Given) bind here unambiguously.
[Binding]
[Scope(Tag = "stage-ast-lowering-and-ast-json")]
public sealed class AstLoweringAndAstJsonSteps
{
    private readonly IReqnrollOutputHelper output;

    private GoldenSet? goldens;
    private Dictionary<string, string> modules = [];
    private int compared;
    private int rejected;
    private List<string> parityFailures = [];
    private List<string> rejectionFailures = [];

    private string? source;
    private Module? module;
    private IReadOnlyList<Diagnostic> diagnostics = [];

    public AstLoweringAndAstJsonSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    // ---------------- A2 AST equals OPA ----------------
    [Given(@"^the committed opa parse goldens are not stale$")]
    public void GivenTheParseGoldensAreNotStale()
    {
        this.goldens = GoldenSet.Load(typeof(AstLoweringAndAstJsonSteps).Assembly, "parse");
        this.goldens.AssertNotStale();
        this.goldens.Goldens.Should().HaveCountGreaterThan(2900, "parse.tar.gz carries a golden for every corpus module");
        this.output.WriteLine($"parse.golden_count={this.goldens.Goldens.Count}");
    }

    // Parse goldens are named <case file without .yaml>/<case index>/<module index>.json (or .error.txt when
    // `opa parse` rejects the module); modules are keyed here by that name without its extension.
    [Given(@"^every module of the embedded OPA 1\.23\.0 corpus keyed by its golden name$")]
    public void GivenEveryCorpusModule()
    {
        this.modules = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var c in ConformanceCorpus.Cases)
        {
            var stem = c.File.EndsWith(".yaml", StringComparison.Ordinal) ? c.File[..^".yaml".Length] : c.File;
            for (var m = 0; m < c.Modules.Count; m++)
            {
                this.modules[$"{stem}/{c.Index}/{m}"] = c.Modules[m];
            }
        }

        this.modules.Should().HaveCountGreaterThan(2900, "the OPA 1.23.0 corpus carries well over two thousand modules");
        this.output.WriteLine($"corpus.module_count={this.modules.Count}");
    }

    [When(@"^every corpus module is lowered and written with AstJsonWriter$")]
    public void WhenEveryCorpusModuleIsLoweredAndWritten()
    {
        var goldenFiles = this.goldens!.Goldens;
        this.compared = 0;
        this.rejected = 0;
        this.parityFailures = [];
        this.rejectionFailures = [];
        foreach (var (name, text) in this.modules.OrderBy(m => m.Key, StringComparer.Ordinal))
        {
            var (lowered, found) = AstLowerer.Lower(Parse(text, name + ".rego"));
            if (goldenFiles.ContainsKey(name + ".error.txt"))
            {
                this.rejected++;
                var clean = lowered is not null && !found.Any(d => d.Severity == DiagnosticSeverity.Error);
                if (clean && !Throws(() => AstJsonWriter.Write(lowered!)))
                {
                    this.rejectionFailures.Add($"{name}: opa parse rejects it but lowering and writing succeeded");
                }

                continue;
            }

            if (!goldenFiles.TryGetValue(name + ".json", out var golden))
            {
                this.parityFailures.Add($"{name}: no parse golden");
                continue;
            }

            this.compared++;
            if (lowered is null || found.Count > 0)
            {
                this.parityFailures.Add($"{name}: did not lower cleanly: {found.FirstOrDefault()?.Message ?? "no module"}");
                continue;
            }

            var expected = JsonNode.Parse(golden);
            var actual = JsonNode.Parse(AstJsonWriter.Write(lowered));
            if (!JsonNode.DeepEquals(expected, actual))
            {
                this.parityFailures.Add($"{name}: differs at {FirstDifference(expected, actual, "$")}");
            }
        }

        this.output.WriteLine($"parse.compared={this.compared} parse.rejected={this.rejected} parse.failures={this.parityFailures.Count}");
    }

    [Then(@"^every parse golden has a corpus module$")]
    public void ThenEveryParseGoldenHasACorpusModule()
    {
        this.goldens!.Goldens.Keys
            .Select(k => k.EndsWith(".json", StringComparison.Ordinal) ? k[..^".json".Length] : k.EndsWith(".error.txt", StringComparison.Ordinal) ? k[..^".error.txt".Length] : k)
            .Where(k => !this.modules.ContainsKey(k))
            .Should().BeEmpty();
    }

    // Guards against a vacuous pass: an empty golden set or an over-eager rejection path would compare nothing.
    [Then(@"^at least (\d+) corpus modules were compared against their opa parse golden$")]
    public void ThenAtLeastModulesWereCompared(int minimum)
    {
        this.compared.Should().BeGreaterThanOrEqualTo(minimum);
    }

    [Then(@"^the JSON of every corpus module is semantically equal to its committed opa parse golden$")]
    public void ThenEveryModuleEqualsItsGolden()
    {
        this.parityFailures.Take(50).ToList().ForEach(this.output.WriteLine);
        this.parityFailures.Should().BeEmpty($"all {this.compared} parse goldens must be semantically equal");
    }

    [Then(@"^every corpus module that opa parse rejects fails to lower or to write$")]
    public void ThenRejectedModulesFail()
    {
        this.rejected.Should().BeGreaterThan(0, "the corpus carries at least one module opa parse rejects");
        this.rejectionFailures.ForEach(this.output.WriteLine);
        this.rejectionFailures.Should().BeEmpty();
    }

    // ---------------- inline modules ----------------
    [Given(@"^the Rego module$")]
    public void GivenTheRegoModule(string docString)
    {
        // Outline cells cannot hold a newline, so "\n" in a cell stands for one; normalize to LF for CRLF checkouts.
        this.source = docString.Replace("\\n", "\n", StringComparison.Ordinal).ReplaceLineEndings("\n") + "\n";
    }

    [When(@"^the module is lowered$")]
    public void WhenTheModuleIsLowered()
    {
        (this.module, this.diagnostics) = AstLowerer.Lower(Parse(this.source!, "test.rego"));
        foreach (var d in this.diagnostics)
        {
            this.output.WriteLine($"{d.Severity} {d.Span}: {d.Message}");
        }
    }

    [Then(@"^a module is returned$")]
    public void ThenAModuleIsReturned()
    {
        this.module.Should().NotBeNull("the package is valid, so a rule error must not discard the module");
    }

    [Then(@"^the module contains exactly the rules ""(.*)""$")]
    public void ThenTheModuleContainsExactlyTheRules(string names)
    {
        this.module.Should().NotBeNull();
        this.module!.Rules.Select(r => r.Head.Name).Should().Equal(names.Split(',', StringSplitOptions.TrimEntries));
    }

    [Then(@"^exactly one error diagnostic is reported$")]
    public void ThenExactlyOneErrorDiagnostic()
    {
        this.diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Should().ContainSingle();
    }

    [Then(@"^the error diagnostic points into rule 2$")]
    public void ThenTheErrorPointsIntoRule2()
    {
        // Rule 2 spans from its "r2" up to the blank line before "r3"; located against the text, not the tree.
        var start = this.source!.IndexOf("\nr2", StringComparison.Ordinal) + 1;
        var end = this.source.IndexOf("\n\nr3", StringComparison.Ordinal);
        start.Should().BePositive();
        end.Should().BeGreaterThan(start);

        var error = this.diagnostics.Single(d => d.Severity == DiagnosticSeverity.Error);
        error.Span.Should().NotBeNull();
        error.Span!.Value.Start.Should().BeInRange(start, end, $"\"{error.Message}\" must point into rule 2 [{start}, {end}]");
        error.Location.Should().NotBeNull();
        error.Location!.Row.Should().Be(5, "rule 2 is on line 5");
    }

    [Then(@"^the error diagnostic message contains ""(.*)""$")]
    public void ThenTheErrorMessageContains(string text)
    {
        this.diagnostics.Single(d => d.Severity == DiagnosticSeverity.Error).Message.Should().Contain(text);
    }

    [Then(@"^no diagnostic is reported$")]
    public void ThenNoDiagnostic()
    {
        this.diagnostics.Should().BeEmpty();
    }

    [Then(@"^the rule ""(.*)"" has one annotation with scope ""(.*)""$")]
    public void ThenTheRuleHasOneAnnotation(string rule, string scope)
    {
        this.RuleNamed(rule).Annotations.Should().ContainSingle().Which.Scope.Should().Be(scope);
    }

    [Then(@"^the rule ""(.*)"" has no annotation$")]
    public void ThenTheRuleHasNoAnnotation(string rule)
    {
        this.RuleNamed(rule).Annotations.Should().BeEmpty();
        this.module!.Annotations.Should().BeEmpty();
    }

    [Then(@"^that annotation's Schemas contains the path ""(.*)"" bound to ""(.*)""$")]
    public void ThenSchemasBindPathToRef(string path, string schemaRef)
    {
        var annotation = this.module!.Rules.Single().Annotations.Single();
        var schema = annotation.Schemas.Should().ContainSingle().Subject;
        RefText(schema.Path).Should().Be(path);
        schema.Schema.Should().NotBeNull("the binding is a schema reference, not an inline definition");
        RefText(schema.Schema!).Should().Be(schemaRef);
        schema.Definition.Should().BeNull();

        // The written AST JSON carries the same binding as `opa parse --format json` does.
        var json = JsonNode.Parse(AstJsonWriter.Write(this.module))!;
        var written = json["rules"]![0]!["annotations"]![0]!["schemas"]![0]!;
        written["path"]!.AsArray().Select(t => t!["value"]!.GetValue<string>()).Should().Equal(path.Split('.'));
        written["schema"]!.AsArray().Select(t => t!["value"]!.GetValue<string>()).Should().Equal(schemaRef.Split('.'));
    }

    [Then(@"^the module's Annotations hold the same annotation$")]
    public void ThenTheModuleAnnotationsHoldIt()
    {
        this.module!.Annotations.Should().ContainSingle().Which.Should().BeSameAs(this.module.Rules.Single().Annotations.Single());
    }

    private Rule RuleNamed(string name)
    {
        this.module.Should().NotBeNull();
        return this.module!.Rules.Should().ContainSingle(r => r.Head.Name == name).Subject;
    }

    // Renders a ref of a leading var followed by string keys in dotted form, e.g. input or schema.user.
    private static string RefText(Ref reference) => string.Join(".", reference.Terms.Select(t => t.Value switch
    {
        Var v => v.Name,
        StringValue s => s.Value,
        var other => $"<{other.GetType().Name}>",
    }));

    private static SyntaxTree Parse(string text, string file) =>
        Parser.Instance.Parse(SourceText.From(text, file), new ParserOptions(RegoVersion.V1));

    private static bool Throws(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (Exception)
        {
            return true;
        }
    }

    private static string FirstDifference(JsonNode? expected, JsonNode? actual, string path)
    {
        switch (expected, actual)
        {
            case (JsonObject e, JsonObject a):
                foreach (var key in e.Select(p => p.Key).Union(a.Select(p => p.Key)))
                {
                    if (!JsonNode.DeepEquals(e[key], a[key]))
                    {
                        return FirstDifference(e[key], a[key], $"{path}.{key}");
                    }
                }

                break;
            case (JsonArray e, JsonArray a):
                for (var i = 0; i < Math.Max(e.Count, a.Count); i++)
                {
                    if (i >= e.Count || i >= a.Count || !JsonNode.DeepEquals(e[i], a[i]))
                    {
                        return i < e.Count && i < a.Count ? FirstDifference(e[i], a[i], $"{path}[{i}]") : $"{path} (length {e.Count} vs {a.Count})";
                    }
                }

                break;
        }

        return $"{path}: expected {Trim(expected)} got {Trim(actual)}";
    }

    private static string Trim(JsonNode? node)
    {
        var text = node?.ToJsonString() ?? "null";
        return text.Length > 160 ? text[..160] + "..." : text;
    }
}
