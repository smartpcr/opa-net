// -----------------------------------------------------------------------
// <copyright file="ICompilerStage.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/compile.go (CompilerStageDefinition) at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline;

/// <summary>One compiler stage, named as upstream names it (C-10).</summary>
public interface ICompilerStage
{
    /// <summary>Gets the OPA stage name, e.g. <see cref="StageNames.ResolveRefs"/>.</summary>
    string Name { get; }

    /// <summary>Runs the stage, reading and replacing state on <paramref name="context"/>.</summary>
    /// <param name="context">The compilation state.</param>
    void Run(CompilerContext context);
}

/// <summary>A stage implemented by a delegate.</summary>
/// <param name="name">The stage name.</param>
/// <param name="run">The body.</param>
public sealed class CompilerStage(string name, Action<CompilerContext> run) : ICompilerStage
{
    /// <inheritdoc/>
    public string Name { get; } = name;

    /// <inheritdoc/>
    public void Run(CompilerContext context) => run(context);

    /// <inheritdoc/>
    public override string ToString() => this.Name;
}
