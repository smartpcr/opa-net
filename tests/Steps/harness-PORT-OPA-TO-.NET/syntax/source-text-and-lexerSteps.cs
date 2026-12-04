// -----------------------------------------------------------------------
// <copyright file="source-text-and-lexerSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.syntax;

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using OpaNet.Conformance;
using OpaNet.Rego;
using OpaNet.Rego.Syntax;
using Reqnroll;

/// <summary>
/// Step definitions for <c>source-text-and-lexer.feature</c> (Stage 2.1). Every input is an in-memory string or
/// the embedded OPA 1.23.0 corpus (SHA-256 verified against SOURCE.txt by <see cref="ConformanceCorpus"/>).
/// </summary>
[Binding]
public sealed partial class SourceTextAndLexerSteps
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly IReqnrollOutputHelper output;

    private List<(string Id, byte[] Bytes)> modules = [];
    private List<(string Id, byte[] Bytes, LexerResult Result)> lexed = [];

    private SourceText? line;
    private Location? location;
    private LinePosition? roundTripped;

    private string? text;
    private LexerResult? textResult;

    public SourceTextAndLexerSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    // ---------------- lexer is lossless ----------------
    [Given(@"^every module in the embedded conformance corpus$")]
    public void GivenEveryModuleInTheEmbeddedConformanceCorpus()
    {
        this.modules = ConformanceCorpus.Cases
            .SelectMany(c => c.Modules.Select((m, i) => ($"{c.Id}#{i}", StrictUtf8.GetBytes(m))))
            .ToList();

        // The corpus is ~1,200 files; an empty module list would make every lossless assertion vacuous.
        this.modules.Should().HaveCountGreaterThan(1000, "the OPA 1.23.0 corpus carries well over a thousand modules");
        this.output.WriteLine($"corpus.module_count={this.modules.Count}");
    }

    [Given(@"^the module ""(.*)""$")]
    public void GivenTheModule(string notation)
    {
        this.modules = [("edge-case", StrictUtf8.GetBytes(DecodeNotation(notation)))];
    }

    [When(@"^every module is lexed at (V1|V2)$")]
    public void WhenEveryModuleIsLexedAt(string baseline)
    {
        var version = ParseBaseline(baseline);
        this.lexed = this.modules
            .Select(m => (m.Id, m.Bytes, Lexer.Lex(SourceText.From(m.Bytes), version)))
            .ToList();
    }

    [Then(@"^concatenating every token's leading trivia, text and trailing trivia reproduces the module bytes exactly$")]
    public void ThenConcatenationReproducesTheModuleBytes()
    {
        this.lexed.Should().NotBeEmpty();
        var failures = new List<string>();
        foreach (var (id, bytes, result) in this.lexed)
        {
            var rebuilt = new StringBuilder();
            foreach (var token in result.Tokens)
            {
                foreach (var trivia in token.LeadingTrivia)
                {
                    rebuilt.Append(trivia.Text);
                }

                rebuilt.Append(token.Text);
                foreach (var trivia in token.TrailingTrivia)
                {
                    rebuilt.Append(trivia.Text);
                }
            }

            var rebuiltBytes = StrictUtf8.GetBytes(rebuilt.ToString());
            if (!rebuiltBytes.AsSpan().SequenceEqual(bytes))
            {
                failures.Add($"{id}: {rebuiltBytes.Length} rebuilt bytes differ from the {bytes.Length} module bytes");
            }
        }

        failures.Should().BeEmpty($"all {this.lexed.Count} modules must round-trip byte-for-byte");
    }

    [Then(@"^every token's full span starts where the previous token's full span ended$")]
    public void ThenTokensTileTheModule()
    {
        var failures = new List<string>();
        foreach (var (id, _, result) in this.lexed)
        {
            var previousEnd = 0;
            var tiled = true;
            foreach (var token in result.Tokens)
            {
                if (token.FullSpan.Start != previousEnd)
                {
                    failures.Add($"{id}: gap or overlap before {token} (expected start {previousEnd})");
                    tiled = false;
                    break;
                }

                previousEnd = token.FullSpan.End;
            }

            if (tiled && previousEnd != result.Source.Length)
            {
                failures.Add($"{id}: tokens end at {previousEnd}, the text is {result.Source.Length} UTF-16 units");
            }
        }

        failures.Should().BeEmpty();
    }

    [Then(@"^every token stream ends with an end-of-file token$")]
    public void ThenEveryTokenStreamEndsWithEndOfFile()
    {
        var failures = this.lexed
            .Where(l => l.Result.Tokens.Count == 0
                || l.Result.Tokens[^1].Kind != SyntaxKind.EndOfFileToken
                || l.Result.Tokens.Count(t => t.Kind == SyntaxKind.EndOfFileToken) != 1)
            .Select(l => l.Id)
            .ToList();
        failures.Should().BeEmpty("every token stream ends with exactly one end-of-file token");
    }

    // ---------------- code-point vs UTF-16 columns ----------------
    [Given(@"^the line ""(.*)"" where ""(.*)"" denotes one U\+([0-9A-F]{4}) character$")]
    public void GivenTheLine(string escaped, string escapedChar, string codePoint)
    {
        var ch = DecodeEscapes(escapedChar);
        ch.Should().Be(char.ConvertFromUtf32(int.Parse(codePoint, NumberStyles.HexNumber, CultureInfo.InvariantCulture)));

        this.line = SourceText.From(DecodeEscapes(escaped));
        this.line.Text.Should().Contain(ch).And.NotContain("\\u", "the escape must denote the character, not six ASCII bytes");
    }

    [Given(@"^the line is (\d+) UTF-16 code units and (\d+) UTF-8 bytes long$")]
    public void GivenTheLineLength(int utf16, int utf8)
    {
        this.line!.Length.Should().Be(utf16);
        this.line.ToUtf8Bytes().Should().HaveCount(utf8);
    }

    [Given(@"^LSP position (\d+):(\d+) addresses ""(.*)""$")]
    public void GivenLspPositionAddresses(int lineIndex, int character, string expected)
    {
        var offset = this.line!.GetOffset(new LinePosition(lineIndex, character));
        this.line.Text.Substring(offset, expected.Length).Should().Be(expected);
    }

    [When(@"^LSP position (\d+):(\d+) is converted to an OPA Location$")]
    public void WhenLspPositionIsConvertedToLocation(int lineIndex, int character)
    {
        this.location = this.line!.ToLocation(new LinePosition(lineIndex, character));
        this.output.WriteLine($"location={this.location}");
    }

    [Then(@"^the location is row (\d+), code-point column (\d+), byte offset (\d+)$")]
    public void ThenTheLocationIs(int row, int col, int offset)
    {
        this.location.Should().NotBeNull();
        this.location!.Row.Should().Be(row, "OPA rows are 1-based");
        this.location.Col.Should().Be(col, "OPA columns are 1-based and counted in code points (runes); U+00E9 is one");
        this.location.Offset.Should().Be(offset, "OPA offsets are 0-based UTF-8 byte offsets");
    }

    [When(@"^the location is converted back to an LSP position$")]
    public void WhenTheLocationIsConvertedBack()
    {
        this.roundTripped = this.line!.ToLinePosition(this.location!);
    }

    [Then(@"^the LSP position is (\d+):(\d+)$")]
    public void ThenTheLspPositionIs(int lineIndex, int character)
    {
        this.roundTripped.Should().Be(new LinePosition(lineIndex, character));
    }

    // ---------------- keyword set per baseline ----------------
    [Given(@"^the text ""(.*)""$")]
    public void GivenTheText(string value)
    {
        this.text = value;
    }

    [Given(@"^the text$")]
    public void GivenTheTextDocString(string docString)
    {
        this.text = docString;
    }

    [When(@"^the text is lexed at (V1|V2)$")]
    public void WhenTheTextIsLexedAt(string baseline)
    {
        this.textResult = Lexer.Lex(SourceText.From(this.text!), ParseBaseline(baseline));
        this.output.WriteLine(string.Join(" | ", this.textResult.Tokens));
    }

    [Then(@"^the token ""(.*)"" is a (\w+) token$")]
    public void ThenTheTokenIsA(string tokenText, string kind)
    {
        var expected = Enum.Parse<SyntaxKind>(kind);
        var token = this.textResult!.Tokens.Should().ContainSingle(t => t.Text == tokenText).Subject;
        token.Kind.Should().Be(expected);
        token.IsKeyword.Should().Be(expected != SyntaxKind.IdentifierToken);
    }

    [Then(@"^the token kinds are (.+)$")]
    public void ThenTheTokenKindsAre(string kinds)
    {
        var expected = kinds.Split(',', StringSplitOptions.TrimEntries).Select(Enum.Parse<SyntaxKind>).ToArray();
        this.textResult!.Tokens.Select(t => t.Kind).Should().Equal(expected);
    }

    [Then(@"^the lexer reports no diagnostics$")]
    public void ThenTheLexerReportsNoDiagnostics()
    {
        this.textResult!.Diagnostics.Should().BeEmpty();
    }

    private static RegoVersion ParseBaseline(string baseline) => Enum.Parse<RegoVersion>(baseline);

    // Decodes \uXXXX and \" in step text; the escape denotes one UTF-16 unit, never the six ASCII characters.
    private static string DecodeEscapes(string value) =>
        UnicodeEscape().Replace(value, m => m.Value == "\\\"" ? "\"" : ((char)int.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString());

    private static string DecodeNotation(string value) =>
        NotationToken().Replace(value, m => m.Groups[1].Value switch
        {
            "LF" => "\n",
            "CR" => "\r",
            "TAB" => "\t",
            var u => char.ConvertFromUtf32(int.Parse(u[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)),
        });

    [GeneratedRegex(@"\\u([0-9A-Fa-f]{4})|\\""")]
    private static partial Regex UnicodeEscape();

    [GeneratedRegex(@"\{(LF|CR|TAB|U\+[0-9A-F]{4,6})\}")]
    private static partial Regex NotationToken();
}
