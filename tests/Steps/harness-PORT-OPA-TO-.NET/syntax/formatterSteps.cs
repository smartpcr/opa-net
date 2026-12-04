// -----------------------------------------------------------------------
// <copyright file="formatterSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.syntax;

using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using OpaNet.Conformance;
using OpaNet.Rego;
using OpaNet.Rego.Syntax;
using OpaNet.TestFixtures;
using Reqnroll;

/// <summary>
/// Step definitions for <c>formatter.feature</c> (Stage 2.4). Inputs are the embedded OPA 1.23.0 corpus, the committed
/// <c>goldens/fmt.tar.gz</c> (generated off-gate by <c>scripts/regen-goldens.ps1</c>) and inline Rego text.
/// </summary>
[Binding]
public sealed class FormatterSteps
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly IReqnrollOutputHelper output;

    private GoldenSet? goldens;
    private Dictionary<string, string> modules = [];
    private List<(string Name, byte[] Actual, byte[] Golden)> formattedAgainstGoldens = [];
    private List<string> idempotenceFailures = [];
    private int cleanlyReparsed;
    private string? baselineUnderTest;

    private string? source;
    private TextSpan rule2Span;
    private IReadOnlyList<TextChange> changes = [];
    private string? edited;

    private int corpusRanges;
    private List<string> corpusOutsideFailures = [];
    private List<string> corpusParseFailures = [];

    public FormatterSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    // ---------------- corpus + goldens ----------------
    [Given(@"^the committed opa fmt goldens are not stale$")]
    public void GivenTheFmtGoldensAreNotStale()
    {
        this.goldens = GoldenSet.Load(typeof(FormatterSteps).Assembly, "fmt");
        this.goldens.AssertNotStale();
        this.goldens.Goldens.Should().HaveCountGreaterThan(1000, "fmt.tar.gz carries a golden for every formattable corpus module");
        this.output.WriteLine($"fmt.golden_count={this.goldens.Goldens.Count}");
    }

    // Corpus goldens are named <case file without .yaml>/<case index>/<module index>.rego.
    [Given(@"^every module of the embedded OPA 1\.23\.0 corpus keyed by its golden name$")]
    public void GivenEveryCorpusModule()
    {
        this.modules = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var c in ConformanceCorpus.Cases)
        {
            var stem = c.File.EndsWith(".yaml", StringComparison.Ordinal) ? c.File[..^".yaml".Length] : c.File;
            for (var m = 0; m < c.Modules.Count; m++)
            {
                this.modules[$"{stem}/{c.Index}/{m}.rego"] = c.Modules[m];
            }
        }

        this.modules.Should().HaveCountGreaterThan(1000, "the OPA 1.23.0 corpus carries well over a thousand modules");
        this.output.WriteLine($"corpus.module_count={this.modules.Count}");
    }

    // ---------------- A7 fmt parity ----------------
    [When(@"^every corpus module that has a golden is formatted at the V1 baseline$")]
    public void WhenEveryCorpusModuleWithAGoldenIsFormatted()
    {
        this.goldens.Should().NotBeNull();
        this.formattedAgainstGoldens = this.goldens!.Goldens
            .Where(g => this.modules.ContainsKey(g.Key))
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => (g.Key, StrictUtf8.GetBytes(Formatter.Format(Parse(this.modules[g.Key], RegoVersion.V1))), g.Value))
            .ToList();
    }

    [Then(@"^every golden has a corpus module$")]
    public void ThenEveryGoldenHasACorpusModule()
    {
        this.goldens!.Goldens.Keys.Where(k => !this.modules.ContainsKey(k)).Should().BeEmpty();
    }

    [Then(@"^the formatted bytes of every corpus module equal its committed opa fmt golden$")]
    public void ThenFormattedBytesEqualGoldens()
    {
        this.formattedAgainstGoldens.Should().HaveCount(this.goldens!.Goldens.Count);
        var failures = this.formattedAgainstGoldens
            .Where(f => !f.Actual.AsSpan().SequenceEqual(f.Golden))
            .Select(f => $"{f.Name}: {FirstDifference(StrictUtf8.GetString(f.Golden), StrictUtf8.GetString(f.Actual))}")
            .ToList();
        failures.ForEach(this.output.WriteLine);
        failures.Should().BeEmpty($"all {this.formattedAgainstGoldens.Count} fmt goldens must match byte for byte");
    }

    // ---------------- idempotence ----------------
    [When(@"^every corpus module is formatted twice at the (V1|V2) baseline$")]
    public void WhenEveryCorpusModuleIsFormattedTwice(string baseline)
    {
        var version = Enum.Parse<RegoVersion>(baseline);
        this.baselineUnderTest = baseline;
        this.idempotenceFailures = [];
        this.cleanlyReparsed = 0;
        foreach (var (name, module) in this.modules.OrderBy(m => m.Key, StringComparer.Ordinal))
        {
            var once = Formatter.Format(Parse(module, version));
            var reparsed = Parse(once, version);
            if (!reparsed.ContainsErrors)
            {
                this.cleanlyReparsed++;
            }

            var twice = Formatter.Format(reparsed);
            if (twice != once)
            {
                this.idempotenceFailures.Add($"{name}: {FirstDifference(once, twice)}");
            }
        }

        this.output.WriteLine($"fmt.{baseline}.clean_reparse_count={this.cleanlyReparsed}");
    }

    [Then(@"^the second output equals the first for every corpus module$")]
    public void ThenSecondOutputEqualsFirst()
    {
        this.idempotenceFailures.ForEach(this.output.WriteLine);
        this.idempotenceFailures.Should().BeEmpty($"formatting at {this.baselineUnderTest} must be idempotent");
    }

    // Guards against vacuous idempotence: a formatter that returned its input unchanged for every module would pass.
    [Then(@"^at least (\d+) of the formatted modules parse without errors at the (V1|V2) baseline$")]
    public void ThenFormattedModulesParse(int minimum, string baseline)
    {
        baseline.Should().Be(this.baselineUnderTest);
        this.cleanlyReparsed.Should().BeGreaterThanOrEqualTo(minimum);
    }

    // ---------------- range formatting (inline) ----------------
    [Given(@"^the Rego module$")]
    public void GivenTheRegoModule(string docString)
    {
        // Normalize to LF so the scenario is identical on CRLF checkouts.
        this.source = docString.ReplaceLineEndings("\n") + "\n";
    }

    [When(@"^FormatRange is applied to a span covering rule 2 only$")]
    public void WhenFormatRangeIsAppliedToRule2()
    {
        var tree = Parse(this.source!, RegoVersion.V1);
        tree.ContainsErrors.Should().BeFalse($"the input must parse: {string.Join("; ", tree.Diagnostics)}");
        var rules = RuleSpans(tree);
        rules.Should().HaveCount(3);
        this.rule2Span = rules[1];
        Formatter.Format(tree).Should().NotBe(this.source, "the module must need formatting for the range to matter");

        this.changes = Formatter.FormatRange(tree, this.rule2Span);
        this.edited = tree.Source.WithChanges(this.changes).Text;
        this.output.WriteLine($"span={this.rule2Span} changes={this.changes.Count}");
    }

    [Then(@"^FormatRange returned at least one change$")]
    public void ThenFormatRangeReturnedAChange()
    {
        this.changes.Should().NotBeEmpty("rule 2 is not in opa fmt form, so a no-op would make the byte checks vacuous");
        this.edited.Should().NotBe(this.source);
    }

    [Then(@"^every change lies inside the span$")]
    public void ThenEveryChangeLiesInsideTheSpan()
    {
        this.changes.Should().OnlyContain(c => this.rule2Span.Contains(c.Span));
    }

    [Then(@"^the text before the span start is byte-identical to the input$")]
    public void ThenThePrefixIsUnchanged()
    {
        var start = this.rule2Span.Start;
        StrictUtf8.GetBytes(this.edited![..start]).Should().Equal(StrictUtf8.GetBytes(this.source![..start]));
    }

    [Then(@"^the text after the span end is byte-identical to the input$")]
    public void ThenTheSuffixIsUnchanged()
    {
        var suffix = this.source!.Length - this.rule2Span.End;
        this.edited!.Length.Should().BeGreaterThanOrEqualTo(suffix);
        StrictUtf8.GetBytes(this.edited[^suffix..]).Should().Equal(StrictUtf8.GetBytes(this.source[this.rule2Span.End..]));
    }

    [Then(@"^the edited module parses without errors$")]
    public void ThenTheEditedModuleParses()
    {
        Parse(this.edited!, RegoVersion.V1).Diagnostics.Should().BeEmpty();
    }

    [Then(@"^rule 2 of the edited module reads ""(.*)""$")]
    public void ThenRule2Reads(string escaped)
    {
        var expected = Regex.Unescape(escaped);
        var rules = RuleSpans(Parse(this.edited!, RegoVersion.V1));
        rules.Should().HaveCount(3);
        this.edited!.Substring(rules[1].Start, rules[1].Length).Should().Be(expected);
    }

    // ---------------- range formatting (corpus) ----------------
    [When(@"^FormatRange is applied to a span covering rule 2 only of every corpus module that has at least 2 rules$")]
    public void WhenFormatRangeIsAppliedAcrossTheCorpus()
    {
        this.corpusRanges = 0;
        this.corpusOutsideFailures = [];
        this.corpusParseFailures = [];
        foreach (var (name, module) in this.modules.OrderBy(m => m.Key, StringComparer.Ordinal))
        {
            var tree = Parse(module, RegoVersion.V1);
            if (tree.ContainsErrors || RuleSpans(tree) is not { Count: >= 2 } rules)
            {
                continue;
            }

            this.corpusRanges++;
            var span = rules[1];
            var changes = Formatter.FormatRange(tree, span);
            var result = tree.Source.WithChanges(changes).Text;
            var suffix = module.Length - span.End;
            if (!changes.All(c => span.Contains(c.Span))
                || result.Length < suffix
                || !string.Equals(result[..span.Start], module[..span.Start], StringComparison.Ordinal)
                || !string.Equals(result[^suffix..], module[span.End..], StringComparison.Ordinal))
            {
                this.corpusOutsideFailures.Add($"{name}: {span} changed bytes outside the range");
            }
            else if (Parse(result, RegoVersion.V1).ContainsErrors)
            {
                this.corpusParseFailures.Add($"{name}: {span} produced text that does not parse");
            }
        }

        this.output.WriteLine($"fmt.range.corpus_module_count={this.corpusRanges}");
    }

    [Then(@"^at least (\d+) corpus modules were range formatted$")]
    public void ThenAtLeastCorpusModulesWereRangeFormatted(int minimum)
    {
        this.corpusRanges.Should().BeGreaterThanOrEqualTo(minimum);
    }

    [Then(@"^for every such module the text before and after the span is byte-identical to the input$")]
    public void ThenCorpusOutsideBytesAreUnchanged()
    {
        this.corpusOutsideFailures.ForEach(this.output.WriteLine);
        this.corpusOutsideFailures.Should().BeEmpty();
    }

    [Then(@"^for every such module the edited text parses without errors$")]
    public void ThenCorpusEditsParse()
    {
        this.corpusParseFailures.ForEach(this.output.WriteLine);
        this.corpusParseFailures.Should().BeEmpty();
    }

    private static SyntaxTree Parse(string text, RegoVersion version) =>
        Parser.Instance.Parse(SourceText.From(text), new ParserOptions(version));

    // Top-level rule spans (without leading/trailing trivia) in source order.
    private static List<TextSpan> RuleSpans(SyntaxTree tree)
    {
        var spans = new List<TextSpan>();
        var pos = 0;
        foreach (var child in tree.GreenRoot.Children)
        {
            if (child.Kind == SyntaxKind.Rule)
            {
                spans.Add(new TextSpan(pos + child.LeadingTriviaWidth, child.Width));
            }

            pos += child.FullWidth;
        }

        return spans;
    }

    private static string FirstDifference(string expected, string actual)
    {
        var i = 0;
        while (i < expected.Length && i < actual.Length && expected[i] == actual[i])
        {
            i++;
        }

        static string Around(string s, int at)
        {
            var from = Math.Max(0, at - 20);
            return s.Substring(from, Math.Min(s.Length, at + 20) - from)
                .Replace("\n", "\\n", StringComparison.Ordinal)
                .Replace("\t", "\\t", StringComparison.Ordinal);
        }

        return $"first difference at {i}: expected \"{Around(expected, i)}\" got \"{Around(actual, i)}\"";
    }
}
