// -----------------------------------------------------------------------
// <copyright file="SnapshotAssert.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.TestFixtures;

using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// Compares produced text against a committed snapshot. Snapshots are committed files compiled into the
/// test assembly as embedded resources; the gate only compares and never rewrites them (architecture.md 9.3).
/// Line endings are normalized to <c>\n</c> so a snapshot checked out with CRLF on Windows still matches.
/// </summary>
public static class SnapshotAssert
{
    /// <summary>
    /// Fails unless <paramref name="actual"/> equals the embedded snapshot <paramref name="resourceName"/>
    /// in <paramref name="assembly"/>, modulo line endings.
    /// </summary>
    public static void MatchesEmbedded(Assembly assembly, string resourceName, string actual)
    {
        var expected = EmbeddedResources.ReadText(assembly, resourceName);
        Matches(expected, actual, resourceName);
    }

    /// <summary>
    /// Fails unless <paramref name="actual"/> equals <paramref name="expected"/>, modulo line endings.
    /// The failure message names <paramref name="snapshotName"/> and the first differing line.
    /// </summary>
    public static void Matches(string expected, string actual, string snapshotName)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);

        var expectedLines = Normalize(expected).Split('\n');
        var actualLines = Normalize(actual).Split('\n');
        var count = Math.Max(expectedLines.Length, actualLines.Length);
        for (var i = 0; i < count; i++)
        {
            var e = i < expectedLines.Length ? expectedLines[i] : "<end of snapshot>";
            var a = i < actualLines.Length ? actualLines[i] : "<end of output>";
            if (!string.Equals(e, a, StringComparison.Ordinal))
            {
                throw new AssertFailedException(
                    $"Snapshot '{snapshotName}' differs at line {i + 1}.{Environment.NewLine}" +
                    $"  expected: {e}{Environment.NewLine}" +
                    $"  actual:   {a}");
            }
        }
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);
}
