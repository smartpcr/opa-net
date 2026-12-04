// -----------------------------------------------------------------------
// <copyright file="lossless-parserSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.syntax;

using System.Text;
using FluentAssertions;
using OpaNet.Conformance;
using OpaNet.Rego;
using OpaNet.Rego.Syntax;
using Reqnroll;

/// <summary>
/// Step definitions for <c>lossless-parser.feature</c> (Stage 2.2). Inputs are inline Rego text or the embedded
/// OPA 1.23.0 corpus (SHA-256 verified against SOURCE.txt by <see cref="ConformanceCorpus"/>).
/// </summary>
[Binding]
public sealed class LosslessParserSteps
{
    private const int OneMiB = 1024 * 1024;
    private const int NestingLevels = 1001;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly IReqnrollOutputHelper output;

    private List<(string Id, string? WantErrorCode, byte[] Bytes)> corpus = [];
    private List<(string Id, string? WantErrorCode, byte[] Bytes, SyntaxTree Tree)> corpusTrees = [];

    private string? source;
    private SyntaxTree? tree;
    private Exception? parseException;
    private bool parseThreadCompleted;

    private string? editedSource;
    private SyntaxTree? reparsed;
    private IReadOnlyList<GreenNode> rulesBefore = [];

    public LosslessParserSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    // ---------------- A1 lossless round trip ----------------
    [Given(@"^every module of the embedded OPA 1\.23\.0 corpus$")]
    public void GivenEveryModuleOfTheEmbeddedCorpus()
    {
        this.corpus = ConformanceCorpus.Cases
            .SelectMany(c => c.Modules.Select((m, i) => ($"{c.Id}#{i}", c.WantErrorCode, StrictUtf8.GetBytes(m))))
            .ToList();

        // An empty corpus would make every round-trip assertion vacuous.
        this.corpus.Should().HaveCountGreaterThan(1000, "the OPA 1.23.0 corpus carries well over a thousand modules");
        this.output.WriteLine($"corpus.module_count={this.corpus.Count}");
    }

    [When(@"^every corpus module is parsed at (?:its|the) (V1|V2) baseline$")]
    public void WhenEveryCorpusModuleIsParsed(string baseline)
    {
        var options = new ParserOptions(Enum.Parse<RegoVersion>(baseline));
        this.corpusTrees = this.corpus
            .Select(m => (m.Id, m.WantErrorCode, m.Bytes, Parser.Instance.Parse(SourceText.From(m.Bytes), options)))
            .ToList();
    }

    [Then(@"^printing every tree back from its tokens and trivia reproduces the module bytes exactly$")]
    public void ThenEveryTreePrintsBackItsBytes()
    {
        this.corpusTrees.Should().NotBeEmpty();
        var failures = new List<string>();
        foreach (var (id, _, bytes, parsed) in this.corpusTrees)
        {
            var printed = StrictUtf8.GetBytes(PrintFromTokens(parsed));
            if (!printed.AsSpan().SequenceEqual(bytes))
            {
                failures.Add($"{id}: {printed.Length} printed bytes differ from the {bytes.Length} module bytes");
            }
        }

        failures.Should().BeEmpty($"all {this.corpusTrees.Count} corpus modules must round-trip byte-for-byte");
    }

    // Guards against a "lossless" result that only holds because recovery swallowed the module into ErrorNodes.
    [Then(@"^every corpus module of a case that expects no parse error parses without diagnostics$")]
    public void ThenValidCorpusModulesParseCleanly()
    {
        var valid = this.corpusTrees.Where(t => t.WantErrorCode != DiagnosticCodes.ParseError).ToList();
        valid.Should().NotBeEmpty();
        var failures = valid
            .Where(t => t.Tree.Diagnostics.Count > 0)
            .Select(t => $"{t.Id}: {t.Tree.Diagnostics[0]}")
            .ToList();
        failures.Should().BeEmpty($"{valid.Count} corpus modules are valid OPA 1.23.0 syntax");
        this.output.WriteLine($"corpus.valid_module_count={valid.Count}");
    }

    // ---------------- inline sources ----------------
    [Given(@"^the Rego source ""(.*)""$")]
    public void GivenTheRegoSource(string text)
    {
        this.source = text;
    }

    [Given(@"^the Rego source$")]
    public void GivenTheRegoSourceDocString(string docString)
    {
        // Normalize to LF so the scenario is identical on CRLF checkouts.
        this.source = docString.ReplaceLineEndings("\n");
    }

    [Given(@"^a module whose (rule value|rule body) is an expression nested (\d+) levels deep in parentheses$")]
    public void GivenADeeplyNestedModule(string position, int levels)
    {
        levels.Should().Be(NestingLevels);
        var open = new string('(', levels);
        var close = new string(')', levels);
        this.source = position == "rule value"
            ? $"package p\nx := {open}1{close}\n"
            : $"package p\nallow if {open}input.a{close}\n";
    }

    [Given(@"^the Rego source is parsed at (V1|V2)$")]
    [When(@"^the Rego source is parsed at (V1|V2)$")]
    public void WhenTheRegoSourceIsParsed(string baseline)
    {
        try
        {
            this.tree = Parser.Instance.Parse(SourceText.From(this.source!), new ParserOptions(Enum.Parse<RegoVersion>(baseline)));
        }
        catch (Exception ex)
        {
            this.parseException = ex;
        }

        this.LogDiagnostics();
    }

    // A real stack overflow terminates the test host, so completing on a bounded 1 MiB stack is the proof.
    [When(@"^the Rego source is parsed at (V1|V2) on a thread with a 1 MiB stack$")]
    public void WhenTheRegoSourceIsParsedOnABoundedStack(string baseline)
    {
        var options = new ParserOptions(Enum.Parse<RegoVersion>(baseline));
        var text = SourceText.From(this.source!);
        var thread = new Thread(
            () =>
            {
                try
                {
                    this.tree = Parser.Instance.Parse(text, options);
                }
                catch (Exception ex)
                {
                    this.parseException = ex;
                }

                this.parseThreadCompleted = true;
            },
            OneMiB);
        thread.Start();
        thread.Join(TimeSpan.FromSeconds(60)).Should().BeTrue("the parse must finish, not hang");
        this.LogDiagnostics();
    }

    [Then(@"^the parse completed on that thread without overflowing the stack$")]
    public void ThenTheParseCompletedOnTheBoundedThread()
    {
        this.parseThreadCompleted.Should().BeTrue();
        this.parseException.Should().BeNull("nesting beyond the limit is a diagnostic, not an exception");
        this.tree.Should().NotBeNull();
    }

    [Then(@"^no exception was thrown by the parser$")]
    public void ThenNoExceptionWasThrown()
    {
        this.parseException.Should().BeNull();
        this.tree.Should().NotBeNull();
    }

    [Then(@"^the parse reports no diagnostics$")]
    public void ThenTheParseReportsNoDiagnostics()
    {
        this.Tree.Diagnostics.Should().BeEmpty();
    }

    [Then(@"^the tree contains an ErrorNode$")]
    public void ThenTheTreeContainsAnErrorNode()
    {
        this.Tree.Root.DescendantNodesAndSelf().Should().Contain(n => n.Kind == SyntaxKind.ErrorNode);
        this.Tree.ContainsErrors.Should().BeTrue();
    }

    [Then(@"^exactly one ""([^""]+)"" diagnostic is reported$")]
    public void ThenExactlyOneDiagnosticIsReported(string code)
    {
        this.Tree.Diagnostics.Should().ContainSingle().Which.Code.Should().Be(code);
    }

    [Then(@"^the diagnostic message is ""(.*)""$")]
    public void ThenTheDiagnosticMessageIs(string message)
    {
        this.Tree.Diagnostics.Should().ContainSingle().Which.Message.Should().Be(message, "the text must equal upstream OPA's");
    }

    [Then(@"^the diagnostic is located on line (\d+)$")]
    public void ThenTheDiagnosticIsOnLine(int row)
    {
        var location = this.Tree.Diagnostics.Should().ContainSingle().Which.Location;
        location.Should().NotBeNull();
        location!.Row.Should().Be(row);
    }

    [Then(@"^the diagnostic is located at row (\d+), column (\d+)$")]
    public void ThenTheDiagnosticIsAt(int row, int col)
    {
        var location = this.Tree.Diagnostics.Should().ContainSingle().Which.Location;
        location.Should().NotBeNull();
        location!.Row.Should().Be(row);
        location.Col.Should().Be(col);
    }

    [Then(@"^the tree prints back the Rego source exactly$")]
    public void ThenTheTreePrintsBackTheSource()
    {
        PrintFromTokens(this.Tree).Should().Be(this.source);
        this.Tree.ToFullString().Should().Be(this.source);
    }

    // ---------------- A2 v2 precedence ----------------
    [Then(@"^the root body expression is an ""or"" expression with left operand ""(.*)""$")]
    public void ThenTheRootBodyExpressionIsAnOr(string left)
    {
        var or = this.RootBodyExpression();
        or.Kind.Should().Be(SyntaxKind.LogicalOrExpression);
        var operands = or.ChildNodes().ToList();
        operands.Should().HaveCount(2);
        operands[0].ToString().Should().Be(left);
    }

    [Then(@"^the right operand of the ""or"" is an ""and"" expression with right operand ""(.*)""$")]
    public void ThenTheRightOperandOfTheOrIsAnAnd(string right)
    {
        var and = this.RootBodyExpression().ChildNodes().Last();
        and.Kind.Should().Be(SyntaxKind.LogicalAndExpression);
        var operands = and.ChildNodes().ToList();
        operands.Should().HaveCount(2);
        operands[1].ToString().Should().Be(right);
    }

    [Then(@"^the left operand of the ""and"" is a negated expression of ""(.*)""$")]
    public void ThenTheLeftOperandOfTheAndIsNegated(string operand)
    {
        var negated = this.RootBodyExpression().ChildNodes().Last().ChildNodes().First();
        negated.Kind.Should().Be(SyntaxKind.NotExpression);
        negated.ChildTokens().First().Kind.Should().Be(SyntaxKind.NotKeyword);
        negated.ChildNodes().Should().ContainSingle().Which.ToString().Should().Be(operand);
    }

    // ---------------- A6 incremental reuse ----------------
    [When(@"^only rule 3's text ""(.*)"" is replaced with ""(.*)"" and the tree is reparsed$")]
    public void WhenOnlyRule3IsEditedAndReparsed(string before, string after)
    {
        this.rulesBefore = Rules(this.Tree);
        this.rulesBefore.Should().HaveCount(3);

        var rule3Start = this.source!.IndexOf("r3", StringComparison.Ordinal);
        var at = this.source.IndexOf(before, rule3Start, StringComparison.Ordinal);
        at.Should().BeGreaterThan(rule3Start, "the edit must fall inside rule 3");
        this.source.IndexOf(before, StringComparison.Ordinal).Should().Be(at, "the edited text must occur only in rule 3");

        this.editedSource = string.Concat(this.source.AsSpan(0, at), after, this.source.AsSpan(at + before.Length));
        this.reparsed = this.Tree.WithChanges(new TextChange(new TextSpan(at, before.Length), after));
    }

    [Then(@"^the reparsed tree prints back the edited source exactly$")]
    public void ThenTheReparsedTreePrintsBackTheEditedSource()
    {
        PrintFromTokens(this.reparsed!).Should().Be(this.editedSource);
    }

    [Then(@"^the reparsed tree reports no diagnostics$")]
    public void ThenTheReparsedTreeReportsNoDiagnostics()
    {
        this.reparsed!.Diagnostics.Should().BeEmpty();
    }

    [Then(@"^the reparsed tree has (\d+) rules$")]
    public void ThenTheReparsedTreeHasRules(int count)
    {
        Rules(this.reparsed!).Should().HaveCount(count);
    }

    [Then(@"^rules 1 and 2 of the reparsed tree are the same GreenNode instances as before$")]
    public void ThenRules1And2AreReused()
    {
        var after = Rules(this.reparsed!);
        after[0].Should().BeSameAs(this.rulesBefore[0], "rule 1 lies wholly before the edit");
        after[1].Should().BeSameAs(this.rulesBefore[1], "rule 2 lies wholly before the edit");
    }

    [Then(@"^rule 3 of the reparsed tree is a new GreenNode containing ""(.*)""$")]
    public void ThenRule3IsNew(string after)
    {
        var rule3 = Rules(this.reparsed!)[2];
        rule3.Should().NotBeSameAs(this.rulesBefore[2]);
        rule3.ToFullString().Should().Contain(after);
    }

    private SyntaxTree Tree
    {
        get
        {
            this.parseException.Should().BeNull();
            this.tree.Should().NotBeNull();
            return this.tree!;
        }
    }

    private SyntaxNode RootBodyExpression()
    {
        var literal = this.Tree.Root.DescendantNodesAndSelf().Should().ContainSingle(n => n.Kind == SyntaxKind.Literal).Subject;
        return literal.ChildNodes().Should().ContainSingle().Subject;
    }

    private static IReadOnlyList<GreenNode> Rules(SyntaxTree parsed) =>
        parsed.GreenRoot.Children.Where(c => c.Kind == SyntaxKind.Rule).ToList();

    private static string PrintFromTokens(SyntaxTree parsed)
    {
        var printed = new StringBuilder();
        foreach (var token in parsed.Root.DescendantTokens())
        {
            foreach (var trivia in token.LeadingTrivia)
            {
                printed.Append(trivia.Text);
            }

            printed.Append(token.Text);
            foreach (var trivia in token.TrailingTrivia)
            {
                printed.Append(trivia.Text);
            }
        }

        return printed.ToString();
    }

    private void LogDiagnostics()
    {
        if (this.tree is { } parsed)
        {
            this.output.WriteLine($"diagnostics=[{string.Join("; ", parsed.Diagnostics)}]");
        }
    }
}
