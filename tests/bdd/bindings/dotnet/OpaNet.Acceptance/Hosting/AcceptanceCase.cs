// -----------------------------------------------------------------------
// <copyright file="AcceptanceCase.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Hosting;

using System.Collections.Concurrent;

/// <summary>
/// The state one expanded test owns between <c>case.begin</c> and <c>case.end</c> (architecture 3.4): the resources
/// its actions start, disposed last-in first-out when it ends. Named <c>AcceptanceCase</c> because
/// <c>Bdd.Suite.Execution.CaseContext</c> is the runtime's own type (AD-3).
/// </summary>
public sealed class AcceptanceCase
{
    private readonly TimeProvider time;

    /// <summary>Initializes a new instance of the <see cref="AcceptanceCase"/> class.</summary>
    /// <param name="key">The expanded test.</param>
    /// <param name="time">The run's clock, for stop budgets and retry waits.</param>
    public AcceptanceCase(CaseKey key, TimeProvider time)
    {
        this.Key = key;
        this.time = time ?? throw new ArgumentNullException(nameof(time));
        this.Resources = new ResourceStack(time);
    }

    /// <summary>Gets the expanded test this context belongs to.</summary>
    public CaseKey Key { get; }

    /// <summary>Gets the resources the case's actions started, disposed by <c>case.end</c>.</summary>
    public ResourceStack Resources { get; }

    /// <summary>Gets named values the case's actions share (an engine by name, a server handle).</summary>
    public ConcurrentDictionary<string, object> Items { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Registers <paramref name="path"/> as a workspace of this case: <c>case.end</c> deletes it, retrying while a
    /// file in it is locked.
    /// </summary>
    /// <param name="path">The workspace directory.</param>
    /// <param name="delete">Replaces the recursive delete (tests).</param>
    /// <returns>The registered resource.</returns>
    public WorkspaceResource AddWorkspace(string path, Action<string>? delete = null)
    {
        var workspace = new WorkspaceResource(path, this.time, delete: delete);
        this.Resources.Push($"workspace {path}", workspace);
        this.Workspace = path;
        return workspace;
    }

    /// <summary>
    /// Gets the most recently added workspace, the base of the relative paths steps give (architecture 2.7), or
    /// <see langword="null"/> when the case has none.
    /// </summary>
    public string? Workspace { get; private set; }

    /// <summary>Disposes every resource of the case, newest first.</summary>
    public Task<ResourceDisposal> EndAsync() => this.Resources.DisposeAllAsync();
}
