// -----------------------------------------------------------------------
// <copyright file="FuzzDriver.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.Globalization;
using Bdd.Suite.Model;
using OpaNet.Acceptance.Hosting;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;

/// <summary>
/// <c>fuzz.run</c> over <c>OpaNet.Fuzz</c>, reached only through <see cref="IProductHost.RunFuzz"/> (Stage 6.3). A seeded
/// run reads <c>testdata/fuzz/&lt;target&gt;/seeds.txt</c> under the run's repository root when it exists (otherwise the
/// target's generator runs alone); <c>replay: true</c> runs each file of <c>testdata/fuzz/&lt;target&gt;/regressions/</c>
/// except <c>*.meta.json</c>, in ordinal name order, through every registered target (Stage 6.4). <c>hostApi</c> fuzzes
/// the designer host the case started; its replay starts a default <c>testServer</c> host for the step when the case has
/// none. Each
/// finding's input bytes are saved to <c>TestResults/fuzz/&lt;target&gt;/</c> in the case's workspace, when it has one.
/// </summary>
public sealed class FuzzDriver : AcceptanceDriver
{
    /// <summary>The <c>hostApi</c> target, the one that needs the case's designer host.</summary>
    public const string HostApiTarget = "hostApi";

    private readonly string repoRoot;
    private readonly IProductHost product;

    /// <summary>Initializes a new instance of the <see cref="FuzzDriver"/> class.</summary>
    /// <param name="context">The case.</param>
    /// <param name="seams">The deterministic services.</param>
    /// <param name="repoRoot">The repository root the seeds and regression inputs are read from (<see cref="AcceptanceRun.RepoRoot"/>).</param>
    /// <param name="product">The product; <see cref="ProductLoadContext.Host"/> when <see langword="null"/>.</param>
    public FuzzDriver(AcceptanceCase context, ServiceSeams seams, string repoRoot, IProductHost? product = null)
        : base(context, seams)
    {
        ArgumentException.ThrowIfNullOrEmpty(repoRoot);
        this.repoRoot = repoRoot;
        this.product = product ?? ProductLoadContext.Host;
    }

    /// <summary>Gets the folder, relative to a workspace, that a target's findings are saved in.</summary>
    /// <param name="target">The target name.</param>
    public static string FindingsFolder(string target) => Path.Combine("TestResults", "fuzz", target);

    /// <summary>Runs <c>fuzz.run</c>.</summary>
    /// <param name="step">The step.</param>
    /// <returns>The capture: <c>iterations, crashes, timeouts, findings, inputSha256</c>.</returns>
    public OrderedMap Run(StepReader step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var target = step.RequiredText("target");
        var seed = step.Int32("seed") ?? 42;
        var replay = step.Bool("replay") ?? false;
        var budget = step.Int32("budget");
        if (budget is null && !replay)
        {
            throw step.Fail("give 'budget' or 'replay: true'");
        }

        if (budget < 0)
        {
            throw step.Fail($"parameter 'budget' is {budget}, expected 0 or more");
        }

        var root = RepoPath.Resolve(this.repoRoot, $"testdata/fuzz/{target}");
        var seeds = Path.Combine(root, "seeds.txt");
        var replayFiles = replay ? ReplayFiles(Path.Combine(root, "regressions")) : null;

        IProductDesignerHost? replayHost = null;
        using var host = target == HostApiTarget ? this.HostClient(step, replay, out replayHost) : null;
        FuzzRunOutcome outcome;
        try
        {
            outcome = this.product.RunFuzz(new FuzzRunSpec(target, seed, budget ?? 0, File.Exists(seeds) ? seeds : null, replayFiles, host, step.Request.Cancellation));
        }
        finally
        {
            replayHost?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        if (outcome.Error is { } error)
        {
            throw step.Fail($"target '{target}': {error}");
        }

        var findings = outcome.Findings.Select(f =>
        {
            var finding = new OrderedMap();
            finding.Set("iteration", (long)f.Iteration);
            finding.Set("kind", f.Kind);
            finding.Set("exceptionType", f.ExceptionType);
            finding.Set("message", f.Message);
            finding.Set("input", f.Input);
            finding.Set("saved", this.Save(target, replay ? "replay" : $"seed{seed}", f));
            return (object?)finding;
        }).ToList();

        return CaptureBuilder.For(step.Action)
            .Set("iterations", (long)outcome.Iterations)
            .Set("crashes", (long)outcome.Crashes)
            .Set("timeouts", (long)outcome.Timeouts)
            .Set("findings", findings)
            .Set("inputSha256", outcome.InputSha256)
            .Build();
    }

    private static IReadOnlyList<string> ReplayFiles(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        return Directory.EnumerateFiles(folder)
            .Where(f => !f.EndsWith(".meta.json", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal)
            .ToArray();
    }

    // A seeded hostApi run fuzzes the host the case started; a replay without one (FUZ-017 lists hostApi with no
    // host.start) runs against a default testServer host started for the step alone.
    private HttpClient HostClient(StepReader step, bool replay, out IProductDesignerHost? replayHost)
    {
        replayHost = null;
        if (this.Case.Items.TryGetValue(HostDriver.ItemKey, out var item) && item is HostEntry entry)
        {
            return entry.CreateClient();
        }

        if (!replay)
        {
            throw step.Fail($"target '{HostApiTarget}' needs a designer host: run host.start mode: testServer first");
        }

        replayHost = this.product.StartDesignerHost(new DesignerHostSpec(new Dictionary<string, string?>(StringComparer.Ordinal), this.Seams));
        return replayHost.CreateClient();
    }

    private string? Save(string target, string run, FuzzRunFinding finding)
    {
        if (this.Case.Workspace is not { } workspace)
        {
            return null;
        }

        var folder = Path.Combine(workspace, FindingsFolder(target));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"{run}-iter{finding.Iteration}.input"));
        File.WriteAllBytes(path, finding.InputBytes);
        return path;
    }
}
