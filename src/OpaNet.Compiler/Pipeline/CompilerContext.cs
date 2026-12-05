// -----------------------------------------------------------------------
// <copyright file="CompilerContext.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/compile.go (Compiler state, err/errRecoverable/recordErrs, sortErrors)
// at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline;

using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Pipeline.Stages;

/// <summary>
/// The mutable state one compilation threads through its stages: the modules (replaced wholesale, as the AST is
/// immutable), the trees and graph built along the way, and the errors recorded with upstream's recoverable /
/// unrecoverable semantics and error limit.
/// </summary>
public sealed class CompilerContext
{
    /// <summary>compile.go CompileErrorLimitDefault.</summary>
    public const int DefaultErrorLimit = 10;

    /// <summary>The message of compile.go errLimitReached.</summary>
    public const string ErrorLimitReachedMessage = "error limit reached";

    private readonly Dictionary<string, Module> modules;
    private readonly Dictionary<Rule, Module> ruleModules = new(ReferenceEqualityComparer.Instance);
    private readonly List<Diagnostic> errors = [];
    private readonly List<string> executed = [];
    private Diagnostic? limitReached;

    /// <summary>Initializes a new instance of the <see cref="CompilerContext"/> class.</summary>
    /// <param name="modules">The modules by name (file name, as upstream keys them).</param>
    /// <param name="capabilities">The capabilities.</param>
    /// <param name="errorLimit">The error limit; zero or less for none.</param>
    public CompilerContext(IReadOnlyDictionary<string, Module> modules, Capabilities capabilities, int errorLimit = DefaultErrorLimit)
    {
        ArgumentNullException.ThrowIfNull(modules);
        this.Capabilities = capabilities ?? throw new ArgumentNullException(nameof(capabilities));
        this.ErrorLimit = errorLimit;
        this.modules = new Dictionary<string, Module>(StringComparer.Ordinal);
        this.SortedNames = [.. modules.Keys.Order(StringComparer.Ordinal)];
        foreach (var (name, module) in modules)
        {
            this.SetModule(name, module);
        }
    }

    /// <summary>Gets the capabilities the compilation targets.</summary>
    public Capabilities Capabilities { get; }

    /// <summary>Gets the error limit; zero or less for none.</summary>
    public int ErrorLimit { get; }

    /// <summary>Gets the module names in ordinal order (compile.go <c>c.sorted</c>).</summary>
    public IReadOnlyList<string> SortedNames { get; }

    /// <summary>Gets the modules by name.</summary>
    public IReadOnlyDictionary<string, Module> Modules => this.modules;

    /// <summary>Gets the modules in <see cref="SortedNames"/> order.</summary>
    public IEnumerable<Module> SortedModules => this.SortedNames.Select(n => this.modules[n]);

    /// <summary>Gets the imports <c>RemoveImports</c> took off each module, by module name.</summary>
    public Dictionary<string, IReadOnlyList<Import>> Imports { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets or sets the module tree (<c>SetModuleTree</c>).</summary>
    public ModuleTreeNode? ModuleTree { get; set; }

    /// <summary>Gets or sets the rule tree (<c>SetRuleTree</c>).</summary>
    public RuleTreeNode? RuleTree { get; set; }

    /// <summary>Gets or sets the rule dependency graph (<c>SetGraph</c>).</summary>
    public RuleGraph? Graph { get; set; }

    /// <summary>Gets or sets the annotation set built by <c>SetAnnotationSet</c> (upstream <c>annotationSet</c>).</summary>
    public AnnotationSet? AnnotationSet { get; set; }

    /// <summary>Gets or sets the type environment <c>CheckTypes</c> built (upstream <c>TypeEnv</c>).</summary>
    public Types.TypeEnv? TypeEnv { get; set; }

    /// <summary>Gets the generated vars <c>RewriteLocalVars</c> introduced, mapped to the vars they replace.</summary>
    public Dictionary<string, string> RewrittenVars { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the comprehension indices <c>BuildComprehensionIndices</c> found, by comprehension term.</summary>
    public Dictionary<Term, Indexing.ComprehensionIndex> ComprehensionIndices { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>Gets or sets the generator of <c>__localN__</c> vars (<c>InitLocalVarGen</c>).</summary>
    internal LocalVarGenerator? LocalVarGen { get; set; }

    /// <summary>Gets a value indicating whether <c>print</c> calls are rewritten rather than erased.</summary>
    public bool EnablePrintStatements { get; init; }

    /// <summary>Gets the schemas <c>CheckTypes</c> types <c>input</c> and annotated paths with (upstream <c>schemaSet</c>).</summary>
    public Types.SchemaSet? Schemas { get; init; }

    /// <summary>Gets a value indicating whether <c>CheckTypes</c> applies <c>schemas:</c> annotations.</summary>
    public bool UseTypeCheckAnnotations { get; init; }

    /// <summary>Gets the builtins stages require beyond the calls left in the modules (e.g. an erased <c>print</c>).</summary>
    internal HashSet<string> RequiredBuiltins { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets or sets the required capabilities (<c>BuildRequiredCapabilities</c>).</summary>
    public RequiredCapabilities? Required { get; set; }

    /// <summary>Gets a value indicating whether a module was replaced since the last <see cref="RefreshDerived"/>.</summary>
    internal bool ModulesChanged { get; private set; }

    /// <summary>Gets the errors recorded so far, in recording order.</summary>
    public IReadOnlyList<Diagnostic> Errors => this.errors;

    /// <summary>Gets a value indicating whether an unrecoverable error stops the compilation after this stage.</summary>
    public bool Stopped { get; private set; }

    /// <summary>Gets the names of the stages that ran, in order.</summary>
    public IReadOnlyList<string> ExecutedStages => this.executed;

    /// <summary>Replaces the module named <paramref name="name"/> and re-indexes its rules.</summary>
    public void SetModule(string name, Module module)
    {
        ArgumentNullException.ThrowIfNull(module);
        if (this.modules.TryGetValue(name, out var old))
        {
            foreach (var rule in old.Rules)
            {
                for (var r = rule; r is not null; r = r.Else)
                {
                    this.ruleModules.Remove(r);
                }
            }
        }

        this.modules[name] = module;
        this.ModulesChanged = true;
        foreach (var rule in module.Rules)
        {
            for (var r = rule; r is not null; r = r.Else)
            {
                this.ruleModules[r] = module;
            }
        }
    }

    /// <summary>Returns the module declaring <paramref name="rule"/>.</summary>
    public Module ModuleOf(Rule rule) =>
        this.ruleModules.TryGetValue(rule, out var module) ? module
        : rule.Module ?? throw new InvalidOperationException("The rule is not part of this compilation.");

    /// <summary>policy.go Rule.Ref: the package path extended with the head ref, e.g. <c>data.x.p</c>.</summary>
    public Ref RuleRef(Rule rule) => RegoText.Extend(this.ModuleOf(rule).Package.Path, rule.Head.Reference);

    /// <summary>compile.go err: records errors that stop the compilation after the current stage.</summary>
    /// <returns><see langword="false"/> once the error limit is reached.</returns>
    public bool Error(params Diagnostic[] errs) => this.Record(false, errs);

    /// <summary>compile.go errRecoverable: records errors that let the remaining stages run.</summary>
    /// <returns><see langword="false"/> once the error limit is reached.</returns>
    public bool ErrorRecoverable(params Diagnostic[] errs) => this.Record(true, errs);

    /// <summary>
    /// compile.go GetArity: a builtin's declared arity, else the arg count of the rules at <paramref name="reference"/>,
    /// else -1.
    /// </summary>
    public int GetArity(Ref reference)
    {
        if (this.Capabilities.Catalog.TryGet(RegoText.Format(reference), out var builtin))
        {
            return builtin.Decl.Args.Count;
        }

        var rules = this.RuleTree?.Find(reference.Terms)?.Values;
        return rules is { Count: > 0 } ? rules[0].Head.Args.Count : -1;
    }

    /// <summary>
    /// Upstream stages mutate the rules the trees and graph point at; here modules are replaced, so the trees and
    /// graph built so far are rebuilt over the current modules.
    /// </summary>
    internal void RefreshDerived()
    {
        if (!this.ModulesChanged)
        {
            return;
        }

        this.ModulesChanged = false;
        if (this.ModuleTree is not null)
        {
            this.ModuleTree = ModuleTreeNode.Build(this.modules);
        }

        if (this.RuleTree is not null)
        {
            this.RuleTree = RuleTreeNode.Build(this.ModuleTree ?? ModuleTreeNode.Build(this.modules), this.RuleRef);
        }

        if (this.Graph is not null)
        {
            var tree = this.RuleTree ?? RuleTreeNode.Build(ModuleTreeNode.Build(this.modules), this.RuleRef);
            this.Graph = RuleGraph.Build(this.SortedModules, r => RuleGraph.GetRulesDynamic(tree, r, this.RuleRef));
        }
    }

    /// <summary>Records <paramref name="name"/> as executed.</summary>
    internal void MarkExecuted(string name) => this.executed.Add(name);

    /// <summary>compile.go sortErrors: by location (nil last), then text, with the limit marker last.</summary>
    internal IReadOnlyList<Diagnostic> SortedErrors()
    {
        var list = this.errors.Where(e => !ReferenceEquals(e, this.limitReached))
                              .OrderBy(e => e.Location, LocationComparer.Instance)
                              .ThenBy(e => e.ToString(), StringComparer.Ordinal)
                              .ToList();
        if (this.limitReached is not null)
        {
            list.Add(this.limitReached);
        }

        return list;
    }

    private bool Record(bool recoverable, Diagnostic[] errs)
    {
        if (errs.Length == 0)
        {
            return true;
        }

        if (this.ErrorLimit <= 0)
        {
            this.errors.AddRange(errs);
            this.Stopped |= !recoverable;
            return true;
        }

        var count = this.errors.Count - (this.limitReached is null ? 0 : 1);
        var remaining = this.ErrorLimit - count;
        if (remaining <= 0)
        {
            return false;
        }

        var take = Math.Min(remaining, errs.Length);
        var reached = count + take == this.ErrorLimit;
        this.errors.AddRange(errs.Take(take));
        this.Stopped |= !recoverable || reached;
        if (reached)
        {
            this.limitReached = Diagnostic.Error(DiagnosticCodes.CompileError, ErrorLimitReachedMessage);
            this.errors.Add(this.limitReached);
        }

        return !reached;
    }
}

/// <summary>location.go Location.Compare: file, row, column; a missing location sorts last.</summary>
internal sealed class LocationComparer : IComparer<Location?>
{
    public static LocationComparer Instance { get; } = new();

    public int Compare(Location? x, Location? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        if (x is null)
        {
            return 1;
        }

        if (y is null)
        {
            return -1;
        }

        var c = string.CompareOrdinal(x.File, y.File);
        return c != 0 ? Math.Sign(c) : x.Row != y.Row ? x.Row.CompareTo(y.Row) : x.Col.CompareTo(y.Col);
    }
}
