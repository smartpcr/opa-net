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
}
