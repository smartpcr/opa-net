// -----------------------------------------------------------------------
// <copyright file="CaseIdentityObserver.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.MsTest;

using Bdd.Suite.Actions;
using Bdd.Suite.Execution;
using Bdd.Suite.Tracing;

/// <summary>
/// The step observer <see cref="ObservedSuiteRun"/> attaches to every generated run (D-18). Smartpcr.BddSuite 0.8.1
/// builds a <see cref="StepRef"/>, and so sets <see cref="ActionRequest.Ref"/>, only when
/// <see cref="RunOptions.Observer"/> implements <see cref="IStepObserver"/>; that reference is how <c>case.begin</c>
/// identifies its case (AD-5). The observer only has to be there: it records nothing, and the run's trace stays
/// exactly what <c>BddSuiteRun</c> would write.
/// </summary>
public sealed class CaseIdentityObserver : IRunObserver, IStepObserver
{
    /// <inheritdoc/>
    public void CaseStarted(string suite, string caseName)
    {
    }

    /// <inheritdoc/>
    public void CaseFinished(string suite, CaseResult result)
    {
    }

    /// <inheritdoc/>
    public void Entry(TraceEntry entry)
    {
    }

    /// <inheritdoc/>
    public void StepStarted(StepRef step, DateTimeOffset at)
    {
    }

    /// <inheritdoc/>
    public void StepFinished(StepResult result)
    {
    }

    /// <inheritdoc/>
    public void Note(StepRef step, string text, DateTimeOffset at)
    {
    }
}
