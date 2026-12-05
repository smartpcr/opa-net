// -----------------------------------------------------------------------
// <copyright file="QueryCompiler.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/compile.go (queryCompiler: Compile, resolveRefs, rewriteLocalVars,
// rewriteTemplateStrings, checkVoidCalls, rewritePrintCalls, rewriteExprTerms, rewriteComprehensionTerms, rewriteWithModifiers,
// checkUndefinedFuncs, checkSafety, rewriteDynamicTerms) at commit
// 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline;

using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Pipeline.Stages;
using OpaNet.Rego.Compiler.Types;

/// <summary>
/// compile.go <c>queryCompiler</c>: compiles an ad-hoc query body against an already compiled policy (the
/// state <see cref="CompilerPipeline.Compile"/> produced), as <c>RegoEngine.Prepare</c> needs. Stages run in
/// upstream order and the first failing stage ends compilation. Generated vars are <c>__localqN__</c>.
/// </summary>
public sealed class QueryCompiler
{
    /// <summary>The upstream query stage names, in order; stages owned by later work (builtin checks, comprehension indices) are not run yet.</summary>
    public static readonly IReadOnlyList<string> UpstreamStageNames =
    [
        "CheckKeywordOverrides", "ResolveRefs", "RewriteLocalVars", "RewriteTemplateStrings", "CheckVoidCalls",
        "RewritePrintCalls", "RewriteExprTerms", "RewriteComprehensionTerms", "RewriteWithValues",
        "CheckUndefinedFuncs", "CheckSafety", "RewriteDynamicTerms", "CheckTypes", "CheckUnsafeBuiltins",
        "CheckDeprecatedBuiltins", "BuildComprehensionIndex",
    ];

    private readonly CompilerContext compiler;

    /// <summary>Initializes a new instance of the <see cref="QueryCompiler"/> class.</summary>
    /// <param name="compiled">The compiled policy queries are resolved against.</param>
    public QueryCompiler(CompileResult compiled)
    {
        ArgumentNullException.ThrowIfNull(compiled);
        this.compiler = compiled.Context;
        this.EnablePrintStatements = compiled.Context.EnablePrintStatements;
    }

    /// <summary>Gets a value indicating whether <c>print</c> calls are rewritten rather than erased.</summary>
    public bool EnablePrintStatements { get; init; }

    /// <summary>Compiles <paramref name="query"/>.</summary>
    /// <param name="query">The parsed query.</param>
    /// <param name="package">The package unqualified refs resolve in, or <see langword="null"/>.</param>
    /// <param name="imports">The imports visible to the query.</param>
    /// <returns>The compiled query, or the errors of the first failing stage.</returns>
    public QueryCompileResult Compile(Body query, Package? package = null, IReadOnlyList<Import>? imports = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Exprs.Count == 0)
        {
            return QueryCompileResult.Failed([Diagnostic.Error(DiagnosticCodes.CompileError, "empty query cannot be compiled")], new Dictionary<string, string>());
        }

        var rewritten = new Dictionary<string, string>(StringComparer.Ordinal);
        var catalog = this.compiler.Capabilities.Catalog;
        var stages = new (string Name, Func<Body, (Body, List<Diagnostic>)> Run)[]
        {
            ("CheckKeywordOverrides", b => (b, ModuleStages.CheckVariableOverrides(b))),
            ("ResolveRefs", b => (this.ResolveRefs(b, package, imports ?? []), [])),
            ("RewriteLocalVars", b =>
            {
                var rw = new LocalVarRewriter(Gen(b), new DeclaredVarStack());
                var body = rw.RewriteBody(b);
                foreach (var (k, v) in rw.Stack.Rewritten)
                {
                    rewritten[k] = v;
                }

                return (body, rw.Errors);
            }),
            ("RewriteTemplateStrings", b => TemplateStringsStage.RewriteQuery(b, Gen(b), this.compiler)),
            ("CheckVoidCalls", b => (b, ValidationStages.VoidCalls(b, catalog))),
            ("RewritePrintCalls", b =>
            {
                if (!this.EnablePrintStatements)
                {
                    return (PrintCallsStage.Erase(b), []);
                }

                var rw = new PrintCallsStage.Rewriter(Gen(b), this.compiler.GetArity, rewritten);
                var body = rw.RewriteBody(b, SafetyStages.ReservedVars());
                return (body, rw.Errors);
            }),
            ("RewriteExprTerms", b => (new ExprTermsStages.ExprTermsRewriter(Gen(b)).Body(b), [])),
            ("RewriteComprehensionTerms", b => (new ComprehensionTermsStage(Gen(b)).Body(b), [])),
            ("RewriteWithValues", b =>
            {
                var rw = new ExprTermsStages.WithRewriter(Gen(b), catalog, this.compiler.RuleTree);
                var body = rw.RewriteBody(b);
                return (body, rw.Errors);
            }),
            ("CheckUndefinedFuncs", b => (b, ValidationStages.UndefinedFuncs(b, this.compiler.GetArity, rewritten, this.IsTyped))),
            ("CheckSafety", b =>
            {
                var (reordered, unsafeVars) = SafetyStages.ReorderBodyForSafety(this.compiler.GetArity, SafetyStages.ReservedVars(), b);
                var errs = SafetyStages.SafetyErrorSlice(unsafeVars, rewritten, string.Empty);
                return (errs.Count > 0 ? b : reordered, errs);
            }),
            ("RewriteDynamicTerms", b => (new ExprTermsStages.DynamicsRewriter(Gen(b)).Body(b), [])),
            ("CheckTypes", b => (b, this.CheckTypes(b, rewritten))),
        };

        var current = query;
        foreach (var (_, run) in stages)
        {
            var (next, errs) = run(current);
            if (errs.Count > 0)
            {
                return QueryCompileResult.Failed(this.ApplyErrorLimit(errs), rewritten);
            }

            current = next;
        }

        return new QueryCompileResult(current, [], rewritten);
    }

    // queryCompiler.checkTypes: the query is checked in the compiled policy's type environment.
    private List<Diagnostic> CheckTypes(Body body, Dictionary<string, string> rewritten)
    {
        var vars = new Dictionary<string, string>(this.compiler.RewrittenVars, StringComparer.Ordinal);
        foreach (var (k, v) in rewritten)
        {
            vars[k] = v;
        }

        var checker = new TypeChecker(this.compiler.Capabilities.Catalog, r => TypeCheckStage.RewriteVars(r, vars), this.compiler.Schemas)
        {
            DependentsResolver = r => TypeCheckStage.DependentRuleRefs(this.compiler, r),
        };
        var (_, errs) = checker.CheckBody(this.compiler.TypeEnv ?? checker.Env(), body);
        return [.. errs];
    }

    // newLocalVarGenerator("q", body): a fresh generator per stage, avoiding the vars already in the body.
    private static LocalVarGenerator Gen(Body body)
    {
        var vis = new VarVisitor();
        vis.WalkBody(body);
        return new LocalVarGenerator(vis.Vars, "q");
    }

    // The compiled type environment knows builtins and the compiled policy's functions.
    private bool IsTyped(Ref r) =>
        this.compiler.Capabilities.Catalog.Contains(RegoText.Format(r)) || this.compiler.RuleTree?.Find(r.Terms)?.Values.Count > 0;

    private Body ResolveRefs(Body body, Package? package, IReadOnlyList<Import> imports)
    {
        Dictionary<string, Ref> globals = new(StringComparer.Ordinal);
        if (package is null && imports.Count > 0)
        {
            package = new Package { Path = new Ref([new Term(new Var("data"))]) };
        }

        if (package is not null)
        {
            var key = RegoText.Format(package.Path);
            var exports = this.compiler.SortedModules
                .Where(m => RegoText.Format(m.Package.Path) == key)
                .SelectMany(m => m.Rules.Select(r => RegoText.GroundPrefix(r.Head.Reference)))
                .ToList();
            globals = ResolveRefsStage.Globals(package, imports, exports);
        }

        return new ResolveRefsStage.Resolver(globals).ResolveQuery(body);
    }

    private List<Diagnostic> ApplyErrorLimit(List<Diagnostic> errs)
    {
        var limit = this.compiler.ErrorLimit;
        if (limit <= 0 || errs.Count <= limit)
        {
            return errs;
        }

        return [.. errs.Take(limit), Diagnostic.Error(DiagnosticCodes.CompileError, CompilerContext.ErrorLimitReachedMessage)];
    }
}

/// <summary>The outcome of compiling one query.</summary>
public sealed class QueryCompileResult
{
    internal QueryCompileResult(Body? query, IReadOnlyList<Diagnostic> errors, IReadOnlyDictionary<string, string> rewrittenVars)
    {
        this.Query = query;
        this.Errors = errors;
        this.RewrittenVars = rewrittenVars;
    }

    /// <summary>Gets the compiled query, or <see langword="null"/> on failure.</summary>
    public Body? Query { get; }

    /// <summary>Gets the errors of the failing stage.</summary>
    public IReadOnlyList<Diagnostic> Errors { get; }

    /// <summary>Gets a value indicating whether the query compiled.</summary>
    public bool Success => this.Errors.Count == 0;

    /// <summary>Gets the generated vars mapped to the query vars they replace (upstream <c>RewrittenVars</c>).</summary>
    public IReadOnlyDictionary<string, string> RewrittenVars { get; }

    internal static QueryCompileResult Failed(IReadOnlyList<Diagnostic> errors, IReadOnlyDictionary<string, string> rewritten) =>
        new(null, errors, rewritten);
}
