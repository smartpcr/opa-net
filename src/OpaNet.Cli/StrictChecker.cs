// -----------------------------------------------------------------------
// <copyright file="StrictChecker.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Cli;

using System.Globalization;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Syntax;

/// <summary>
/// The checks of OPA strict mode for <c>opanet check --strict</c> (upstream compile.go): an import may not shadow an
/// earlier one and must be used (<c>checkImports</c> / <c>checkDuplicateImports</c>), a variable assigned with
/// <c>:=</c> must be used (<c>checkUnusedAssignedVars</c>) and a function argument must be used
/// (<c>checkUnusedFunctionArgVars</c>).
/// </summary>
internal static class StrictChecker
{
    private const string UnusedArgument = "unused argument {0}. (hint: use _ (wildcard variable) instead)";

    /// <summary>Returns the strict-mode errors of one module.</summary>
    /// <param name="path">The module's file name.</param>
    /// <param name="text">The module source.</param>
    /// <param name="version">The baseline Rego version.</param>
    /// <returns>The errors; empty when the module does not parse (the compiler reports that).</returns>
    public static IEnumerable<Diagnostic> Check(string path, string text, RegoVersion version)
    {
        var (module, _) = AstLowerer.Lower(Parser.Instance.Parse(SourceText.From(text, path), new ParserOptions(version)));
        if (module is null)
        {
            return [];
        }

        var used = new Dictionary<string, int>(StringComparer.Ordinal);
        var ruleErrors = new List<Diagnostic>();
        foreach (var rule in module.Rules)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            VisitRule(rule, counts);
            foreach (var (name, count) in counts)
            {
                used[name] = used.GetValueOrDefault(name) + count;
            }

            ruleErrors.AddRange(CheckRule(rule, counts));
        }

        var errors = new List<Diagnostic>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var import in module.Imports)
        {
            if (import.Path.Value is not Ref { Terms: [{ Value: Var { Name: "data" or "input" } }, _, ..] } reference
                || NameOf(import, reference) is not { } name)
            {
                continue;
            }

            if (!seen.Add(name))
            {
                errors.Add(Diagnostic.Error(DiagnosticCodes.CompileError, $"import must not shadow import {name}", import.Location));
            }
            else if (!used.ContainsKey(name))
            {
                errors.Add(Diagnostic.Error(DiagnosticCodes.CompileError, $"import {Format(reference)} unused", import.Location));
            }
        }

        errors.AddRange(ruleErrors);
        return errors;
    }

    // A variable is unused when every occurrence of its name in the rule (and its else chain) is a declaration.
    private static IEnumerable<Diagnostic> CheckRule(Rule rule, Dictionary<string, int> counts)
    {
        var args = new List<Term>();
        foreach (var arg in rule.Head.Args)
        {
            CollectPatternVars(arg, args);
        }

        foreach (var group in args.GroupBy(t => ((Var)t.Value).Name, StringComparer.Ordinal))
        {
            if (counts.GetValueOrDefault(group.Key) == group.Count())
            {
                yield return Diagnostic.Error(DiagnosticCodes.CompileError, string.Format(CultureInfo.InvariantCulture, UnusedArgument, group.Key), group.First().Location);
            }
        }

        var assigned = new List<Term>();
        for (var current = rule; current is not null; current = current.Else)
        {
            CollectAssigned(current.Body, assigned);
        }

        foreach (var group in assigned.GroupBy(t => ((Var)t.Value).Name, StringComparer.Ordinal))
        {
            if (counts.GetValueOrDefault(group.Key) == group.Count())
            {
                yield return Diagnostic.Error(DiagnosticCodes.CompileError, $"assigned var {group.Key} unused", group.First().Location);
            }
        }
    }

    private static void CollectPatternVars(Term? term, List<Term> vars)
    {
        switch (term?.Value)
        {
            case Var v when !v.IsWildcard && v.Name != "_":
                vars.Add(term);
                break;
            case ArrayValue a:
                a.Elements.ToList().ForEach(e => CollectPatternVars(e, vars));
                break;
            case ObjectValue o:
                o.Items.ToList().ForEach(i => CollectPatternVars(i.Value, vars));
                break;
        }
    }

    private static void CollectAssigned(Body body, List<Term> assigned)
    {
        foreach (var expr in body.Exprs)
        {
            switch (expr.Terms)
            {
                case CallTerms { Terms: [{ Value: Ref { Terms: [{ Value: Var { Name: "assign" } }] } }, var lhs, var rhs] }:
                    CollectPatternVars(lhs, assigned);
                    CollectNested(rhs, assigned);
                    break;
                case CallTerms call:
                    call.Terms.ToList().ForEach(t => CollectNested(t, assigned));
                    break;
                case Term term:
                    CollectNested(term, assigned);
                    break;
                case Every every:
                    CollectAssigned(every.Body, assigned);
                    break;
                case Not not:
                    CollectAssigned(not.Body, assigned);
                    break;
                case LogicalAnd and:
                    CollectAssigned(and.Lhs, assigned);
                    CollectAssigned(and.Rhs, assigned);
                    break;
                case LogicalOr or:
                    CollectAssigned(or.Lhs, assigned);
                    CollectAssigned(or.Rhs, assigned);
                    break;
            }
        }
    }

    // Assignments inside comprehension bodies.
    private static void CollectNested(Term? term, List<Term> assigned)
    {
        switch (term?.Value)
        {
            case ArrayComprehension ac:
                CollectAssigned(ac.Body, assigned);
                break;
            case SetComprehension sc:
                CollectAssigned(sc.Body, assigned);
                break;
            case ObjectComprehension oc:
                CollectAssigned(oc.Body, assigned);
                break;
            case Call c:
                c.Terms.ToList().ForEach(t => CollectNested(t, assigned));
                break;
            case ArrayValue a:
                a.Elements.ToList().ForEach(t => CollectNested(t, assigned));
                break;
            case SetValue s:
                s.Elements.ToList().ForEach(t => CollectNested(t, assigned));
                break;
            case ObjectValue o:
                o.Items.ToList().ForEach(i => CollectNested(i.Value, assigned));
                break;
        }
    }

    private static string? NameOf(Import import, Ref reference) =>
        !string.IsNullOrEmpty(import.Alias) ? import.Alias : reference.Terms[^1].Value switch
        {
            StringValue s => s.Value,
            Var v => v.Name,
            _ => null,
        };

    private static string Format(Ref reference) =>
        string.Concat(reference.Terms.Select((t, i) => (i, t.Value) switch
        {
            (0, var head) => head.ToString(),
            (_, StringValue s) => "." + s.Value,
            (_, var other) => "[" + other + "]",
        }));

    private static void VisitRule(Rule rule, Dictionary<string, int> used)
    {
        VisitTerm(new Term(rule.Head.Reference), used);
        VisitTerms(rule.Head.Args, used);
        VisitTerms([rule.Head.Key, rule.Head.Value], used);

        VisitBody(rule.Body, used);
        if (rule.Else is not null)
        {
            VisitRule(rule.Else, used);
        }
    }

    private static void VisitBody(Body body, Dictionary<string, int> used)
    {
        foreach (var expr in body.Exprs)
        {
            VisitExpr(expr, used);
        }
    }

    private static void VisitExpr(Expr expr, Dictionary<string, int> used)
    {
        switch (expr.Terms)
        {
            case Term term:
                VisitTerm(term, used);
                break;
            case CallTerms call:
                VisitTerms(call.Terms, used);
                break;
            case SomeDecl some:
                VisitTerms(some.Symbols, used);
                break;
            case Every every:
                VisitTerms([every.Key, every.Value, every.Domain], used);
                VisitBody(every.Body, used);
                break;
            case Not not:
                VisitBody(not.Body, used);
                break;
            case LogicalAnd and:
                VisitBody(and.Lhs, used);
                VisitBody(and.Rhs, used);
                break;
            case LogicalOr or:
                VisitBody(or.Lhs, used);
                VisitBody(or.Rhs, used);
                break;
        }

        foreach (var with in expr.With)
        {
            VisitTerms([with.Target, with.Value], used);
        }
    }

    private static void VisitTerms(IEnumerable<Term?> terms, Dictionary<string, int> used)
    {
        foreach (var term in terms)
        {
            VisitTerm(term, used);
        }
    }

    private static void VisitTerm(Term? term, Dictionary<string, int> used)
    {
        switch (term?.Value)
        {
            case Var v:
                used[v.Name] = used.GetValueOrDefault(v.Name) + 1;
                break;
            case Ref r:
                VisitTerms(r.Terms, used);
                break;
            case Call c:
                VisitTerms(c.Terms, used);
                break;
            case ArrayValue a:
                VisitTerms(a.Elements, used);
                break;
            case SetValue s:
                VisitTerms(s.Elements, used);
                break;
            case ObjectValue o:
                VisitTerms(o.Items.SelectMany(i => new[] { i.Key, i.Value }), used);
                break;
            case ArrayComprehension ac:
                VisitTerm(ac.Term, used);
                VisitBody(ac.Body, used);
                break;
            case SetComprehension sc:
                VisitTerm(sc.Term, used);
                VisitBody(sc.Body, used);
                break;
            case ObjectComprehension oc:
                VisitTerms([oc.Key, oc.Value], used);
                VisitBody(oc.Body, used);
                break;
            case TemplateString ts:
                foreach (var part in ts.Parts)
                {
                    if (part is Expr e)
                    {
                        VisitExpr(e, used);
                    }
                    else
                    {
                        VisitTerm(part as Term, used);
                    }
                }

                break;
        }
    }
}
