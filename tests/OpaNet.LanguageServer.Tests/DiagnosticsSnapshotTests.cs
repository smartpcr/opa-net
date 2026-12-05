// -----------------------------------------------------------------------
// <copyright file="DiagnosticsSnapshotTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.LanguageServer.Tests;

using System.Text.Json;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.LanguageServer;
using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.TestFixtures;

/// <summary>
/// A13: the diagnostics published for a fixture workspace equal the committed snapshot
/// (<c>Snapshots/diagnostics/&lt;workspace&gt;.json</c>, reviewed before commit; the test never rewrites it).
/// </summary>
[TestClass]
public sealed class DiagnosticsSnapshotTests
{
    [TestMethod]
    [DataRow("broken-and-valid")]
    public async Task OpeningEveryFile_PublishesTheSnapshotDiagnostics(string workspaceId)
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync(workspaceId);
        var modules = FixtureWorkspaceLoader.Files(workspaceId).Where(f => f.Uri.EndsWith(".rego", StringComparison.Ordinal)).ToList();
        modules.Should().NotBeEmpty();

        var latest = new SortedDictionary<string, PublishDiagnosticsParams>(StringComparer.Ordinal);
        foreach (var (uri, text) in modules)
        {
            await harness.OpenAsync(uri, text);
            var syntax = await harness.NextDiagnosticsAsync();
            syntax.Uri.Should().Be(uri);
        }

        harness.Scheduler.Advance(LanguageServerOptions.DefaultCompileDebounce);
        for (var i = 0; i < modules.Count; i++)
        {
            var published = await harness.NextDiagnosticsAsync();
            latest[published.Uri] = published;
        }

        harness.Scheduler.Pending.Should().Be(0);
        harness.Logs.Should().BeEmpty();
        var actual = JsonSerializer.Serialize(latest.Values, LspJson.Create(writeIndented: true)) + "\n";
        SnapshotAssert.MatchesEmbedded(typeof(DiagnosticsSnapshotTests).Assembly, $"Snapshots/diagnostics/{workspaceId}.json", actual);
    }
}
