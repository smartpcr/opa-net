// -----------------------------------------------------------------------
// <copyright file="CaseKey.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Hosting;

using System.Globalization;
using Bdd.Suite.Actions;
using Bdd.Suite.Tracing;

/// <summary>
/// Identifies one expanded test at run time (architecture 2.2, AD-5): the suite, the expanded case name, and the
/// examples row (from 0), or <see cref="NoExamplesRow"/> for a case without <c>examples</c>.
/// </summary>
/// <param name="Suite">The suite name (the suite's <c>suite</c> key).</param>
/// <param name="Case">
/// The expanded case name exactly as the runtime reports it: the authored name, plus the <c> [column=value, ...]</c>
/// suffix the runtime appends to an examples row. It is never truncated, so two cases whose authored names differ
/// only in brackets keep distinct keys. <c>Bdd.Suite.Execution.SuiteExpansion.Cases</c> reproduces the same names
/// from a suite document.
/// </param>
/// <param name="ExamplesRow">The examples row from 0, or <see cref="NoExamplesRow"/>.</param>
public readonly record struct CaseKey(string Suite, string Case, int ExamplesRow)
{
    /// <summary>The <see cref="ExamplesRow"/> of a case without <c>examples</c>, as <see cref="StepRef.ExamplesRow"/> reports it.</summary>
    public const int NoExamplesRow = -1;

    /// <summary>Gets the examples row, or <see langword="null"/> for a case without <c>examples</c> (the journal's <c>row</c>).</summary>
    public int? Row => this.ExamplesRow >= 0 ? this.ExamplesRow : null;

    /// <summary>Reads the key of the case a step belongs to from <see cref="ActionRequest.Ref"/>.</summary>
    /// <exception cref="ActionException">The request carries no step reference, or the step does not belong to a case.</exception>
    public static CaseKey From(ActionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var action = request.Action.Length > 0 ? request.Action : "case";
        var stepRef = request.Ref ?? throw ActionException.Failed(
            $"{action}: the runtime gave this step no ActionRequest.Ref, so its case cannot be identified " +
            "(D-18: Smartpcr.BddSuite 0.8.1 sets Ref only when a step observer is attached to the run; generated MSTest " +
            "runs attach one through ObservedSuiteRun, suiterun through --events)");
        if (stepRef.Case.Length == 0)
        {
            throw ActionException.Failed(
                $"{action}: the step runs outside a case (phase {stepRef.Phase}); call it from beforeEach, afterEach or a case");
        }

        return From(stepRef);
    }

    /// <summary>
    /// Builds the key of the case <paramref name="stepRef"/> belongs to. <see cref="StepRef.Case"/> is kept exactly as
    /// the runtime reports it; nothing is parsed out of it, because an authored name and an examples value may both
    /// contain brackets.
    /// </summary>
    public static CaseKey From(StepRef stepRef)
    {
        ArgumentNullException.ThrowIfNull(stepRef);
        return new CaseKey(stepRef.Suite, stepRef.Case, stepRef.ExamplesRow >= 0 ? stepRef.ExamplesRow : NoExamplesRow);
    }

    /// <summary>Returns <c>suite/case</c>, with <c>#row</c> appended for an examples row.</summary>
    public override string ToString() =>
        this.ExamplesRow >= 0
            ? string.Create(CultureInfo.InvariantCulture, $"{this.Suite}/{this.Case}#{this.ExamplesRow}")
            : $"{this.Suite}/{this.Case}";
}
