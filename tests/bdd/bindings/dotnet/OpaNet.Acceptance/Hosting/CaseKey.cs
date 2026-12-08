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
/// Identifies one expanded test at run time (architecture 2.2, AD-5): the suite, the case name as written in the
/// suite, and the examples row (from 0), or <see cref="NoExamplesRow"/> for a case without <c>examples</c>.
/// </summary>
/// <param name="Suite">The suite name (the suite's <c>suite</c> key).</param>
/// <param name="Case">The case name, without the <c> [column=value, ...]</c> suffix the runtime adds to an examples row.</param>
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
            "(Smartpcr.BddSuite 0.8.1 sets Ref only when a step observer is attached to the run)");
        if (stepRef.Case.Length == 0)
        {
            throw ActionException.Failed(
                $"{action}: the step runs outside a case (phase {stepRef.Phase}); call it from beforeEach, afterEach or a case");
        }

        return From(stepRef);
    }

    /// <summary>Builds the key of the case <paramref name="stepRef"/> belongs to.</summary>
    public static CaseKey From(StepRef stepRef)
    {
        ArgumentNullException.ThrowIfNull(stepRef);
        var name = stepRef.Case;
        if (stepRef.ExamplesRow >= 0)
        {
            // The runtime names an examples row "<case name> [<column>=<value>, ...]".
            var suffix = name.IndexOf(" [", StringComparison.Ordinal);
            if (suffix > 0 && name.EndsWith(']'))
            {
                name = name[..suffix];
            }
        }

        return new CaseKey(stepRef.Suite, name, stepRef.ExamplesRow >= 0 ? stepRef.ExamplesRow : NoExamplesRow);
    }

    /// <summary>Returns <c>suite/case</c>, with <c>#row</c> appended for an examples row.</summary>
    public override string ToString() =>
        this.ExamplesRow >= 0
            ? string.Create(CultureInfo.InvariantCulture, $"{this.Suite}/{this.Case}#{this.ExamplesRow}")
            : $"{this.Suite}/{this.Case}";
}
