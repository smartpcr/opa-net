// -----------------------------------------------------------------------
// <copyright file="IntelliSenseTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.LanguageServer.Tests;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.LanguageServer.Analysis;
using OpaNet.Rego.LanguageServer.Protocol;
using OpaNet.Rego.Syntax;
using StreamJsonRpc;
using StreamJsonRpc.Protocol;

/// <summary>Stage 6.2: completion, formatting and document symbols over the session (in-process).</summary>
[TestClass]
public sealed class IntelliSenseTests
{
    private const string Uri = "file:///workspace/test/policy.rego";

    [TestMethod]
    public async Task Completion_OffersOnlyBuiltinsOfTheSupportedProfile()
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync();
        const string Text = "package p\n\nx := cry\n\ny := co\n";
        await harness.OpenAsync(Uri, Text);

        var crypto = await CompleteAsync(harness, Text, "cry");
        var co = await CompleteAsync(harness, Text, "co");

        crypto.Items.Should().NotContain(i => i.Label.StartsWith("crypto.", StringComparison.Ordinal));
        co.Items.Select(i => i.Label).Should().Contain(["count", "concat", "contains"]);
        co.Items.Should().OnlyContain(i => i.Label.StartsWith("co", StringComparison.Ordinal));
        var count = co.Items.Single(i => i.Label == "count");
        count.Kind.Should().Be(CompletionItemKind.Function);
        count.TextEdit.Range.Should().Be(new Rego.LanguageServer.Protocol.Range(new Position(4, 5), new Position(4, 7)), "the edit replaces the typed prefix");
    }

    [TestMethod]
    public async Task Completion_WithTheFullProfile_OffersCryptoBuiltins()
    {
        // Control for the test above: the filter is the session's profile, not the completion code.
        await using var harness = LspTestHarness.Create(capabilities: Capabilities.Opa_1_23_0);
        await harness.InitializeAsync();
        const string Text = "package p\n\nx := cry\n";
        await harness.OpenAsync(Uri, Text);

        var crypto = await CompleteAsync(harness, Text, "cry");

        crypto.Items.Select(i => i.Label).Should().Contain("crypto.sha256");
    }

    [TestMethod]
    public async Task Completion_OffersInputPathsFromTheSchema()
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync("intellisense");
        const string Text = "package p\n\na if input.us\n\nb if input.user.\n";
        await harness.OpenAsync(Uri, Text);

        var user = await CompleteAsync(harness, Text, "input.us");
        var role = await CompleteAsync(harness, Text, "input.user.");

        user.Items.Should().ContainSingle(i => i.Kind == CompletionItemKind.Field).Which.Label.Should().Be("user");
        user.Items.Single(i => i.Label == "user").TextEdit.Range.Start.Should().Be(new Position(2, 11), "only the segment is replaced");
        var roleItem = role.Items.Should().ContainSingle(i => i.Label == "role").Subject;
        roleItem.Detail.Should().Be("string");
        role.Items.Where(i => i.Kind == CompletionItemKind.Field).Select(i => i.Label).Should().Equal("role", "teams");
    }

    [TestMethod]
    public async Task Completion_InsideAValidRuleOfABrokenFile_StillOffersRulesAndBuiltins()
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync();
        const string Text = "package p\n\nbroken if {\n  x := \n}\n\nallow if {\n  count(input.x) > 0\n  \n}\n";
        await harness.OpenAsync(Uri, Text);
        (await harness.NextDiagnosticsAsync()).Diagnostics.Should().NotBeEmpty("rule 1 is broken");

        var result = await harness.RequestAsync<CompletionList>(
            "textDocument/completion", new TextDocumentPositionParams(new TextDocumentIdentifier(Uri), new Position(8, 2)));

        var labels = result.Items.Select(i => i.Label).ToList();
        labels.Should().Contain(["broken", "allow", "count", "concat", "if", "input", "data"]);
        labels.Should().NotContain("x", "local variables are not rules");
    }

    [TestMethod]
    public async Task Completion_AfterData_OffersWorkspacePackagesAndRules()
    {
        var loader = new InMemoryWorkspaceLoader(
            new WorkspaceFile("file:///workspace/test/lib.rego", "package lib.users\n\nadmins := {\"a\"}\n\nis_admin(u) if u in admins\n"));
        await using var harness = LspTestHarness.Create(loader);
        await harness.InitializeAsync();
        const string Text = "package p\n\na if data.\n\nb if data.lib.users.\n";
        await harness.OpenAsync(Uri, Text);

        var root = await CompleteAsync(harness, Text, "if data.");
        var rules = await CompleteAsync(harness, Text, "data.lib.users.");

        root.Items.Where(i => i.Kind == CompletionItemKind.Module).Select(i => i.Label).Should().Equal("lib", "p");
        rules.Items.Where(i => i.Kind != CompletionItemKind.Keyword).Select(i => (i.Label, i.Kind)).Should().Equal(
            ("admins", CompletionItemKind.Variable), ("is_admin", CompletionItemKind.Function));
    }

    [TestMethod]
    public async Task Completion_InAComment_ReturnsNothing()
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync();
        const string Text = "package p\n\n# co\nallow := true\n";
        await harness.OpenAsync(Uri, Text);

        (await CompleteAsync(harness, Text, "# co")).Items.Should().BeEmpty();
    }

    [TestMethod]
    public async Task Completion_ForADocumentThatIsNotOpen_IsInvalidParams()
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync();

        var act = () => harness.RequestAsync<CompletionList>(
            "textDocument/completion", new TextDocumentPositionParams(new TextDocumentIdentifier(Uri), new Position(0, 0)));

        (await act.Should().ThrowAsync<RemoteRpcException>()).Which.ErrorCode.Should().Be((JsonRpcErrorCode)LspErrorCodes.InvalidParams);
    }

    [TestMethod]
    public async Task Formatting_ReplacesTheDocumentWithTheFormatterOutput()
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync();
        const string Text = "package p\nallow if {   input.x == 1 }\n";
        await harness.OpenAsync(Uri, Text);

        var edits = await harness.RequestAsync<IReadOnlyList<TextEdit>>("textDocument/formatting", new DocumentFormattingParams(new TextDocumentIdentifier(Uri)));

        var expected = Formatter.Format(Parser.ParseText(Text));
        expected.Should().NotBe(Text);
        edits.Should().ContainSingle().Which.Should().Be(
            new TextEdit(new Rego.LanguageServer.Protocol.Range(new Position(0, 0), new Position(2, 0)), expected));
    }

    [TestMethod]
    public async Task Formatting_ABrokenDocument_ReturnsNoEdits()
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync();
        await harness.OpenAsync(Uri, "package p\nallow if {   input.x == \n");

        var edits = await harness.RequestAsync<IReadOnlyList<TextEdit>>("textDocument/formatting", new DocumentFormattingParams(new TextDocumentIdentifier(Uri)));

        edits.Should().BeEmpty();
    }

    [TestMethod]
    public async Task RangeFormatting_EditsOnlyTheSelectedRule()
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync();
        const string Text = "package p\n\na if {   input.x == 1 }\n\nb if {   input.y == 2 }\n";
        await harness.OpenAsync(Uri, Text);
        var rangeOfB = new Rego.LanguageServer.Protocol.Range(new Position(4, 0), new Position(4, 23));

        var edits = await harness.RequestAsync<IReadOnlyList<TextEdit>>(
            "textDocument/rangeFormatting", new DocumentRangeFormattingParams(new TextDocumentIdentifier(Uri), rangeOfB));

        edits.Should().ContainSingle().Which.Range.Start.Line.Should().Be(4);
    }

    [TestMethod]
    public async Task DocumentSymbol_ListsThePackageAndEveryRule_IncludingBrokenOnes()
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync();
        await harness.OpenAsync(Uri, "package a.b\n\nbroken if {\n  x := \n}\n\nf(x) := x + 1\n\np.q contains 1\n");

        var symbols = await harness.RequestAsync<IReadOnlyList<DocumentSymbol>>("textDocument/documentSymbol", new DocumentSymbolParams(new TextDocumentIdentifier(Uri)));

        var package = symbols.Should().ContainSingle().Subject;
        (package.Name, package.Kind).Should().Be(("a.b", SymbolKind.Package));
        package.Range.Should().Be(new Rego.LanguageServer.Protocol.Range(new Position(0, 0), new Position(8, 14)));
        package.Children!.Select(c => (c.Name, c.Kind, c.Detail)).Should().Equal(
            ("broken", SymbolKind.Variable, "broken"),
            ("f", SymbolKind.Function, "f(x) := x + 1"),
            ("p.q", SymbolKind.Variable, "p.q contains 1"));
    }

    // Requests completion with the cursor right after the first occurrence of `marker`.
    private static Task<CompletionList> CompleteAsync(LspTestHarness harness, string text, string marker)
    {
        var offset = text.IndexOf(marker, StringComparison.Ordinal);
        offset.Should().BeGreaterThanOrEqualTo(0);
        var end = offset + marker.Length;
        var line = text[..end].Count(c => c == '\n');
        var character = end - (text.LastIndexOf('\n', end - 1) + 1);
        return harness.RequestAsync<CompletionList>(
            "textDocument/completion", new TextDocumentPositionParams(new TextDocumentIdentifier(Uri), new Position(line, character)));
    }
}
