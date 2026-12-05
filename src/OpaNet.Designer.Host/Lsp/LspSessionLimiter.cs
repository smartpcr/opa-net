// -----------------------------------------------------------------------
// <copyright file="LspSessionLimiter.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Designer.Lsp;

/// <summary>
/// Counts open <c>/lsp</c> sessions host-wide and refuses a new one once <see cref="MaxSessions"/> are open
/// (<c>opanet_session_limit</c>, tech-spec 7.1). A slot is taken before the WebSocket upgrade and returned when the
/// session ends.
/// </summary>
internal sealed class LspSessionLimiter
{
    /// <summary>The maximum number of concurrent sessions.</summary>
    public const int MaxSessions = 16;

    private int active;

    /// <summary>Gets the number of sessions holding a slot.</summary>
    public int Active => Volatile.Read(ref this.active);

    /// <summary>Takes a slot when one is free.</summary>
    /// <returns><see langword="true"/> when a slot was taken; the caller must <see cref="Release"/> it.</returns>
    public bool TryAcquire()
    {
        while (true)
        {
            var current = Volatile.Read(ref this.active);
            if (current >= MaxSessions)
            {
                return false;
            }

            if (Interlocked.CompareExchange(ref this.active, current + 1, current) == current)
            {
                return true;
            }
        }
    }

    /// <summary>Returns a slot taken by <see cref="TryAcquire"/>.</summary>
    public void Release() => Interlocked.Decrement(ref this.active);
}
