// -----------------------------------------------------------------------
// <copyright file="V2BuiltinCoverageTests.cs" company="Microsoft Corp.">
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
using OpaNet.Rego.Runtime;
using OpaNet.Rego.Syntax;

/// <summary>
/// Stage 4.3 / architecture.md 2.3.1 v2 coverage rule: every builtin a discovered <c>import rego.v2</c> corpus file
/// needs, including the ones the compiler generates (<c>assign</c>, <c>eq</c>, <c>internal.member_2</c>,
/// <c>internal.print</c>, <c>internal.template_string</c>, ...), has an implementation in the default registry.
/// </summary>
[TestClass]
public sealed class V2BuiltinCoverageTests
{
    // Print statements kept, as OPA's case runner does, so print() is counted as the generated internal.print call.
    private static readonly CompilerPipeline Pipeline = CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0).WithPrintStatements(true);

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void EveryBuiltinReferencedByV2Files_IsRegistered()
    {
        var v2Files = ConformanceSummary.DiscoverV2Files(ConformanceCorpus.Cases).ToHashSet(StringComparer.Ordinal);
        v2Files.Should().NotBeEmpty("the embedded corpus has modules importing rego.v2");
        var referenced = ReferencedBuiltins(ConformanceCorpus.Cases.Where(c => v2Files.Contains(c.File)));
        foreach (var name in referenced)
        {
            this.TestContext.WriteLine($"conformance.v2_builtin={name}");
        }

        // Not vacuous: v2 modules call operators and compiler-generated builtins.
        referenced.Should().Contain(["assign", "eq"]);
        Unregistered(referenced).Should().BeEmpty("every builtin a v2 corpus file references must have a registered implementation");
    }

    [TestMethod]
    public void BuiltinsCalledOnlyByTheQuery_AreChecked()
    {
        var testCase = new ConformanceCase
        {
            File = "synthetic.yaml",
            Index = 0,
            Id = "synthetic.yaml#query only",
            Note = "query only",
            Query = "x := upper(\"a\"); y := [z | z := crypto.sha256(x)]",
            Modules = ["package p\n\nq := 1\n"],
        };

        var referenced = ReferencedBuiltins([testCase]);

        referenced.Should().Contain(["upper", "crypto.sha256", "assign"]);
        Unregistered(referenced).Should().Equal("crypto.sha256");
    }

    [TestMethod]
    [DataRow("x := count(\"a\") with count as crypto.sha256", "package p\n\nq := 1\n")]
    [DataRow("data.p.q = x", "package p\n\nq := y if {\n\ty := count(\"a\") with count as crypto.sha256\n}\n")]
    public void BuiltinsUsedOnlyAsWithReplacements_AreChecked(string query, string module)
    {
        var testCase = new ConformanceCase
        {
            File = "synthetic.yaml",
            Index = 0,
            Id = "synthetic.yaml#with replacement",
            Note = "with replacement",
            Query = query,
            Modules = [module],
        };

        var referenced = ReferencedBuiltins([testCase]);

        referenced.Should().Contain(["count", "crypto.sha256"]);
        Unregistered(referenced).Should().Equal("crypto.sha256");
    }

    private static IEnumerable<string> Unregistered(IEnumerable<string> names) =>
        names.Where(n => !DefaultBuiltins.Registry.Contains(n));

    // The builtins each case's compiled modules require (CompileResult.RequiredCapabilities.Builtins), plus every
    // builtin its modules and query call or name as a `with` mock: the query as written and, when it compiles, as
    // rewritten (generated calls included).
    private static SortedSet<string> ReferencedBuiltins(IEnumerable<ConformanceCase> cases)
    {
        var catalog = Capabilities.Opa_1_23_0.Catalog;
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var testCase in cases)
        {
            var modules = new Dictionary<string, Module>(StringComparer.Ordinal);
            for (var i = 0; i < testCase.Modules.Count; i++)
            {
                var name = $"test-{i}.rego";
                if (Parse(testCase.Modules[i], name) is { } module)
                {
                    modules[name] = module;
                    CollectCalls(module, catalog, names);
                }
            }

            var result = Pipeline.Compile(modules);
            names.UnionWith(result.RequiredCapabilities?.Builtins ?? []);

            var query = Parse($"package __v2q\n\n__r if {{\n{testCase.Query}\n}}\n", "query.rego")?.Rules.SingleOrDefault()?.Body;
            query.Should().NotBeNull($"the query of {testCase.Id} must parse so its calls are checked");
            CollectCalls(query!, catalog, names);
            if (result.Success && new QueryCompiler(result).Compile(query!) is { Query: { } compiled })
            {
                CollectCalls(compiled, catalog, names);
            }
        }

        return names;
    }

    private static Module? Parse(string text, string name) =>
        AstLowerer.Lower(Parser.Instance.Parse(SourceText.From(text, name), new ParserOptions(RegoVersion.V1))).Item1;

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
        if (call is [{ Value: Ref op }, ..] && RefName(op) is { } name && catalog.Contains(name))
        {
            names.Add(name);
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