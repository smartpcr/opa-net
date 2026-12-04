// -----------------------------------------------------------------------
// <copyright file="value-model-and-storeSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.foundations_and_harness;

using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using OpaNet.Rego.Runtime;
using Reqnroll;

/// <summary>
/// Step definitions for <c>value-model-and-store.feature</c> (Stage 1.4). Every step drives the real
/// <c>OpaNet.Runtime</c> value model, <see cref="RegoJson"/> and <see cref="InMemoryStore"/> in-process.
/// Bindings use anchored regular expressions because Cucumber expressions treat "(...)" as optional text.
/// </summary>
[Binding]
public sealed class ValueModelAndStoreSteps
{
    private static readonly TimeSpan WriteLockTimeout = TimeSpan.FromSeconds(10);

    private readonly List<IStoreTransaction> openTransactions = [];

    private List<RegoValue> inputValues = [];
    private List<RegoValue> sortedValues = [];

    private RegoValue? bigLeft;
    private RegoValue? bigRight;
    private bool bigEqual;
    private int bigComparison;

    private RegoString? codePointSubject;
    private int codePointLength;
    private RegoString? codePointSubstring;

    private string? inputJson;
    private RegoValue? roundTripValue;
    private string? writtenJson;

    private InMemoryStore? store;
    private IStoreTransaction? oldReader;
    private RegoValue? observedBeforeCommit;
    private string? seededPath;
    private string? seededValue;

    [AfterScenario]
    public void ReleaseStore()
    {
        foreach (var transaction in this.openTransactions)
        {
            transaction.Dispose();
        }

        this.store?.Dispose();
    }

    // ---------------- total order ----------------
    [Given(@"^the Rego values in this order$")]
    public void GivenTheRegoValuesInThisOrder(DataTable table)
    {
        this.inputValues = table.Rows.Select(r => ParseLiteral(r["Value"])).ToList();
        this.inputValues.Should().HaveCount(8);
    }

    [When(@"^the values are sorted with CompareTo$")]
    public void WhenTheValuesAreSortedWithCompareTo()
    {
        this.sortedValues = [.. this.inputValues];
        this.sortedValues.Sort((x, y) => x.CompareTo(y));
    }

    [Then(@"^the sorted values are$")]
    public void ThenTheSortedValuesAre(DataTable table)
    {
        var expected = table.Rows.Select(r => r["Value"]).ToList();
        this.sortedValues.Select(Render).Should().Equal(expected);
        this.sortedValues.Select(v => v.Kind).Should().BeInAscendingOrder();
    }

    [Then(@"^sorting the same values in reverse input order gives the same result$")]
    public void ThenSortingReversedGivesSameResult()
    {
        // The feature's input is already the exact reverse of the expected order, so reversing it alone
        // would re-sort an already sorted list. Sort genuinely different permutations instead.
        var expected = this.sortedValues.Select(Render).ToList();
        var permutations = new List<List<RegoValue>>
        {
            Enumerable.Reverse(this.inputValues).ToList(),
            new[] { 3, 6, 0, 5, 1, 7, 2, 4 }.Select(i => this.inputValues[i]).ToList(),
        };

        var random = new Random(20261203);
        for (var i = 0; i < 25; i++)
        {
            permutations.Add(this.inputValues.OrderBy(_ => random.Next()).ToList());
        }

        permutations.Skip(1).Count(p => !p.Select(Render).SequenceEqual(expected))
            .Should().BeGreaterThan(20, "the permutations must not already be in sorted order");

        foreach (var permutation in permutations)
        {
            var input = string.Join(", ", permutation.Select(Render));
            permutation.Sort((x, y) => x.CompareTo(y));
            permutation.Select(Render).Should().Equal(expected, "sorting input order [{0}] must be order-independent", input);
        }

        // Comparator must be a consistent total order: reflexive, antisymmetric and agreeing with Equals.
        foreach (var x in this.inputValues)
        {
            x.CompareTo(x).Should().Be(0);
            foreach (var y in this.inputValues)
            {
                Math.Sign(x.CompareTo(y)).Should().Be(-Math.Sign(y.CompareTo(x)), "compare({0}, {1})", Render(x), Render(y));
                (x.CompareTo(y) == 0).Should().Be(x.Equals(y), "compare({0}, {1})", Render(x), Render(y));
            }
        }
    }

    // ---------------- exact big numbers ----------------
    [Given(@"^the JSON numbers ""([^""]+)"" and ""([^""]+)"" parsed with RegoJson$")]
    public void GivenTheJsonNumbersParsed(string left, string right)
    {
        this.bigLeft = RegoJson.Parse(left);
        this.bigRight = RegoJson.Parse(right);
        this.bigLeft.Should().BeOfType<RegoNumber>();
        this.bigRight.Should().BeOfType<RegoNumber>();
    }

    [When(@"^the two parsed numbers are compared$")]
    public void WhenTheTwoParsedNumbersAreCompared()
    {
        this.bigEqual = this.bigLeft!.Equals(this.bigRight);
        this.bigComparison = this.bigLeft.CompareTo(this.bigRight);
    }

    [Then(@"^the two numbers are unequal and the first sorts before the second$")]
    public void ThenTheTwoNumbersAreUnequal()
    {
        // Both literals round to the same double, so this proves the comparison is exact.
        double.Parse(((RegoNumber)this.bigLeft!).RawText!, CultureInfo.InvariantCulture)
            .Should().Be(double.Parse(((RegoNumber)this.bigRight!).RawText!, CultureInfo.InvariantCulture));
        this.bigEqual.Should().BeFalse();
        (this.bigLeft == this.bigRight).Should().BeFalse();
        this.bigComparison.Should().BeNegative();
        this.bigRight.CompareTo(this.bigLeft).Should().BePositive();
    }

    [Then(@"^the JSON numbers ""([^""]+)"" and ""([^""]+)"" parsed with RegoJson are equal and hash identically$")]
    public void ThenTheJsonNumbersAreEqualAndHashIdentically(string left, string right)
    {
        var a = RegoJson.Parse(left);
        var b = RegoJson.Parse(right);
        a.Equals(b).Should().BeTrue();
        a.CompareTo(b).Should().Be(0);
        a.GetHashCode().Should().Be(b.GetHashCode());
        new RegoSet([a, b]).Count.Should().Be(1);
    }

    // ---------------- code-point strings ----------------
    // The capture keeps the surrounding quotes so RegoJson itself decodes the surrogate-pair escapes.
    [Given(@"^the JSON string (""(?:[^""\\]|\\.)*"") parsed with RegoJson$")]
    public void GivenTheJsonStringParsedWithRegoJson(string jsonLiteral)
    {
        this.codePointSubject = RegoJson.Parse(jsonLiteral).Should().BeOfType<RegoString>().Subject;

        // Three UTF-16 units: a surrogate pair plus 'a', which is the trap a UTF-16 implementation falls into.
        this.codePointSubject.Value.Should().Be("\U0001F600a");
        this.codePointSubject.Value.Length.Should().Be(3);
    }

    // The feature writes the astral code point as a C#-style \UXXXXXXXX escape; decode it, then build the RegoString.
    [Given(@"^the RegoString decoded from the escaped text ""(.*)""$")]
    public void GivenTheRegoStringDecodedFromTheEscapedText(string escaped)
    {
        var decoded = System.Text.RegularExpressions.Regex.Replace(
            escaped,
            @"\\U([0-9A-Fa-f]{8})",
            m => char.ConvertFromUtf32(int.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)));
        this.codePointSubject = new RegoString(decoded);
        this.codePointSubject.Value.Should().Be("\U0001F600a");
        this.codePointSubject.Value.Length.Should().Be(3);
    }

    [When(@"^CodePointLength and Substring\(1, 1\) are evaluated$")]
    public void WhenCodePointLengthAndSubstringAreEvaluated()
    {
        this.codePointLength = this.codePointSubject!.CodePointLength;
        this.codePointSubstring = this.codePointSubject.Substring(1, 1);
    }

    [Then(@"^the code-point length is (\d+)$")]
    public void ThenTheCodePointLengthIs(int expected) => this.codePointLength.Should().Be(expected);

    [Then(@"^the substring is ""(.*)""$")]
    public void ThenTheSubstringIs(string expected) => this.codePointSubstring!.Value.Should().Be(expected);

    // ---------------- raw number round trip ----------------
    [Given(@"^the input JSON$")]
    public void GivenTheInputJson(string docString) => this.inputJson = docString.Trim();

    [When(@"^it is read with RegoJson\.Read and written back with RegoJson\.Write$")]
    public void WhenItIsReadAndWrittenBack()
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(this.inputJson!));
        this.roundTripValue = RegoJson.Read(ref reader);

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            RegoJson.Write(writer, this.roundTripValue);
        }

        this.writtenJson = Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    [Then(@"^the written JSON text contains ""([^""]+)"" unchanged$")]
    public void ThenTheWrittenJsonContains(string literal)
    {
        this.writtenJson.Should().Contain(literal);
        this.writtenJson.Should().Be("{\"n\":" + literal + "}");
    }

    [Then(@"^the value at ""([^""]+)"" is a number whose raw text is ""([^""]+)""$")]
    public void ThenTheValueAtIsANumberWithRawText(string key, string rawText)
    {
        var obj = this.roundTripValue.Should().BeOfType<RegoObject>().Subject;
        var number = obj.Get(key).Should().BeOfType<RegoNumber>().Subject;
        number.RawText.Should().Be(rawText);
    }

    // ---------------- snapshot isolation ----------------
    [Given(@"^an InMemoryStore where ""([^""]+)"" holds ""([^""]*)""$")]
    public void GivenAnInMemoryStoreWhereHolds(string path, string value)
    {
        this.store = new InMemoryStore();
        this.WriteAndCommit(path, value);
        this.seededPath = path;
        this.seededValue = value;
    }

    // E2E-P1-14 requires the reader to have already observed the value before the concurrent commit,
    // so a lazily cached path or shared mutable node that leaks the new value is caught.
    [Given(@"^an open read transaction on the store$")]
    public void GivenAnOpenReadTransaction() =>
        this.GivenAnOpenReadTransactionThatHasRead(this.seededValue!, this.seededPath!);

    [Given(@"^an open read transaction that has read ""([^""]*)"" at ""([^""]+)""$")]
    public void GivenAnOpenReadTransactionThatHasRead(string expected, string path)
    {
        this.oldReader = this.Track(this.store!.BeginRead());
        this.oldReader.IsWrite.Should().BeFalse();
        this.observedBeforeCommit = this.store.Read(this.oldReader, StorePath.Parse(path));
        this.observedBeforeCommit.Should().Be(new RegoString(expected));
    }

    [When(@"^a write transaction sets ""([^""]+)"" to ""([^""]*)"" and commits$")]
    public void WhenAWriteTransactionSetsAndCommits(string path, string value) => this.WriteAndCommit(path, value);

    [Then(@"^the open read transaction still reads ""([^""]*)"" at ""([^""]+)""$")]
    public void ThenTheOpenReadTransactionStillReads(string expected, string path)
    {
        // The value materialized before the commit must not have been mutated in place.
        this.observedBeforeCommit.Should().Be(new RegoString(expected));

        var reread = this.store!.Read(this.oldReader!, StorePath.Parse(path));
        reread.Should().Be(new RegoString(expected));
        reread.Should().Be(this.observedBeforeCommit!);
    }

    [Then(@"^a new read transaction reads ""([^""]*)"" at ""([^""]+)""$")]
    public void ThenANewReadTransactionReads(string expected, string path)
    {
        var reader = this.Track(this.store!.BeginRead());
        this.store.Read(reader, StorePath.Parse(path)).Should().Be(new RegoString(expected));
    }

    private static RegoValue ParseLiteral(string literal) =>
        literal == "set()" ? RegoSet.Empty : RegoJson.Parse(literal);

    private static string Render(RegoValue value) =>
        value is RegoSet { Count: 0 } ? "set()" : RegoJson.ToJsonString(value);

    private void WriteAndCommit(string path, string value)
    {
        var writer = this.Track(this.store!.BeginWrite(WriteLockTimeout));
        writer.IsWrite.Should().BeTrue();
        this.store.Write(writer, StorePath.Parse(path), new RegoString(value));
        this.store.Commit(writer);
    }

    private IStoreTransaction Track(IStoreTransaction transaction)
    {
        this.openTransactions.Add(transaction);
        return transaction;
    }
}
