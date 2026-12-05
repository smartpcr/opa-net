// -----------------------------------------------------------------------
// <copyright file="FeatureSnapshotTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.LanguageServer.Tests;

using System.Text.Encodings.Web;
using System.Text.Json;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.TestFixtures;

/// <summary>
/// A13: the Stage 6.2 responses at the fixture positions of the <c>features</c> workspace (a valid file, a file with
/// a broken rule and a library) equal the committed snapshots <c>Snapshots/features/&lt;method&gt;.json</c>, reviewed
/// before commit; the test never rewrites them. Each line of a snapshot is one request and its complete response.
/// </summary>
[TestClass]
public sealed class FeatureSnapshotTests
{
    private const string WorkspaceId = "features";

    // A position is right after the first occurrence of the marker in the file.
    private static readonly (string File, string Marker)[] CompletionCases =
        [("valid.rego", "count(input.user."), ("valid.rego", "teams := conc"), ("broken.rego", "> lim")];

    private static readonly (string File, string Marker)[] HoverCases =
        [("valid.rego", "allow"), ("valid.rego", "input.user.ro"), ("valid.rego", "cou"), ("valid.rego", "> add_u"), ("broken.rego", "> lim"), ("broken.rego", "deny if {\n\tx")];

    private static readonly (string File, string Marker)[] SignatureHelpCases =
        [("valid.rego", "add_up(1, "), ("valid.rego", "concat(\",\","), ("broken.rego", "count(input.user.te"), ("broken.rego", "limit  :=  3")];

    private static readonly string[] Files = ["valid.rego", "broken.rego"];

    private static readonly JsonSerializerOptions Json = new(LspJson.Options) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [TestMethod]
    public async Task Completion_MatchesTheSnapshot() =>
        await AssertSnapshotAsync("completion", CompletionCases.Select(c => Case("textDocument/completion", c.File, c.Marker)));

    [TestMethod]
    public async Task Hover_MatchesTheSnapshot() =>
        await AssertSnapshotAsync("hover", HoverCases.Select(c => Case("textDocument/hover", c.File, c.Marker)));

    [TestMethod]
    public async Task SignatureHelp_MatchesTheSnapshot() =>
        await AssertSnapshotAsync("signatureHelp", SignatureHelpCases.Select(c => Case("textDocument/signatureHelp", c.File, c.Marker)));

    [TestMethod]
    public async Task Formatting_MatchesTheSnapshot() =>
        await AssertSnapshotAsync(
            "formatting",
            [
                .. Files.Select(f => new SnapshotCase(f, "document", "textDocument/formatting", new DocumentFormattingParams(Document(f)))),
                .. new[] { ("valid.rego", 12), ("broken.rego", 6) }.Select(r => new SnapshotCase(
                    r.Item1,
                    $"line {r.Item2}",
                    "textDocument/rangeFormatting",
                    new DocumentRangeFormattingParams(Document(r.Item1), new Rego.LanguageServer.Protocol.Range(new Position(r.Item2, 0), new Position(r.Item2 + 1, 0))))),
            ]);

    [TestMethod]
    public async Task DocumentSymbol_MatchesTheSnapshot() =>
        await AssertSnapshotAsync("documentSymbol", Files.Select(f => new SnapshotCase(f, "document", "textDocument/documentSymbol", new DocumentSymbolParams(Document(f)))));

    [TestMethod]
    public async Task SchemaTree_MatchesTheSnapshot() =>
        await AssertSnapshotAsync("schemaTree", [new SnapshotCase(string.Empty, WorkspaceId, "rego/schemaTree", new SchemaTreeParams(WorkspaceId))]);

    private static async Task AssertSnapshotAsync(string name, IEnumerable<SnapshotCase> cases)
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync(WorkspaceId);
        foreach (var (uri, text) in FixtureWorkspaceLoader.Files(WorkspaceId).Where(f => f.Uri.EndsWith(".rego", StringComparison.Ordinal)))
        {
            await harness.OpenAsync(uri, text);
        }

        var lines = new List<string>();
        foreach (var c in cases)
        {
            var result = await harness.RequestAsync<JsonElement>(c.Method, c.Params);
            lines.Add(JsonSerializer.Serialize(new { file = c.File, at = c.At, result }, Json));
        }

        harness.Logs.Should().BeEmpty();
        var actual = "[\n" + string.Join(",\n", lines) + "\n]\n";
        SnapshotAssert.MatchesEmbedded(typeof(FeatureSnapshotTests).Assembly, $"Snapshots/features/{name}.json", actual);
    }

    private static SnapshotCase Case(string method, string file, string marker)
    {
        var text = FixtureWorkspaceLoader.Files(WorkspaceId).Single(f => f.Uri == FixtureWorkspaceLoader.UriOf(WorkspaceId, file)).Text;
        var offset = text.IndexOf(marker, StringComparison.Ordinal);
        offset.Should().BeGreaterThanOrEqualTo(0, $"'{marker}' is in {file}");
        var end = offset + marker.Length;
        var position = new Position(text[..end].Count(c => c == '\n'), end - (text.LastIndexOf('\n', end - 1) + 1));
        return new SnapshotCase(file, $"after '{marker}'", method, new TextDocumentPositionParams(Document(file), position));
    }

    private static TextDocumentIdentifier Document(string file) => new(FixtureWorkspaceLoader.UriOf(WorkspaceId, file));

    private sealed record SnapshotCase(string File, string At, string Method, object Params);
}
