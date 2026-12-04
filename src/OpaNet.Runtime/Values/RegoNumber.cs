// -----------------------------------------------------------------------
// <copyright file="RegoNumber.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime;

using System.Globalization;
using OpaNet.Rego.Runtime.Numerics;

/// <summary>
/// Rego number (C-8): a <see cref="long"/> fast path with a <see cref="BigDecimal"/> fallback. The
/// representation is canonical (every integer that fits in a <see cref="long"/> is <see cref="Small"/>), so
/// equality, ordering and hashing are exact and never go through <see cref="double"/>.
/// <see cref="RawText"/> keeps the JSON literal for round-trip output and does not affect equality.
/// </summary>
public sealed class RegoNumber : RegoValue
{
    private static readonly RegoNumber[] SmallCache = Enumerable.Range(-16, 273).Select(i => new RegoNumber(i, null, null)).ToArray();

    private RegoNumber(long? small, BigDecimal? big, string? rawText)
    {
        this.Small = small;
        this.Big = big;
        this.RawText = rawText;
    }

    /// <summary>Gets the value when it is an integer in <see cref="long"/> range; otherwise <see langword="null"/>.</summary>
    public long? Small { get; }

    /// <summary>Gets the value when <see cref="Small"/> is <see langword="null"/>.</summary>
    public BigDecimal? Big { get; }

    /// <summary>Gets the JSON literal the number was parsed from, if any (e.g. <c>1e400</c>, <c>1.0</c>).</summary>
    public string? RawText { get; }

    /// <summary>Gets a value indicating whether the number has no fractional part.</summary>
    public bool IsInteger => this.Small.HasValue || this.Big!.Value.IsInteger;

    /// <summary>Gets -1, 0 or 1.</summary>
    public int Sign => this.Small is { } small ? Math.Sign(small) : this.Big!.Value.Sign;

    /// <inheritdoc/>
    public override RegoValueKind Kind => RegoValueKind.Number;

    /// <summary>Creates a number from a <see cref="long"/>.</summary>
    public static RegoNumber FromInt64(long value) =>
        value is >= -16 and <= 256 ? SmallCache[value + 16] : new RegoNumber(value, null, null);

    /// <summary>Creates a number from a decimal, using the <see cref="long"/> form when possible.</summary>
    public static RegoNumber FromBigDecimal(BigDecimal value) => Create(value, null);

    /// <summary>Parses a JSON number literal exactly, preserving it as <see cref="RawText"/>.</summary>
    /// <exception cref="FormatException">The text is not a JSON number literal.</exception>
    /// <exception cref="OverflowException">The exponent is out of range.</exception>
    public static RegoNumber Parse(string jsonLiteral)
    {
        ArgumentNullException.ThrowIfNull(jsonLiteral);
        return TryParseInt64(jsonLiteral, out var small)
            ? new RegoNumber(small, null, jsonLiteral)
            : Create(BigDecimal.Parse(jsonLiteral), jsonLiteral);
    }

    /// <summary>Tries to parse a JSON number literal exactly.</summary>
    public static bool TryParse(string? jsonLiteral, out RegoNumber? number)
    {
        number = null;
        if (jsonLiteral is null)
        {
            return false;
        }

        if (TryParseInt64(jsonLiteral, out var small))
        {
            number = new RegoNumber(small, null, jsonLiteral);
            return true;
        }

        if (BigDecimal.TryParse(jsonLiteral, out var big))
        {
            number = Create(big, jsonLiteral);
            return true;
        }

        return false;
    }

    /// <summary>Returns the value as a <see cref="BigDecimal"/>.</summary>
    public BigDecimal ToBigDecimal() => this.Small is { } small ? small : this.Big!.Value;

    /// <summary>Returns the exact sum.</summary>
    public RegoNumber Add(RegoNumber other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return this.Small is { } a && other.Small is { } b && !AddOverflows(a, b)
            ? FromInt64(a + b)
            : FromBigDecimal(this.ToBigDecimal().Add(other.ToBigDecimal()));
    }

    /// <summary>Returns the exact difference.</summary>
    public RegoNumber Subtract(RegoNumber other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return this.Small is { } a && other.Small is { } b && !SubtractOverflows(a, b)
            ? FromInt64(a - b)
            : FromBigDecimal(this.ToBigDecimal().Subtract(other.ToBigDecimal()));
    }

    /// <summary>Returns the exact product.</summary>
    public RegoNumber Multiply(RegoNumber other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (this.Small is { } a && other.Small is { } b)
        {
            var product = Math.BigMul(a, b, out var low);
            if ((product == 0 && low >= 0) || (product == -1 && low < 0))
            {
                return FromInt64(low);
            }
        }

        return FromBigDecimal(this.ToBigDecimal().Multiply(other.ToBigDecimal()));
    }

    /// <summary>Returns the quotient rounded to <paramref name="precision"/> significant digits.</summary>
    /// <exception cref="DivideByZeroException"><paramref name="other"/> is zero.</exception>
    public RegoNumber Divide(RegoNumber other, int precision = BigDecimal.DefaultDivisionPrecision)
    {
        ArgumentNullException.ThrowIfNull(other);
        return FromBigDecimal(this.ToBigDecimal().Divide(other.ToBigDecimal(), precision));
    }

    /// <summary>Gets the value as a <see cref="long"/> when it is an integer in range.</summary>
    public bool TryGetInt64(out long value)
    {
        value = this.Small.GetValueOrDefault();
        return this.Small.HasValue;
    }

    /// <inheritdoc/>
    public override int GetHashCode() => this.Small is { } small ? small.GetHashCode() : this.Big!.Value.GetHashCode();

    /// <summary>Returns <see cref="RawText"/> when present, otherwise a canonical JSON literal.</summary>
    public override string ToString() =>
        this.RawText ?? (this.Small is { } small ? small.ToString(CultureInfo.InvariantCulture) : this.Big!.Value.ToString());

    private protected override int CompareSameKind(RegoValue other)
    {
        var number = (RegoNumber)other;
        return this.Small is { } a && number.Small is { } b
            ? a.CompareTo(b)
            : this.ToBigDecimal().CompareTo(number.ToBigDecimal());
    }

    private protected override bool EqualsSameKind(RegoValue other)
    {
        // Canonical form: a long-range integer is never stored as Big, so mixed forms are never equal.
        var number = (RegoNumber)other;
        return this.Small is { } a
            ? number.Small == a
            : number.Small is null && this.Big!.Value.Equals(number.Big!.Value);
    }

    private static RegoNumber Create(BigDecimal value, string? rawText) =>
        value.TryGetInt64(out var small)
            ? (rawText is null ? FromInt64(small) : new RegoNumber(small, null, rawText))
            : new RegoNumber(null, value, rawText);

    // Fast path for plain JSON integers of up to 18 digits; everything else goes through BigDecimal.
    private static bool TryParseInt64(string text, out long value)
    {
        value = 0;
        var digits = text.AsSpan(text.StartsWith('-') ? 1 : 0);
        if (digits.IsEmpty || digits.Length > 18 || (digits.Length > 1 && digits[0] == '0') || digits.ContainsAnyExceptInRange('0', '9'))
        {
            return false;
        }

        value = long.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        return true;
    }

    private static bool AddOverflows(long a, long b)
    {
        var sum = unchecked(a + b);
        return ((a ^ sum) & (b ^ sum)) < 0;
    }

    private static bool SubtractOverflows(long a, long b)
    {
        var difference = unchecked(a - b);
        return ((a ^ b) & (a ^ difference)) < 0;
    }
}
