// -----------------------------------------------------------------------
// <copyright file="skeleton-builtinsSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.runtime_and_facade;

using FluentAssertions;
using NodaTime;
using NodaTime.Testing;
using OpaNet.Conformance;
using OpaNet.Rego;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Pipeline;
using OpaNet.Rego.Runtime;
using OpaNet.Rego.Syntax;
using Reqnroll;

/// <summary>
/// Step definitions for <c>skeleton-builtins.feature</c> (Stage 4.3). Expressions are compiled on
/// <see cref="Capabilities.Opa_1_23_0"/> and evaluated by an <see cref="Evaluator"/> over
/// <see cref="DefaultBuiltins.Registry"/> with an injected <see cref="FakeClock"/> and <see cref="SeededRandom"/>; the
/// supported profile and the v2 coverage scan use the embedded capabilities.json and corpus.
/// </summary>
[Binding]
public sealed class SkeletonBuiltinsSteps
{
    private static readonly BuiltinServices Services = new(new FakeClock(Instant.FromUtc(2026, 1, 1, 0, 0)), new SeededRandom(1));

    // Print statements kept, as OPA's case runner does, so print() counts as the generated internal.print call.
    private static readonly CompilerPipeline Pipeline = CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0).WithPrintStatements(true);

    private readonly IReqnrollOutputHelper output;

    private string? expression;
    private RegoValue? result;
    private BuiltinRegistry? registry;
    private Capabilities? supported;
    private IReadOnlyList<ConformanceCase>? v2Cases;
    private SortedSet<string>? referenced;

    public SkeletonBuiltinsSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    private BuiltinRegistry Registry => this.registry ?? throw new InvalidOperationException("No registry was given.");

    private Capabilities Supported => this.supported ?? throw new InvalidOperationException("CreateSupported did not run.");

    private SortedSet<string> Referenced => this.referenced ?? throw new InvalidOperationException("The coverage scan did not run.");

    // ---------------- evaluation ----------------
    [Given(@"^the skeleton-builtins expression:$")]
    public void GivenExpression(string text)
    {
        this.expression = text.Trim();
    }

    [When(@"^the skeleton-builtins expression is evaluated with the default registry$")]
    public void WhenEvaluated()
    {
        var text = this.expression ?? throw new InvalidOperationException("No expression was given.");
        var compiled = Pipeline.Compile(new Dictionary<string, Module>(StringComparer.Ordinal));
        compiled.Errors.Should().BeEmpty();

        var (wrapper, diagnostics) = AstLowerer.Lower(Parser.ParseText($"package __q\n\n__r if {{ x := {text} }}\n"));
        diagnostics.Should().BeEmpty("the expression must parse cleanly");
        var query = new QueryCompiler(compiled).Compile(wrapper!.Rules.Single().Body);
        query.Errors.Should().BeEmpty("the expression must compile cleanly");

        var set = new Evaluator(compiled, DefaultBuiltins.Registry, new InMemoryStore(), Services).Evaluate(query, null, null, CancellationToken.None);
        set.IsUndefined.Should().BeFalse("{0} must be defined", text);
        this.result = set.Results.Should().ContainSingle().Which.Bindings["x"];
        this.output.WriteLine($"{text} => {RegoJson.ToJsonString(this.result)}");
    }

    [Then(@"^the skeleton-builtins result is the string:$")]
    public void ThenResultIsString(string expected)
    {
        this.result.Should().BeOfType<RegoString>().Which.Should().Be(new RegoString(expected.Trim()));
    }

    [Then(@"^the skeleton-builtins result is the exact integer (\d+)$")]
    public void ThenResultIsExactInteger(string expected)
    {
        var number = this.result.Should().BeOfType<RegoNumber>().Subject;
        number.IsInteger.Should().BeTrue();
        number.ToString().Should().Be(expected, "the sum must not lose precision through a double");
        RegoJson.ToJsonString(number).Should().Be(expected);
        number.Should().Be(RegoNumber.Parse(expected));
    }

    // ---------------- supported profile ----------------
    [Given(@"^the default skeleton-builtins registry$")]
    public void GivenDefaultRegistry()
    {
        this.registry = DefaultBuiltins.Registry;
        this.registry.Names.Should().NotBeEmpty();
    }

    [When(@"^Capabilities\.CreateSupported is computed from the registry names$")]
    public void WhenCreateSupported()
    {
        this.supported = Capabilities.CreateSupported(this.Registry.Names);
    }

    [Then(@"^the supported profile contains every skeleton builtin of architecture\.md 2\.3\.1:$")]
    public void ThenSupportedContainsSkeleton(DataTable table)
    {
        var skeleton = table.Rows
            .SelectMany(row => row["builtins"].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .ToList();
        skeleton.Should().HaveCount(68).And.OnlyHaveUniqueItems();

        skeleton.Where(name => !this.Registry.Contains(name)).Should().BeEmpty("every skeleton builtin must be registered");
        skeleton.Where(name => !this.Supported.ContainsBuiltin(name)).Should().BeEmpty("every skeleton builtin must be advertised");
    }

    [Then(@"^the supported profile does not contain ""([^""]+)""$")]
    public void ThenSupportedExcludes(string name)
    {
        Capabilities.Opa_1_23_0.ContainsBuiltin(name).Should().BeTrue("{0} is an OPA 1.23.0 builtin, so its absence is meaningful", name);
        this.Registry.Contains(name).Should().BeFalse();
        this.Supported.ContainsBuiltin(name).Should().BeFalse();
    }

    [Then(@"^the supported profile advertises only builtins the registry implements$")]
    public void ThenSupportedIsIntersection()
    {
        this.Supported.Builtins.Select(b => b.Name).Where(n => !this.Registry.Contains(n)).Should().BeEmpty();
        this.Registry.Names.Where(n => Capabilities.Opa_1_23_0.ContainsBuiltin(n)).Where(n => !this.Supported.ContainsBuiltin(n))
            .Should().BeEmpty("Supported is Opa_1_23_0 INTERSECT registry.Names");
    }

    [Then(@"^the registry validates against the supported profile without error$")]
    public void ThenRegistryValidates()
    {
        this.Registry.Invoking(r => r.ValidateAgainst(this.Supported)).Should().NotThrow();
    }

    // ---------------- v2 builtin coverage ----------------
    [Given(@"^the discovered rego\.v2 files of the embedded corpus$")]
    public void GivenV2Files()
    {
        var files = ConformanceSummary.DiscoverV2Files(ConformanceCorpus.Cases).ToHashSet(StringComparer.Ordinal);
        files.Should().NotBeEmpty("the embedded corpus has modules importing rego.v2");
        this.v2Cases = ConformanceCorpus.Cases.Where(c => files.Contains(c.File)).ToList();
        this.v2Cases.Should().NotBeEmpty();
        this.output.WriteLine($"v2 files={files.Count} cases={this.v2Cases.Count}");
    }

    [When(@"^the skeleton-builtins coverage scan collects every builtin their modules and queries call$")]
    public void WhenScanV2()
    {
        var cases = this.v2Cases ?? throw new InvalidOperationException("No v2 cases were discovered.");
        var scan = V2BuiltinScanner.Scan(cases, Pipeline);
        this.referenced = scan.Names;
        this.output.WriteLine($"v2 modules skipped (expected parse errors)={scan.SkippedModules}");
        this.output.WriteLine($"v2 builtins: {string.Join(", ", this.referenced)}");
    }

    [Then(@"^the scan references at least ""([^""]+)"" and ""([^""]+)""$")]
    public void ThenScanReferences(string a, string b)
    {
        this.Referenced.Should().Contain([a, b], "v2 modules use operators and compiler-generated builtins, so the scan is not vacuous");
    }

    [Then(@"^every referenced builtin has a registered implementation in the default registry$")]
    public void ThenEveryReferencedRegistered()
    {
        this.Referenced.Where(n => !DefaultBuiltins.Registry.Contains(n)).Should().BeEmpty();
    }

    [Then(@"^the same scan flags ""([^""]+)"" as unregistered when a query calls it$")]
    public void ThenScanFlags(string name)
    {
        var synthetic = new ConformanceCase
        {
            File = "synthetic.yaml",
            Index = 0,
            Id = "synthetic.yaml#unregistered",
            Note = "unregistered",
            Query = $"x := {name}(\"a\")",
            Modules = ["package p\n\nq := 1\n"],
        };

        V2BuiltinScanner.ReferencedBuiltins([synthetic], Pipeline).Where(n => !DefaultBuiltins.Registry.Contains(n)).Should().Equal(name);
    }
}

/// <summary>
/// The v2 coverage scan: the builtins each case's compiled modules require, plus every builtin its modules and query
/// call or name as a <c>with</c> mock: the query as written and, when it compiles, as rewritten (compiler-generated
/// calls included). Every module must parse unless the case expects <see cref="DiagnosticCodes.ParseError"/>, so a
/// parser regression cannot silently drop a module's calls from the scan.
/// </summary>
file static class V2BuiltinScanner
{
    public static SortedSet<string> ReferencedBuiltins(IEnumerable<ConformanceCase> cases, CompilerPipeline pipeline) =>
        Scan(cases, pipeline).Names;

    public static (SortedSet<string> Names, int SkippedModules) Scan(IEnumerable<ConformanceCase> cases, CompilerPipeline pipeline)
    {
        var catalog = Capabilities.Opa_1_23_0.Catalog;
        var names = new SortedSet<string>(StringComparer.Ordinal);
        var skipped = 0;
        foreach (var testCase in cases)
        {
            var modules = new Dictionary<string, Module>(StringComparer.Ordinal);
            for (var i = 0; i < testCase.Modules.Count; i++)
            {
                var name = $"test-{i}.rego";
                var (module, diagnostics) = Parse(testCase.Modules[i], name);
                var errors = diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
                if (module is null || errors.Count > 0)
                {
                    testCase.WantErrorCode.Should().Be(
                        DiagnosticCodes.ParseError,
                        "module {0} of {1} must parse so its calls are checked: {2}",
                        name,
                        testCase.Id,
                        string.Join("; ", errors));
                    skipped++;
                    continue;
                }

                modules[name] = module;
                CollectCalls(module, catalog, names);
            }

            var compiled = pipeline.Compile(modules);
            names.UnionWith(compiled.RequiredCapabilities?.Builtins ?? []);

            var query = Parse($"package __v2q\n\n__r if {{\n{testCase.Query}\n}}\n", "query.rego").Module?.Rules.SingleOrDefault()?.Body;
            query.Should().NotBeNull("the query of {0} must parse so its calls are checked", testCase.Id);
            CollectCalls(query!, catalog, names);
            if (compiled.Success && new QueryCompiler(compiled).Compile(query!) is { Query: { } rewritten })
            {
                CollectCalls(rewritten, catalog, names);
            }
        }

        return (names, skipped);
    }

    private static (Module? Module, IReadOnlyList<Diagnostic> Diagnostics) Parse(string text, string name) =>
        AstLowerer.Lower(Parser.Instance.Parse(SourceText.From(text, name), new ParserOptions(RegoVersion.V1)));

    private static void CollectCalls(object node, BuiltinCatalog catalog, ISet<string> names)
    {
        if (node is Expr { FromAssignment: true })
        {
            names.Add("assign");
        }

        var call = node switch
        {
            CallTerms ct => ct.Terms,
            Call c => c.Terms,
            _ => null,
        };
        if (call is [{ Value: Ref op }, ..] && RefName(op) is { } called && catalog.Contains(called))
        {
            names.Add(called);
        }

        // A function mock names builtins without calling them: `with count as crypto.sha256` needs both.
        if (node is With with)
        {
            foreach (var term in new[] { with.Target, with.Value })
            {
                if (term.Value switch { Ref r => RefName(r), Var v => v.Name, _ => null } is { } replaced && catalog.Contains(replaced))
                {
                    names.Add(replaced);
                }
            }
        }

        IEnumerable<object?> children = node switch
        {
            Module m => m.Rules,
            Rule r => [r.Head, r.Body, r.Else],
            Head h => [.. h.Args, h.Key, h.Value],
            Body b => b.Exprs,
            Expr e => [e.Terms, .. e.With],
            With w => [w.Target, w.Value],
            Term t => [t.Value],
            CallTerms ct => ct.Terms,
            Call c => c.Terms,
            Ref r => r.Terms,
            ArrayValue a => a.Elements,
            SetValue s => s.Elements,
            ObjectValue o => o.Items.SelectMany(item => new[] { item.Key, item.Value }),
            ArrayComprehension ac => [ac.Term, ac.Body],
            SetComprehension sc => [sc.Term, sc.Body],
            ObjectComprehension oc => [oc.Key, oc.Value, oc.Body],
            Every ev => [ev.Key, ev.Value, ev.Domain, ev.Body],
            SomeDecl sd => sd.Symbols,
            Not n => [n.Body],
            LogicalAnd la => [la.Lhs, la.Rhs],
            LogicalOr lo => [lo.Lhs, lo.Rhs],
            TemplateString ts => ts.Parts,
            _ => [],
        };
        foreach (var child in children)
        {
            if (child is not null)
            {
                CollectCalls(child, catalog, names);
            }
        }
    }

    // A builtin operator ref is a var followed by string segments, e.g. internal.member_2.
    private static string? RefName(Ref op) =>
        op.Terms[0].Value is Var && op.Terms.Skip(1).All(t => t.Value is StringValue)
            ? string.Join('.', op.Terms.Select(t => t.Value is Var v ? v.Name : ((StringValue)t.Value).Value))
            : null;
}
