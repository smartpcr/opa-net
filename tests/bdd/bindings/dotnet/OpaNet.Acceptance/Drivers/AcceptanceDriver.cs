// -----------------------------------------------------------------------
// <copyright file="AcceptanceDriver.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Support;

/// <summary>
/// Base of the drivers that do the work behind the <c>OpaNetActions</c> handlers (AD-13). A handler stays thin:
/// it reads its parameters with <see cref="StepReader.For(Bdd.Suite.Actions.ActionRequest, string?)"/>, calls a
/// driver built with the case's <see cref="AcceptanceCase"/> and <see cref="ServiceSeams"/>, and returns the
/// driver's <see cref="CaptureBuilder.Build"/>. Because a driver takes no <c>ActionRequest</c> plumbing beyond the
/// <see cref="StepReader"/>, it is unit-testable with a fake request and the default seams.
/// </summary>
public abstract class AcceptanceDriver
{
    /// <summary>Initializes a new instance of the <see cref="AcceptanceDriver"/> class.</summary>
    /// <param name="context">The case the driver works for.</param>
    /// <param name="seams">The deterministic services the driver hands the product.</param>
    protected AcceptanceDriver(AcceptanceCase context, ServiceSeams seams)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(seams);
        this.Case = context;
        this.Seams = seams;
    }

    /// <summary>Gets the case the driver works for; its resources are released at <c>case.end</c>.</summary>
    public AcceptanceCase Case { get; }

    /// <summary>Gets the deterministic services.</summary>
    public ServiceSeams Seams { get; }

    /// <summary>
    /// Resolves a path a step gives: an absolute path as is, a relative one against the case's most recent workspace
    /// (<see cref="AcceptanceCase.Workspace"/>).
    /// </summary>
    /// <param name="step">The step, for the error message.</param>
    /// <param name="name">The parameter the path came from.</param>
    /// <param name="path">The path.</param>
    /// <returns>The full path.</returns>
    /// <exception cref="Bdd.Suite.Actions.ActionException">The path is relative and the case has no workspace.</exception>
    protected string ResolvePath(StepReader step, string name, string path)
    {
        ArgumentNullException.ThrowIfNull(step);
        if (Path.IsPathRooted(path))
        {
            return path;
        }

        var workspace = this.Case.Workspace
            ?? throw step.Fail($"parameter '{name}' is the relative path '{path}', but the case has no fixture.workspace");
        return Path.GetFullPath(Path.Combine(workspace, path));
    }

    /// <summary>
    /// Reads a <c>regoVersion</c> parameter: 1 or 2, defaulting to the product's V2. Rego v0 fails the step: OpaNet
    /// parses v1 and v2 only.
    /// </summary>
    /// <param name="step">The step.</param>
    /// <returns>1 or 2.</returns>
    protected static int RegoVersion(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return step.Int32("regoVersion") switch
        {
            null => 2,
            1 => 1,
            2 => 2,
            var other => throw step.Fail($"parameter 'regoVersion' is {other}; OpaNet parses Rego v1 and v2 only"),
        };
    }
}
