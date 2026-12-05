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
/// (<c>checkUnusedFunctionArgVars</c>). Variable use is resolved lexically: every body, comprehension, <c>every</c>,
/// <c>not</c> and <c>or</c> branch is a scope, and a name resolves to its innermost declaration.
/// </summary>
internal static class StrictChecker
{
    private const string UnusedArgument = "unused argument {0}. (hint: use _ (wildcard variable) instead)";

    private enum DeclarationKind
    {
        Assigned,
        Argument,
        Other,
    }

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

        var walker = new ScopeWalker();
        foreach (var rule in module.Rules)
        {
            walker.Rule(rule);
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
            else if (!walker.FreeNames.Contains(name))
            {
                errors.Add(Diagnostic.Error(DiagnosticCodes.CompileError, $"import {Format(reference)} unused", import.Location));
            }
        }

        errors.AddRange(walker.UnusedDeclarations());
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

    private static bool IsAssign(CallTerms call) =>
        call.Terms is [{ Value: Ref { Terms: [{ Value: Var { Name: "assign" } }] } }, _, _];

    private sealed class Declaration(Term term, DeclarationKind kind)
    {
        public Term Term { get; } = term;

        public DeclarationKind Kind { get; } = kind;

        public bool Used { get; set; }
    }

    private sealed class ScopeWalker
    {
        private readonly List<Dictionary<string, Declaration>> scopes = [];
        private readonly List<Declaration> declarations = [];

        /// <summary>Gets the names used without a local declaration (rules, imports, builtins, unification vars).</summary>
        public HashSet<string> FreeNames { get; } = new(StringComparer.Ordinal);

        public IEnumerable<Diagnostic> UnusedDeclarations() =>
            this.declarations
                .Where(d => !d.Used && d.Kind != DeclarationKind.Other)
                .OrderBy(d => d.Term.Location?.Row ?? 0)
                .ThenBy(d => d.Term.Location?.Col ?? 0)
                .Select(d =>
                {
                    var name = ((Var)d.Term.Value).Name;
                    var message = d.Kind == DeclarationKind.Argument
                        ? string.Format(CultureInfo.InvariantCulture, UnusedArgument, name)
                        : $"assigned var {name} unused";
                    return Diagnostic.Error(DiagnosticCodes.CompileError, message, d.Term.Location);
                });

        public void Rule(Rule rule)
        {
            this.scopes.Add(new(StringComparer.Ordinal));
            foreach (var arg in rule.Head.Args)
            {
                this.DeclarePattern(arg, DeclarationKind.Argument);
            }

            for (var current = rule; current is not null; current = current.Else)
            {
                this.scopes.Add(new(StringComparer.Ordinal));
                this.Exprs(current.Body.Exprs);

                // The head sees the body's variables; its first reference term is the rule's name, not a variable.
                this.Use(current.Head.Reference.Terms.Skip(1));
                this.Use(current.Head.Key);
                this.Use(current.Head.Value);
                this.scopes.RemoveAt(this.scopes.Count - 1);
            }

            this.scopes.RemoveAt(this.scopes.Count - 1);
        }

        private void Scoped(IEnumerable<Expr> exprs, params Term?[] uses)
        {
            this.scopes.Add(new(StringComparer.Ordinal));
            this.Exprs(exprs);
            this.Use(uses);
            this.scopes.RemoveAt(this.scopes.Count - 1);
        }

        // Declarations of a body are visible to all of its expressions (OPA reorders for safety).
        private void Exprs(IEnumerable<Expr> exprs)
        {
            var list = exprs.ToList();
            list.ForEach(this.Declare);
            list.ForEach(this.UseExpr);
        }

        private void Declare(Expr expr)
        {
            switch (expr.Terms)
            {
                case CallTerms call when IsAssign(call):
                    this.DeclarePattern(call.Terms[1], DeclarationKind.Assigned);
                    break;
                case SomeDecl some:
                    foreach (var symbol in some.Symbols)
                    {
                        if (symbol.Value is Call { Terms: { Count: > 2 } members })
                        {
                            // internal.member_N(k?, v, domain): the operator and the domain are not declarations.
                            for (var i = 1; i < members.Count - 1; i++)
                            {
                                this.DeclarePattern(members[i], DeclarationKind.Other);
                            }
                        }
                        else
                        {
                            this.DeclarePattern(symbol, DeclarationKind.Other);
                        }
                    }

                    break;
            }
        }

        private void DeclarePattern(Term? term, DeclarationKind kind)
        {
            switch (term?.Value)
            {
                case Var v when !v.IsWildcard && v.Name != "_":
                    var declaration = new Declaration(term, kind);
                    if (this.scopes[^1].TryAdd(v.Name, declaration))
                    {
                        this.declarations.Add(declaration);
                    }

                    break;
                case ArrayValue a:
                    a.Elements.ToList().ForEach(e => this.DeclarePattern(e, kind));
                    break;
                case ObjectValue o:
                    o.Items.ToList().ForEach(i => this.DeclarePattern(i.Value, kind));
                    break;
            }
        }

        private void UseExpr(Expr expr)
        {
            switch (expr.Terms)
            {
                case CallTerms call when IsAssign(call):
                    this.Use(call.Terms[2]);
                    break;
                case CallTerms call:
                    this.Use(call.Terms);
                    break;
                case Term term:
                    this.Use(term);
                    break;
                case SomeDecl some:
                    this.Use(some.Symbols.Select(s => s.Value is Call { Terms: [.., var domain] } ? domain : null));
                    break;
                case Every every:
                    this.Use(every.Domain);
                    this.scopes.Add(new(StringComparer.Ordinal));
                    this.DeclarePattern(every.Key, DeclarationKind.Other);
                    this.DeclarePattern(every.Value, DeclarationKind.Other);
                    this.Scoped(every.Body.Exprs);
                    this.scopes.RemoveAt(this.scopes.Count - 1);
                    break;
                case Not not:
                    this.Scoped(not.Body.Exprs);
                    break;
                case LogicalAnd and:
                    // Each operand is its own scope (LocalVarStages rewrites and scopes them separately).
                    this.Scoped(and.Lhs.Exprs);
                    this.Scoped(and.Rhs.Exprs);
                    break;
                case LogicalOr or:
                    this.Scoped(or.Lhs.Exprs);
                    this.Scoped(or.Rhs.Exprs);
                    break;
            }

            foreach (var with in expr.With)
            {
                this.Use(with.Target);
                this.Use(with.Value);
            }
        }

        private void Use(IEnumerable<Term?> terms)
        {
            foreach (var term in terms)
            {
                this.Use(term);
            }
        }

        private void Use(Term? term)
        {
            switch (term?.Value)
            {
                case Var v:
                    this.Resolve(v);
                    break;
                case Ref r:
                    this.Use(r.Terms);
                    break;
                case Call c:
                    this.Use(c.Terms);
                    break;
                case ArrayValue a:
                    this.Use(a.Elements);
                    break;
                case SetValue s:
                    this.Use(s.Elements);
                    break;
                case ObjectValue o:
                    this.Use(o.Items.SelectMany(i => new[] { i.Key, i.Value }));
                    break;
                case ArrayComprehension ac:
                    this.Scoped(ac.Body.Exprs, ac.Term);
                    break;
                case SetComprehension sc:
                    this.Scoped(sc.Body.Exprs, sc.Term);
                    break;
                case ObjectComprehension oc:
                    this.Scoped(oc.Body.Exprs, oc.Key, oc.Value);
                    break;
                case TemplateString ts:
                    foreach (var part in ts.Parts)
                    {
                        if (part is Expr e)
                        {
                            this.UseExpr(e);
                        }
                        else
                        {
                            this.Use(part as Term);
                        }
                    }

                    break;
            }
        }

        private void Resolve(Var v)
        {
            for (var i = this.scopes.Count - 1; i >= 0; i--)
            {
                if (this.scopes[i].TryGetValue(v.Name, out var declaration))
                {
                    declaration.Used = true;
                    return;
                }
            }

            this.FreeNames.Add(v.Name);
        }
    }
}