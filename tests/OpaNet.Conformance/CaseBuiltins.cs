// -----------------------------------------------------------------------
// <copyright file="CaseBuiltins.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Conformance;

using OpaNet.Rego;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Pipeline;
using OpaNet.Rego.Syntax;

/// <summary>
/// Finds the OPA 1.23.0 builtins a corpus case references (architecture.md 2.3.1): the builtins its compiled modules
/// require, plus every builtin its modules and query call or name as a <c>with</c> mock, the query both as written and,
/// when it compiles, as rewritten (so compiler-generated calls such as <c>assign</c> or <c>internal.member_2</c> count).
/// Shared by the v2 coverage rule and the facade target's <c>unsupported_builtin</c> classification.
/// </summary>
public static class CaseBuiltins
{
    // Print statements kept, as OPA's case runner does, so print() is counted as the generated internal.print call.
    private static readonly CompilerPipeline Pipeline = CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0).WithPrintStatements(true);

    /// <summary>Gets the builtins referenced by <paramref name="cases"/>, in ordinal order.</summary>
    /// <param name="cases">The cases to scan.</param>
    /// <param name="requireQuery">Throw when a query does not parse, instead of skipping its calls.</param>
    /// <exception cref="InvalidOperationException"><paramref name="requireQuery"/> is set and a query does not parse.</exception>
    public static SortedSet<string> Referenced(IEnumerable<ConformanceCase> cases, bool requireQuery = false)
    {
        ArgumentNullException.ThrowIfNull(cases);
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
            if (query is null)
            {
                if (requireQuery)
                {
                    throw new InvalidOperationException($"the query of {testCase.Id} must parse so its calls are checked");
                }

                continue;
            }

            CollectCalls(query, catalog, names);
            if (result.Success && new QueryCompiler(result).Compile(query) is { Query: { } compiled })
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
