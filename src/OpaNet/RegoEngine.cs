// -----------------------------------------------------------------------
// <copyright file="RegoEngine.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego;

using System.Text;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Pipeline;
using OpaNet.Rego.Runtime;
using OpaNet.Rego.Syntax;

/// <summary>
/// A compiled policy set with its base documents and builtins, created by <see cref="RegoEngineBuilder.Build"/>.
/// Immutable and safe to share across threads (architecture.md 2.6); <see cref="Prepare"/> compiles queries against it.
/// </summary>
public sealed class RegoEngine
{
    // The query is parsed as the body of a rule so it gets the module grammar of the engine's Rego version.
    private const string QueryFile = "query";
    private const string QueryRule = "__r";
    private const string QueryPrefix = "package __q\n" + QueryRule + " if {\n";
    private const string QuerySuffix = "\n}\n";

    private static readonly QueryLocations Locations = new(QueryFile, QueryPrefix);

    private readonly BuiltinRegistry builtins;
    private readonly IStore store;
    private readonly BuiltinServices services;

    internal RegoEngine(CompileResult policy, BuiltinRegistry builtins, IStore store, BuiltinServices services,
                        RegoVersion defaultRegoVersion, Capabilities capabilities)
    {
        this.Policy = policy;
        this.builtins = builtins;
        this.store = store;
        this.services = services;
        this.DefaultRegoVersion = defaultRegoVersion;
        this.Capabilities = capabilities;
    }

    /// <summary>Gets the compiled policy set (architecture.md 3.4 <c>CompiledPolicySet</c>).</summary>
    public CompileResult Policy { get; }

    /// <summary>Gets the baseline Rego version modules and queries were parsed at.</summary>
    public RegoVersion DefaultRegoVersion { get; }

    /// <summary>Gets the resolved capabilities profile; never the <see cref="Capabilities.Supported"/> sentinel.</summary>
    public Capabilities Capabilities { get; }

    /// <summary>Compiles <paramref name="query"/> (e.g. <c>data.authz.allow</c>) against <see cref="Policy"/>.</summary>
    /// <param name="query">The query: one or more Rego expressions separated by <c>;</c> or new lines.</param>
    /// <returns>The prepared query, reusable across evaluations and threads.</returns>
    /// <exception cref="ArgumentException"><paramref name="query"/> is empty or white space.</exception>
    /// <exception cref="RegoCompileException">The query failed to parse or compile.</exception>
    public PreparedQuery Prepare(string query)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        var tree = Parser.Instance.Parse(
            SourceText.From(QueryPrefix + query + QuerySuffix, QueryFile),
            new ParserOptions(this.DefaultRegoVersion));
        var (wrapper, diagnostics) = AstLowerer.Lower(tree);
        var errors = diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(Locations.Map).ToList();
        if (errors.Count > 0)
        {
            throw new RegoCompileException(errors);
        }

        // Query text that closes the wrapper's braces could otherwise add an else clause or move expressions out
        // of the body (e.g. "false } else { true"); OPA's ast.ParseBody rejects such input as a parse error.
        if (wrapper is not { Rules: [{ Else: null, Head.Name: QueryRule } rule] } || !WithinQuery(rule.Body, query))
        {
            throw new RegoCompileException([Diagnostic.Error(DiagnosticCodes.ParseError, "query must be a rule body")]);
        }

        // Locations are rebased onto the caller's query before compiling, so compile errors, eval errors and
        // expression locations all refer to the query text rather than the wrapper module.
        var compiled = new QueryCompiler(this.Policy).Compile(Locations.Map(rule.Body));
        if (!compiled.Success)
        {
            throw new RegoCompileException(compiled.Errors);
        }

        var evaluator = new Evaluator(this.Policy, this.builtins, this.store, this.services);
        return new PreparedQuery(query, this.Policy, compiled, evaluator);
    }

    // Location offsets are UTF-8 byte offsets into the wrapper module; the prefix is ASCII.
    private static bool WithinQuery(Body body, string query)
    {
        var start = QueryPrefix.Length;
        var end = start + Encoding.UTF8.GetByteCount(query);
        return body.Exprs.All(e => e.Location is not { } l
            || (l.Offset >= start && l.Offset + Encoding.UTF8.GetByteCount(l.Text) <= end));
    }
}
