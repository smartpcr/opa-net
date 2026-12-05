// -----------------------------------------------------------------------
// <copyright file="CompilerPipeline.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/compile.go (NewCompiler stage list, compile, WithStageAfter-style
// stopping) at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline;

using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler.Pipeline.Stages;

/// <summary>
/// The ordered compiler stages (architecture.md 2.2, C-10). Stages run in upstream order; after each one the
/// pipeline stops if an unrecoverable error was recorded, or once the <see cref="StopAfter"/> stage has run.
/// </summary>
public sealed class CompilerPipeline
{
    private readonly IReadOnlyList<ICompilerStage> stages;

    /// <summary>Initializes a new instance of the <see cref="CompilerPipeline"/> class.</summary>
    /// <param name="capabilities">The capabilities compilations target.</param>
    /// <param name="stages">The stages, in order.</param>
    /// <param name="stopAfter">The stage after which to stop, or <see langword="null"/> to run them all.</param>
    public CompilerPipeline(Capabilities capabilities, IEnumerable<ICompilerStage> stages, string? stopAfter = null)
        : this(capabilities, stages, stopAfter, enablePrintStatements: false)
    {
    }

    private CompilerPipeline(Capabilities capabilities, IEnumerable<ICompilerStage> stages, string? stopAfter, bool enablePrintStatements)
    {
        this.Capabilities = capabilities ?? throw new ArgumentNullException(nameof(capabilities));
        this.stages = [.. stages ?? throw new ArgumentNullException(nameof(stages))];
        if (stopAfter is not null && !this.stages.Any(s => s.Name == stopAfter))
        {
            throw new ArgumentException($"Unknown compiler stage '{stopAfter}'.", nameof(stopAfter));
        }

        this.StopAfterStage = stopAfter;
        this.EnablePrintStatements = enablePrintStatements;
    }

    /// <summary>Gets the capabilities compilations target.</summary>
    public Capabilities Capabilities { get; }

    /// <summary>
    /// Gets a value indicating whether <c>print</c> calls are kept (rewritten to <c>internal.print</c>) rather than
    /// erased, as upstream's <c>WithEnablePrintStatements</c>.
    /// </summary>
    public bool EnablePrintStatements { get; }

    /// <summary>
    /// Gets the schemas (upstream <c>WithSchemas</c>): the one at <see cref="Types.SchemaSet.RootRef"/> types
    /// <c>input</c>, and <c># METADATA</c> <c>schemas:</c> annotations refer to the others.
    /// </summary>
    public Types.SchemaSet? Schemas { get; private init; }

    /// <summary>
    /// Gets a value indicating whether <c>CheckTypes</c> applies <c>schemas:</c> annotations (upstream
    /// <c>WithUseTypeCheckAnnotations</c>, off by default as in <c>NewCompiler</c>; <c>opa eval</c> and
    /// <c>opa check</c> turn it on).
    /// </summary>
    public bool UseTypeCheckAnnotations { get; private init; }

    /// <summary>
    /// Gets the upstream stages that are not ported yet and run as no-ops in the default pipeline, in upstream
    /// order. A stage listed here does not do what OPA's stage does; remove it from this list when it is ported.
    /// </summary>
    /// <remarks>
    /// TODO(PORT-OPA-TO-.NET, stage 3.3): port each stage below. <c>RewriteRegoMetadataCalls</c> is the most
    /// visible gap: until it is ported, <c>rego.metadata.rule()</c> and <c>rego.metadata.chain()</c> calls are left
    /// in rule bodies instead of being replaced by the annotation object, which OPA never does.
    /// </remarks>
    public static IReadOnlyList<string> PlaceholderStages { get; } =
    [
        Pipeline.StageNames.CheckUnusedImports,
        Pipeline.StageNames.RewriteRegoMetadataCalls,
        Pipeline.StageNames.RewriteTestRulesForTracing,
        Pipeline.StageNames.CheckUnsafeBuiltins,
        Pipeline.StageNames.CheckDeprecatedBuiltins,
    ];

    /// <summary>Gets the stage names, in execution order.</summary>
    public IReadOnlyList<string> StageNames => [.. this.stages.Select(s => s.Name)];

    /// <summary>Gets the stage after which compilation stops, or <see langword="null"/>.</summary>
    public string? StopAfterStage { get; }

    /// <summary>Creates the pipeline with every upstream stage in upstream order.</summary>
    /// <param name="capabilities">The capabilities compilations target.</param>
    /// <returns>The pipeline.</returns>
    public static CompilerPipeline CreateDefault(Capabilities capabilities) => new(capabilities, DefaultStages());

    /// <summary>Returns a copy of this pipeline that stops after the stage named <paramref name="stageName"/>.</summary>
    /// <param name="stageName">An OPA stage name, e.g. <c>CheckTypes</c>.</param>
    /// <returns>The pipeline.</returns>
    public CompilerPipeline StopAfter(string stageName) => this.With(stageName, this.EnablePrintStatements);

    /// <summary>Returns a copy of this pipeline with print statements enabled or disabled.</summary>
    /// <param name="enabled">Whether <c>print</c> calls are kept.</param>
    /// <returns>The pipeline.</returns>
    public CompilerPipeline WithPrintStatements(bool enabled) => this.With(this.StopAfterStage, enabled);

    /// <summary>Returns a copy of this pipeline that type-checks against <paramref name="schemas"/>.</summary>
    /// <param name="schemas">The schemas, e.g. from <see cref="Types.SchemaSet.Load"/> for a <c>--schema</c> path.</param>
    /// <returns>The pipeline.</returns>
    public CompilerPipeline WithSchemas(Types.SchemaSet? schemas) =>
        new(this.Capabilities, this.stages, this.StopAfterStage, this.EnablePrintStatements)
        {
            Schemas = schemas,
            UseTypeCheckAnnotations = this.UseTypeCheckAnnotations,
        };

    /// <summary>Returns a copy of this pipeline that applies (or ignores) <c>schemas:</c> annotations.</summary>
    /// <param name="enabled">Whether annotations type <c>input</c> and <c>data</c> paths.</param>
    /// <returns>The pipeline.</returns>
    public CompilerPipeline WithTypeCheckAnnotations(bool enabled) =>
        new(this.Capabilities, this.stages, this.StopAfterStage, this.EnablePrintStatements)
        {
            Schemas = this.Schemas,
            UseTypeCheckAnnotations = enabled,
        };

    /// <summary>Compiles <paramref name="modules"/>.</summary>
    /// <param name="modules">The modules by name (file name).</param>
    /// <returns>The result; errors are sorted as upstream sorts them.</returns>
    public CompileResult Compile(IReadOnlyDictionary<string, Module> modules)
    {
        var context = new CompilerContext(modules, this.Capabilities)
        {
            EnablePrintStatements = this.EnablePrintStatements,
            Schemas = this.Schemas,
            UseTypeCheckAnnotations = this.UseTypeCheckAnnotations,
        };
        foreach (var stage in this.stages)
        {
            stage.Run(context);
            context.RefreshDerived();
            context.MarkExecuted(stage.Name);
            if (context.Stopped || stage.Name == this.StopAfterStage)
            {
                break;
            }
        }

        return new CompileResult(context, context.SortedErrors());
    }

    private CompilerPipeline With(string? stopAfter, bool enablePrintStatements) =>
        new(this.Capabilities, this.stages, stopAfter, enablePrintStatements)
        {
            Schemas = this.Schemas,
            UseTypeCheckAnnotations = this.UseTypeCheckAnnotations,
        };

    // compile.go NewCompiler. Stages not ported yet are named no-op placeholders (see PlaceholderStages), so
    // StopAfter and stage-order assertions already see the full upstream list.
    private static IEnumerable<ICompilerStage> DefaultStages()
    {
        var ported = new Dictionary<string, ICompilerStage>(StringComparer.Ordinal)
        {
            [Pipeline.StageNames.ResolveRefs] = new ResolveRefsStage(),
            [Pipeline.StageNames.RewriteNegationV2] = NegationV2Stage.Stage,
            [Pipeline.StageNames.CheckKeywordOverrides] = ModuleStages.CheckKeywordOverrides,
            [Pipeline.StageNames.CheckDuplicateImports] = ModuleStages.CheckDuplicateImports,
            [Pipeline.StageNames.RemoveImports] = ModuleStages.RemoveImports,
            [Pipeline.StageNames.SetModuleTree] = ModuleStages.SetModuleTree,
            [Pipeline.StageNames.SetRuleTree] = ModuleStages.SetRuleTree,
            [Pipeline.StageNames.SetGraph] = ModuleStages.SetGraph,
            [Pipeline.StageNames.CheckRecursion] = ModuleStages.CheckRecursion,
            [Pipeline.StageNames.InitLocalVarGen] = LocalVarStages.InitLocalVarGen,
            [Pipeline.StageNames.RewriteRuleHeadRefs] = LocalVarStages.RewriteRuleHeadRefs,
            [Pipeline.StageNames.RewriteLocalVars] = LocalVarStages.RewriteLocalVars,
            [Pipeline.StageNames.CheckSafetyRuleHeads] = SafetyStages.CheckSafetyRuleHeads,
            [Pipeline.StageNames.CheckSafetyRuleBodies] = SafetyStages.CheckSafetyRuleBodies,
            [Pipeline.StageNames.RewriteComprehensionTerms] = ComprehensionTermsStage.Stage,
            [Pipeline.StageNames.RewriteRefsInHead] = ComprehensionTermsStage.RefsInHead,
            [Pipeline.StageNames.CheckVoidCalls] = ValidationStages.CheckVoidCalls,
            [Pipeline.StageNames.RewritePrintCalls] = PrintCallsStage.Stage,
            [Pipeline.StageNames.CheckRuleConflicts] = ValidationStages.CheckRuleConflicts,
            [Pipeline.StageNames.CheckUndefinedFuncs] = ValidationStages.CheckUndefinedFuncs,
            [Pipeline.StageNames.BuildRequiredCapabilities] = RequiredCapabilitiesStage.Stage,
            [Pipeline.StageNames.RewriteTemplateStrings] = TemplateStringsStage.Stage,
            [Pipeline.StageNames.ParseMetadataBlocks] = MetadataStages.ParseMetadataBlocks,
            [Pipeline.StageNames.SetAnnotationSet] = MetadataStages.SetAnnotationSet,
            [Pipeline.StageNames.RewriteExprTerms] = ExprTermsStages.RewriteExprTerms,
            [Pipeline.StageNames.RewriteWithValues] = ExprTermsStages.RewriteWithValues,
            [Pipeline.StageNames.RewriteEquals] = ExprTermsStages.RewriteEquals,
            [Pipeline.StageNames.RewriteDynamicTerms] = ExprTermsStages.RewriteDynamicTerms,
            [Pipeline.StageNames.CheckTypes] = TypeCheckStage.Stage,
            [Pipeline.StageNames.BuildRuleIndices] = IndexingStages.BuildRuleIndices,
            [Pipeline.StageNames.BuildComprehensionIndices] = IndexingStages.BuildComprehensionIndices,
        };

        // Every upstream stage must be either ported or an explicitly listed placeholder, never both or neither.
        var placeholders = new HashSet<string>(PlaceholderStages, StringComparer.Ordinal);
        var mismatched = Pipeline.StageNames.Default.Where(n => ported.ContainsKey(n) == placeholders.Contains(n))
            .Concat(placeholders.Where(n => !Pipeline.StageNames.Default.Contains(n)))
            .ToList();
        if (mismatched.Count > 0)
        {
            throw new InvalidOperationException(
                $"Compiler stages must be either ported or listed in PlaceholderStages: {string.Join(", ", mismatched)}.");
        }

        return Pipeline.StageNames.Default.Select(name =>
            ported.TryGetValue(name, out var stage) ? stage : new CompilerStage(name, static _ => { }));
    }
}

/// <summary>The outcome of one compilation.</summary>
public sealed class CompileResult
{
    internal CompileResult(CompilerContext context, IReadOnlyList<Diagnostic> errors)
    {
        this.Context = context;
        this.Errors = errors;
    }

    /// <summary>Gets the errors, sorted by location with the error-limit marker last.</summary>
    public IReadOnlyList<Diagnostic> Errors { get; }

    /// <summary>Gets a value indicating whether the compilation recorded no errors.</summary>
    public bool Success => this.Errors.Count == 0;

    /// <summary>Gets the compiled modules by name.</summary>
    public IReadOnlyDictionary<string, Module> Modules => this.Context.Modules;

    /// <summary>Gets the names of the stages that ran, in order.</summary>
    public IReadOnlyList<string> ExecutedStages => this.Context.ExecutedStages;

    /// <summary>Gets the rule tree, or <see langword="null"/> if compilation stopped before <c>SetRuleTree</c>.</summary>
    public RuleTreeNode? RuleTree => this.Context.RuleTree;

    /// <summary>Gets the rule graph, or <see langword="null"/> if compilation stopped before <c>SetGraph</c>.</summary>
    public RuleGraph? Graph => this.Context.Graph;

    /// <summary>Gets the annotation set, or <see langword="null"/> if compilation stopped before <c>SetAnnotationSet</c>.</summary>
    public AnnotationSet? AnnotationSet => this.Context.AnnotationSet;

    /// <summary>Gets the generated local var names mapped to the names written in the source (upstream <c>RewrittenVars</c>).</summary>
    public IReadOnlyDictionary<string, string> RewrittenVars => this.Context.RewrittenVars;

    /// <summary>Gets a value indicating whether any rule-tree node carries a rule index.</summary>
    public bool HasRuleIndices
    {
        get
        {
            var found = false;
            this.RuleTree?.DepthFirst(n => found |= n.Index is not null);
            return found;
        }
    }

    /// <summary>
    /// Gets the rule index <c>BuildRuleIndices</c> attached at <paramref name="path"/> (e.g. <c>data.pkg.allow</c>),
    /// or <see langword="null"/> if there is none.
    /// </summary>
    /// <param name="path">A ground ref into <c>data</c>.</param>
    /// <returns>The index.</returns>
    public Indexing.IRuleIndex? RuleIndex(Ref path) => this.RuleTree?.Find(path.Terms)?.Index;

    /// <summary>Gets the comprehension indices <c>BuildComprehensionIndices</c> found, by comprehension term (by reference).</summary>
    public IReadOnlyDictionary<Term, Indexing.ComprehensionIndex> ComprehensionIndices => this.Context.ComprehensionIndices;

    /// <summary>
    /// Gets the builtins, features and future keywords the modules require (<c>BuildRequiredCapabilities</c>), or
    /// <see langword="null"/> if compilation stopped before that stage.
    /// </summary>
    public RequiredCapabilities? RequiredCapabilities => this.Context.Required;

    /// <summary>Gets the final compilation state.</summary>
    public CompilerContext Context { get; }
}

/// <summary>compile.go <c>Compiler.Required</c>: what a compiled policy needs from its target's capabilities.</summary>
/// <param name="Builtins">The builtin names, sorted.</param>
/// <param name="Features">The feature names, sorted (e.g. <c>rego_v1</c>).</param>
/// <param name="FutureKeywords">The imported future keywords, sorted.</param>
public sealed record RequiredCapabilities(IReadOnlyList<string> Builtins, IReadOnlyList<string> Features, IReadOnlyList<string> FutureKeywords);
