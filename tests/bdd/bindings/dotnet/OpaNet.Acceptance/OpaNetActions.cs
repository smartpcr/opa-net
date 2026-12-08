// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance;

using System.Collections.Frozen;
using Bdd.Suite.Actions;

/// <summary>The handlers of the actions tests/bdd/schema/actions.catalog.yaml declares, one partial file per group.</summary>
public static partial class OpaNetActions
{
    /// <summary>
    /// Gets the actions whose handlers are implemented; every other handler is still a stub that throws
    /// <see cref="NotImplementedException"/>. The activation guard reads it to refuse an <c>active</c> case that
    /// reaches a stub.
    /// </summary>
    public static IReadOnlySet<string> Implemented { get; } = new[]
    {
        "case.begin",
        "case.end",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// Runs <paramref name="body"/>, turning an unexpected exception into a failed step whose message names the
    /// action, so the runtime's report says which action broke and why.
    /// </summary>
    private static object? Invoke(ActionRequest request, Func<object?> body)
    {
        try
        {
            return body();
        }
        catch (ActionException)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw ActionException.Failed($"{request.Action}: {exception.GetType().Name}: {exception.Message}");
        }
    }
}
