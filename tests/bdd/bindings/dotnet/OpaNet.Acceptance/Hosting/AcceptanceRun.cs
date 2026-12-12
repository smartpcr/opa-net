// -----------------------------------------------------------------------
// <copyright file="AcceptanceRun.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Hosting;

using System.Collections.Concurrent;
using Bdd.Suite.Actions;
using OpaNet.TestFixtures;

/// <summary>
/// The state of one suite run (architecture 3.4): created by <see cref="OpaNetExtension"/>'s <c>Start</c>, handed back
/// to every handler as <see cref="ActionRequest.State"/>, and holding one <see cref="AcceptanceCase"/> per expanded
/// test between its <c>case.begin</c> and <c>case.end</c>.
/// </summary>
public sealed class AcceptanceRun
{
    /// <summary>The environment variable that roots the file-system sandbox of <c>fs.*</c> and <c>fixture.*</c>.</summary>
    public const string FsRootVariable = "OPANET_E2E_FS_ROOT";

    /// <summary>
    /// The environment variable naming the folder <c>dotnet publish src/OpaNet.Designer.Host</c> wrote, for
    /// <c>host.start mode: process</c>; the <c>acceptance-process</c> job sets it (Stage 6.8).
    /// </summary>
    public const string DesignerHostDirVariable = "OPANET_DESIGNER_HOST_DIR";

    /// <summary>The published-host folder, relative to the repository root, when <see cref="DesignerHostDirVariable"/> is unset.</summary>
    public const string DefaultDesignerHostDir = "artifacts/designer-host";

    /// <summary>The file that marks the repository root.</summary>
    public const string RootMarker = "OpaNet.sln";

    /// <summary>Initializes a new instance of the <see cref="AcceptanceRun"/> class.</summary>
    /// <param name="repoRoot">The repository root.</param>
    /// <param name="packagesDir">The folder holding the packed <c>.nupkg</c> files.</param>
    /// <param name="fsRoot">The file-system sandbox root, or <see langword="null"/> when unrestricted.</param>
    /// <param name="journal">The executed-test journal, or <see langword="null"/> when none is written.</param>
    /// <param name="time">The run's clock; <see cref="TimeProvider.System"/> by default.</param>
    /// <param name="designerHostDir">The published designer host folder; <see cref="DefaultDesignerHostDir"/> under <paramref name="repoRoot"/> by default.</param>
    public AcceptanceRun(string repoRoot, string packagesDir, string? fsRoot = null, ExecutionJournal? journal = null, TimeProvider? time = null, string? designerHostDir = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(repoRoot);
        ArgumentException.ThrowIfNullOrEmpty(packagesDir);
        this.RepoRoot = repoRoot;
        this.PackagesDir = packagesDir;
        this.FsRoot = fsRoot;
        this.Journal = journal;
        this.Time = time ?? TimeProvider.System;
        this.DesignerHostDir = string.IsNullOrEmpty(designerHostDir) ? Path.GetFullPath(Path.Combine(repoRoot, DefaultDesignerHostDir)) : designerHostDir;
    }

    /// <summary>Gets the repository root (the folder holding <see cref="RootMarker"/>).</summary>
    public string RepoRoot { get; }

    /// <summary>Gets the folder holding the packed <c>.nupkg</c> files (<c>--packages-dir</c>, default <c>packages</c>).</summary>
    public string PackagesDir { get; }

    /// <summary>
    /// Gets the folder holding the published <c>OpaNet.Designer.Host.dll</c> (<see cref="DesignerHostDirVariable"/>,
    /// default <see cref="DefaultDesignerHostDir"/>); it may not exist, so its consumer checks before it starts a process.
    /// </summary>
    public string DesignerHostDir { get; }

    /// <summary>Gets the file-system sandbox root (<see cref="FsRootVariable"/>), or <see langword="null"/>.</summary>
    public string? FsRoot { get; }

    /// <summary>Gets the executed-test journal, or <see langword="null"/> when <see cref="ExecutionJournal.Variable"/> is unset.</summary>
    public ExecutionJournal? Journal { get; }

    /// <summary>Gets the run's clock.</summary>
    public TimeProvider Time { get; }

    /// <summary>Gets the live case contexts, one per expanded test between <c>case.begin</c> and <c>case.end</c>.</summary>
    public ConcurrentDictionary<CaseKey, AcceptanceCase> Cases { get; } = new();

    /// <summary>
    /// Starts a run from the extension's option values and the environment. Relative values of <c>--packages-dir</c>
    /// (<c>BDD_SUITE_OPTION_PACKAGES_DIR</c>), <see cref="DesignerHostDirVariable"/>, <see cref="FsRootVariable"/> and
    /// <see cref="ExecutionJournal.Variable"/> are resolved against the repository root, never the process working
    /// directory (which is <c>bin/&lt;cfg&gt;/net10.0</c> under <c>dotnet test</c>).
    /// </summary>
    /// <param name="options">The option values by flag, such as <c>--packages-dir</c>.</param>
    /// <param name="environment">Reads an environment variable.</param>
    /// <param name="startDirectory">Where the search for the repository root starts.</param>
    public static AcceptanceRun Start(IReadOnlyDictionary<string, string> options, Func<string, string?> environment, string startDirectory)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(environment);
        var root = FindRepositoryRoot(startDirectory);
        var packages = options.TryGetValue(OpaNetExtension.PackagesDirOption, out var value) && !string.IsNullOrWhiteSpace(value)
            ? Path.GetFullPath(value, root)
            : Path.Combine(root, "packages");
        var fsRoot = environment(FsRootVariable)?.Trim();
        var designerHost = environment(DesignerHostDirVariable)?.Trim();
        return new AcceptanceRun(
            root,
            packages,
            string.IsNullOrEmpty(fsRoot) ? null : Path.GetFullPath(fsRoot, root),
            ExecutionJournal.FromEnvironment(environment, root),
            designerHostDir: string.IsNullOrEmpty(designerHost) ? null : Path.GetFullPath(designerHost, root));
    }

    /// <summary>
    /// Finds the nearest folder at or above <paramref name="startDirectory"/>, or else the current directory, that
    /// holds <see cref="RootMarker"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">No folder above either does.</exception>
    public static string FindRepositoryRoot(string startDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(startDirectory);
        foreach (var start in new[] { startDirectory, Environment.CurrentDirectory })
        {
            for (var folder = new DirectoryInfo(Path.GetFullPath(start)); folder is not null; folder = folder.Parent)
            {
                if (File.Exists(Path.Combine(folder.FullName, RootMarker)))
                {
                    return folder.FullName;
                }
            }
        }

        throw new InvalidOperationException($"no {RootMarker} at or above {startDirectory}; run the suites from the OpaNet repository");
    }

    /// <summary>Gets the run a handler belongs to from <see cref="ActionRequest.State"/>.</summary>
    /// <exception cref="ActionException">The runtime did not hand the run back.</exception>
    public static AcceptanceRun Of(ActionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.State as AcceptanceRun ?? throw ActionException.Failed(
            $"{request.Action}: ActionRequest.State is {request.State?.GetType().Name ?? "null"}, not the AcceptanceRun OpaNetExtension.Start returned");
    }

    /// <summary>Creates the context of <paramref name="key"/> and records it in the journal.</summary>
    /// <exception cref="ActionException">The case has already begun.</exception>
    public AcceptanceCase Begin(CaseKey key)
    {
        var context = new AcceptanceCase(key, this.Time);
        if (!this.Cases.TryAdd(key, context))
        {
            throw ActionException.Failed($"case.begin: case {key} has already begun; every case.begin needs its case.end");
        }

        this.Journal?.Append(key);
        return context;
    }

    /// <summary>Gets the live context of the case the request's step belongs to.</summary>
    /// <exception cref="ActionException">The case has no context.</exception>
    public AcceptanceCase For(ActionRequest request)
    {
        var key = CaseKey.From(request);
        return this.Cases.TryGetValue(key, out var context)
            ? context
            : throw ActionException.Failed($"{request.Action}: no active case: no case.begin for {key}");
    }

    /// <summary>
    /// Creates a fresh workspace folder for <paramref name="context"/> under <see cref="FsRoot"/> when it is set, or
    /// else under the shared <see cref="TempDirFixture"/> root, and registers it with the case so <c>case.end</c>
    /// deletes it (F-11, F-13).
    /// </summary>
    /// <returns>The workspace; its <see cref="TempDirFixture.Path"/> is the case's working folder.</returns>
    /// <exception cref="ActionException">
    /// The case's cleanup has begun, so it cannot own the workspace; the directory is deleted before this throws.
    /// </exception>
    public TempDirFixture CreateWorkspace(AcceptanceCase context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var workspace = this.FsRoot is null ? new TempDirFixture() : new TempDirFixture(this.FsRoot);
        try
        {
            context.AddWorkspace(workspace.Path);
        }
        catch (InvalidOperationException refused)
        {
            // The stack refused the workspace (cleanup began, even concurrently), so nothing else will delete it.
            workspace.Dispose();
            throw ActionException.Failed($"{context.Key}: workspace not created: {refused.Message}");
        }
        catch
        {
            workspace.Dispose();
            throw;
        }

        return workspace;
    }

    /// <summary>Removes the context of <paramref name="key"/> and disposes its resources, newest first.</summary>
    /// <exception cref="ActionException">The case has no context.</exception>
    public Task<ResourceDisposal> EndAsync(CaseKey key) =>
        this.Cases.TryRemove(key, out var context)
            ? context.EndAsync()
            : throw ActionException.Failed($"case.end: no active case: no case.begin for {key}");
}
