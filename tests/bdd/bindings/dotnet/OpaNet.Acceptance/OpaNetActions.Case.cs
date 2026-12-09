// -----------------------------------------------------------------------
// <copyright file="OpaNetActions.Case.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance;

using Bdd.Suite.Actions;
using Bdd.Suite.Model;
using OpaNet.Acceptance.Hosting;

/// <summary>Per-case lifecycle: every suite runs <c>case.begin</c> in <c>beforeEach</c> and <c>case.end</c> in <c>afterEach</c>.</summary>
public static partial class OpaNetActions
{
    /// <summary>Creates the context of the case the step belongs to and records it in the executed-test journal.</summary>
    /// <remarks>
    /// <para>Action <c>case.begin</c>. No parameters.</para>
    /// <para>Returns the value published under the step's captureAs, with <c>case</c>: the case key, <c>suite/case</c> or <c>suite/case#row</c>.</para>
    /// <para>
    /// Fails when the case has already begun, or when the runtime gives the step no <see cref="ActionRequest.Ref"/>
    /// (D-18: generated MSTest runs get it from <c>ObservedSuiteRun</c>'s step observer, <c>suiterun</c> from <c>--events</c>).
    /// </para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    public static object? CaseBegin(ActionRequest request) => Invoke(request, () =>
    {
        var run = AcceptanceRun.Of(request);
        var key = CaseKey.From(request);
        run.Begin(key);
        var capture = new OrderedMap();
        capture.Set("case", key.ToString());
        return capture;
    });

    /// <summary>Disposes every resource the case started, newest first, and removes its context.</summary>
    /// <remarks>
    /// <para>Action <c>case.end</c>. No parameters.</para>
    /// <para>Returns the value published under the step's captureAs, with <c>disposed</c> and <c>leaks</c>.</para>
    /// <para>
    /// Fails, after disposing everything it can, when a resource threw, missed its stop budget or still runs; the
    /// message names every leak (HC-11) and the exception's detail is the capture.
    /// </para>
    /// </remarks>
    /// <param name="request">The step being run.</param>
    /// <returns>The value published under the step's captureAs.</returns>
    public static object? CaseEnd(ActionRequest request) => Invoke(request, () =>
    {
        var run = AcceptanceRun.Of(request);
        var key = CaseKey.From(request);

        // Handlers run on a runtime worker thread with no synchronization context, so blocking here cannot deadlock.
        var result = run.EndAsync(key).GetAwaiter().GetResult();
        var capture = new OrderedMap();
        capture.Set("disposed", (long)result.Disposed);
        capture.Set("leaks", result.Leaks.Select(leak => (object?)leak.Name).ToList());
        if (result.Leaks.Count > 0)
        {
            var names = string.Join("; ", result.Leaks.Select(leak => $"{leak.Name} ({leak.Reason})"));
            throw ActionException.Failed($"case.end: {key}: {result.Leaks.Count} resource(s) leaked: {names}").WithDetail(capture);
        }

        return capture;
    });
}
