// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.Syntax.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// Stubs generated from tests/bdd/schema/actions.catalog.yaml (regenerate after a catalog edit; replace a stub when you implement it)

namespace OpaNet.Acceptance;

using Bdd.Suite.Actions;

/// <summary>The lossless parser and the formatter (OpaNet.Syntax).</summary>
public static partial class OpaNetActions
{
    /// <summary>Parses Rego source with the lossless parser and lowers it to the AST, recording errors, AST JSON and the round trip.</summary>
    /// <remarks>
    /// <para>Action <c>syntax.parse</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>source</c> (string)</item>
    /// <item><c>path</c> (string): A workspace file to parse instead of source.</item>
    /// <item><c>regoVersion</c> (integer)(one of 0, 1, 2)</item>
    /// <item><c>jsonInclude</c> (array): locations, comments</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>ok</c>, <c>errors</c>, <c>ast</c>, <c>roundTripEqual</c>, <c>errorNodeCount</c>, <c>threw</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? SyntaxParse(ActionRequest request) =>
        throw new NotImplementedException("syntax.parse: not implemented in the C# binding yet (tests/bdd/README.md)");

    /// <summary>Formats Rego source as opa fmt does and records whether it changed and whether formatting again is a no-op.</summary>
    /// <remarks>
    /// <para>Action <c>syntax.format</c>.</para>
    /// <para>Parameters, read from <see cref="ActionRequest.Step"/>:</para>
    /// <list type="bullet">
    /// <item><c>source</c> (string)</item>
    /// <item><c>path</c> (string)</item>
    /// <item><c>regoVersion</c> (integer)(one of 1, 2)</item>
    /// <item><c>range</c> (object): { startLine, endLine } for range formatting.</item>
    /// </list>
    /// <para>Returns the value published under the step's captureAs, with <c>formatted</c>, <c>changed</c>, <c>idempotent</c>, <c>errors</c>.</para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    /// <exception cref="NotImplementedException">Always, until this action is implemented.</exception>
    public static object? SyntaxFormat(ActionRequest request) =>
        throw new NotImplementedException("syntax.format: not implemented in the C# binding yet (tests/bdd/README.md)");
}
