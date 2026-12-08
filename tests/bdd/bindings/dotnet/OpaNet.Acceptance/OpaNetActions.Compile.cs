// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.Compile.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Stubs generated from tests/bdd/schema/actions.catalog.yaml (regenerate after a catalog edit; replace a stub when you implement it)

namespace OpaNet.Acceptance;

using Bdd.Suite.Actions;

/// <summary>The compiler pipeline, without building an engine.</summary>
public static partial class OpaNetActions
{
    /// <summary>Compiles modules through the compiler pipeline and records every diagnostic, without building an engine.</summary>
    /// <remarks>
    /// <para>Action <c>compile.check</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>modules</c> (object)</item>
    /// <item><c>modulePaths</c> (array)</item>
    /// <item><c>regoVersion</c> (integer)(one of 0, 1, 2)</item>
    /// <item><c>capabilities</c> (string)</item>
    /// <item><c>strict</c> (boolean, default false)</item>
    /// <item><c>schemas</c> (any)</item>
    /// <item><c>printStatements</c> (boolean, default false)</item>
    /// <item><c>unsafeBuiltins</c> (array)</item>
    /// <item><c>stopAfter</c> (string): A compiler stage name, such as CheckTypes.</item>
    /// <item><c>query</c> (string): Also compile this query against the modules.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>ok</c>, <c>errors</c>, <c>errorCount</c>, <c>requiredBuiltins</c>, <c>stages</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? CompileCheck(ActionRequest request) =>
        throw new NotImplementedException("compile.check: not implemented in the C# binding yet (tests/bdd/README.md)");
}
