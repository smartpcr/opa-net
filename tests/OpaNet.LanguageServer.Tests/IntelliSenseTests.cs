// -----------------------------------------------------------------------
// <copyright file="IntelliSenseTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.LanguageServer.Tests;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Types;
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

    [TestMethod]
    public async Task Completion_AfterData_OffersPathsAndPropertiesOfSchemaBoundData()
    {
        var schemas = new SchemaSet();
        schemas.Add("schema.users", """{"type": "object", "properties": {"admin": {"type": "boolean"}, "name": {"type": "string"}}}""");
        await using var harness = LspTestHarness.Create(new InMemoryWorkspaceLoader() { Schemas = schemas });
        await harness.InitializeAsync();
        const string Text = "# METADATA\n# schemas:\n#   - data.users: schema.users\npackage p\n\na if data.us\n\nb if data.users.\n";
        await harness.OpenAsync(Uri, Text);

        var users = await CompleteAsync(harness, Text, "a if data.us");
        var fields = await CompleteAsync(harness, Text, "b if data.users.");

        users.Items.Should().ContainSingle(i => i.Label == "users").Which.Detail.Should().Be("object<admin: boolean, name: string>");
        fields.Items.Where(i => i.Kind == CompletionItemKind.Field).Select(i => (i.Label, i.Detail)).Should().Equal(("admin", "boolean"), ("name", "string"));
    }

    [TestMethod]
    public async Task Hover_OnASchemaPath_ShowsTheSchemaType()
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync("intellisense");
        const string Text = "package p\n\nallow if input.user.role == \"admin\"\n";
        await harness.OpenAsync(Uri, Text);

        var hover = await HoverAsync(harness, Text, "ro");

        hover!.Contents.Value.Should().Be("```rego\ninput.user.role: string\n```");
        hover.Range.Should().Be(new Rego.LanguageServer.Protocol.Range(new Position(2, 9), new Position(2, 24)));
    }

    [TestMethod]
    public async Task Hover_OnARule_ShowsTheInferredTypeAndItsAnnotations()
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync();
        const string Text = "package p\n\n# METADATA\n# title: Admins\n# description: The admin names.\nadmins := {\"alice\"}\n\nallow if \"bob\" in admins\n";
        await harness.OpenAsync(Uri, Text);

        var hover = await HoverAsync(harness, Text, "in adm");

        hover!.Contents.Value.Should().Be("```rego\nadmins: set[string]\n```\n\n**Admins**\n\nThe admin names.");
    }

    [TestMethod]
    public async Task Hover_OnARuleInsideABrokenFile_StillShowsItsInferredType()
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync();
        const string Text = "package p\n\nbroken if {\n  x := \n}\n\nlimit := 3\n\nallow if count(input.x) > limit\n";
        await harness.OpenAsync(Uri, Text);

        var hover = await HoverAsync(harness, Text, "> lim");

        hover!.Contents.Value.Should().Be("```rego\nlimit: number\n```");
    }

    [TestMethod]
    public async Task Hover_OnABuiltin_ShowsItsSignatureAndDescription_AndOnALocal_ShowsNothing()
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync();
        const string Text = "package p\n\nallow if {\n  x := [1]\n  count(x) > 0\n}\n";
        await harness.OpenAsync(Uri, Text);

        var builtin = await HoverAsync(harness, Text, "cou");
        var local = await HoverAsync(harness, Text, "count(x");

        builtin!.Contents.Value.Should().StartWith("```rego\ncount(collection: any<");
        builtin.Contents.Value.Should().Contain(") => number\n```\n\n").And.Contain("Count takes a collection");
        local.Should().BeNull();
    }

    [TestMethod]
    public async Task SignatureHelp_InABuiltinCall_ShowsItsDeclarationWithTheCurrentArgumentActive()
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync();
        const string Text = "package p\n\nx := sprintf(\n\ny := sprintf(\"%v\", [concat(\",\", [\"a\"]), 2\n";
        await harness.OpenAsync(Uri, Text);

        var first = await SignatureHelpAsync(harness, Text, "x := sprintf(");
        var second = await SignatureHelpAsync(harness, Text, "]), 2");

        var sprintf = first!.Signatures.Should().ContainSingle().Subject;
        sprintf.Label.Should().Be("sprintf(format: string, values: array[any]) => string");
        sprintf.Parameters.Select(p => p.Label).Should().Equal("format: string", "values: array[any]");
        first.ActiveParameter.Should().Be(0);
        second!.Signatures.Single().Label.Should().StartWith("sprintf(");
        second.ActiveParameter.Should().Be(1, "the nested call and the array literal are inside the second argument");
    }

    [TestMethod]
    public async Task SignatureHelp_InAUserFunctionCall_ShowsItsHead_AndOutsideACall_ShowsNothing()
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync();
        const string Text = "package p\n\ny := 1\n\n# METADATA\n# description: Adds.\nadd(a, b) := a + b\n\nx := add(1, \n";
        await harness.OpenAsync(Uri, Text);

        var help = await SignatureHelpAsync(harness, Text, "add(1, ");
        var none = await SignatureHelpAsync(harness, Text, "y := 1");

        var add = help!.Signatures.Should().ContainSingle().Subject;
        add.Label.Should().Be("add(a, b) => number");
        add.Documentation!.Value.Should().Be("Adds.");
        add.Parameters.Select(p => p.Label).Should().Equal("a", "b");
        help.ActiveParameter.Should().Be(1);
        none.Should().BeNull();
    }

    [TestMethod]
    public async Task Hover_OnInputInsideARuleWithASchemaAnnotation_ShowsTheAnnotatedType()
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync();
        const string Text = "package p\n\n# METADATA\n# schemas: [{input.user: {type: object, properties: {role: {type: string}}}}]\nallow if input.user.role == \"admin\"\n\ndeny if input.user.name == \"x\"\n";
        await harness.OpenAsync(Uri, Text);

        var annotated = await HoverAsync(harness, Text, "allow if input.user.ro");
        var outside = await HoverAsync(harness, Text, "deny if input.user.na");

        annotated!.Contents.Value.Should().Be("```rego\ninput.user.role: string\n```", "the rule-scoped annotation types input.user");
        outside!.Contents.Value.Should().Be("```rego\ninput.user.name: any\n```", "the annotation does not reach another rule");
    }

    [TestMethod]
    public async Task HoverAndSignatureHelp_ResolveAnImportAlias()
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync();
        await harness.OpenAsync("file:///workspace/test/lib.rego", "package lib\n\nadd(a, b) := a + b\n");
        const string Text = "package p\n\nimport data.lib.add as plus\n\ny := plus(1, 2)\n\nx := plus(1, \n";
        await harness.OpenAsync(Uri, Text);

        var hover = await HoverAsync(harness, Text, "y := plu");
        var help = await SignatureHelpAsync(harness, Text, "x := plus(1, ");

        hover!.Contents.Value.Should().Be("```rego\nplus: (number, number) => number\n```");
        help!.Signatures.Single().Label.Should().Be("plus(a, b) => number");
        help.ActiveParameter.Should().Be(1);
    }

    [TestMethod]
    public async Task SignatureHelp_SkipsWhitespaceBeforeTheParenthesisAndCommentsInTheArguments()
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync();
        const string Text = "package p\n\nx := concat (\",\", \n\ny := sprintf(\"%v\", # count(\n  []\n";
        await harness.OpenAsync(Uri, Text);

        var spaced = await SignatureHelpAsync(harness, Text, "concat (\",\", ");
        var commented = await SignatureHelpAsync(harness, Text, "  []");

        spaced!.Signatures.Single().Label.Should().StartWith("concat(");
        spaced.ActiveParameter.Should().Be(1);
        commented!.Signatures.Single().Label.Should().StartWith("sprintf(", "the `count(` is in a comment");
        commented.ActiveParameter.Should().Be(1);
    }

    [TestMethod]
    public async Task SignatureHelp_ForKeywordNamedBuiltins_ShowsTheirDeclarations()
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync();
        const string Text = "package p\n\na := contains(\"abc\", \"a\")\n\nb := and({1}, {2})\n\nc := or({1}, {2})\n";
        await harness.OpenAsync(Uri, Text);

        var contains = await SignatureHelpAsync(harness, Text, "contains(\"abc\", ");
        var and = await SignatureHelpAsync(harness, Text, "and({1}, ");
        var or = await SignatureHelpAsync(harness, Text, "or({1}");

        contains!.Signatures.Single().Label.Should().StartWith("contains(");
        contains.ActiveParameter.Should().Be(1);
        and!.Signatures.Single().Label.Should().StartWith("and(");
        and.ActiveParameter.Should().Be(1);
        or!.Signatures.Single().Label.Should().StartWith("or(");
        or.ActiveParameter.Should().Be(0);
    }

    [TestMethod]
    public async Task SchemaTree_ListsInputFromTheSchemaAndDataFromTheWorkspace()
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync("intellisense");
        await harness.OpenAsync(Uri, "package app.authz\n\nallow if input.user.role == \"admin\"\n\nis_admin(u) := u.role == \"admin\"\n");

        var roots = await harness.RequestAsync<IReadOnlyList<SchemaTreeNode>>("rego/schemaTree", new SchemaTreeParams("intellisense"));

        roots.Select(r => (r.Path, r.Type)).Should().Equal(("input", "object"), ("data", "object"));
        var all = Flatten(roots).ToDictionary(n => n.Path, n => n.Type);
        all.Should().Contain("input.user.role", "string").And.Contain("input.user.teams", "array").And.Contain("input.action", "string");
        all.Should().Contain("data.app", "package").And.Contain("data.app.authz", "package");
        all.Should().Contain("data.app.authz.allow", "boolean").And.Contain("data.app.authz.is_admin", "function");
    }

    [TestMethod]
    public async Task SchemaTree_ForAnotherWorkspace_IsInvalidParams()
    {
        await using var harness = LspTestHarness.Create();
        await harness.InitializeAsync("intellisense");

        var act = () => harness.RequestAsync<IReadOnlyList<SchemaTreeNode>>("rego/schemaTree", new SchemaTreeParams("other"));

        (await act.Should().ThrowAsync<RemoteRpcException>()).Which.ErrorCode.Should().Be((JsonRpcErrorCode)LspErrorCodes.InvalidParams);
    }

    private static IEnumerable<SchemaTreeNode> Flatten(IEnumerable<SchemaTreeNode> nodes) => nodes.SelectMany(n => Flatten(n.Children).Prepend(n));

    private static Task<Hover?> HoverAsync(LspTestHarness harness, string text, string marker) =>
        harness.RequestAsync<Hover?>("textDocument/hover", At(text, marker));

    private static Task<SignatureHelp?> SignatureHelpAsync(LspTestHarness harness, string text, string marker) =>
        harness.RequestAsync<SignatureHelp?>("textDocument/signatureHelp", At(text, marker));

    // The position right after the first occurrence of `marker`.
    private static TextDocumentPositionParams At(string text, string marker)
    {
        var offset = text.IndexOf(marker, StringComparison.Ordinal);
        offset.Should().BeGreaterThanOrEqualTo(0);
        var end = offset + marker.Length;
        var line = text[..end].Count(c => c == '\n');
        var character = end - (text.LastIndexOf('\n', end - 1) + 1);
        return new TextDocumentPositionParams(new TextDocumentIdentifier(Uri), new Position(line, character));
    }

    // Requests completion with the cursor right after the first occurrence of `marker`.
    private static Task<CompletionList> CompleteAsync(LspTestHarness harness, string text, string marker) =>
        harness.RequestAsync<CompletionList>("textDocument/completion", At(text, marker));
}
