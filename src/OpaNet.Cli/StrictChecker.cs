// -----------------------------------------------------------------------
// <copyright file="StrictChecker.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Cli;

using OpaNet.Rego.Ast;
using OpaNet.Rego.Syntax;

/// <summary>
/// The import checks of OPA strict mode for <c>opanet check --strict</c> (upstream compile.go
/// <c>checkImports</c> / <c>checkDuplicateImports</c>): an import may not shadow an earlier one and must be used.
/// </summary>
internal static class StrictChecker
{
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

        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in module.Rules)
        {
            VisitRule(rule, used);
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
            else if (!used.Contains(name))
            {
                errors.Add(Diagnostic.Error(DiagnosticCodes.CompileError, $"import {Format(reference)} unused", import.Location));
            }
        }

        return errors;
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

    private static void VisitRule(Rule rule, HashSet<string> used)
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

    private static void VisitBody(Body body, HashSet<string> used)
    {
        foreach (var expr in body.Exprs)
        {
            VisitExpr(expr, used);
        }
    }

    private static void VisitExpr(Expr expr, HashSet<string> used)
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

    private static void VisitTerms(IEnumerable<Term?> terms, HashSet<string> used)
    {
        foreach (var term in terms)
        {
            VisitTerm(term, used);
        }
    }

    private static void VisitTerm(Term? term, HashSet<string> used)
    {
        switch (term?.Value)
        {
            case Var v:
                used.Add(v.Name);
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
