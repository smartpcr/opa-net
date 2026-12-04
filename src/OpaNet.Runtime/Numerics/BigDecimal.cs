// -----------------------------------------------------------------------
// <copyright file="BigDecimal.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Runtime.Numerics;

using System.Globalization;
using System.Numerics;

/// <summary>
/// Immutable arbitrary-precision decimal <c>Unscaled * 10^-Scale</c> (C-8). Values are always
/// normalized (no trailing zeros in <see cref="Unscaled"/>; zero has scale 0), so structural
/// equality is value equality and <c>1.0</c> equals <c>1</c>.
/// </summary>
public readonly struct BigDecimal : IEquatable<BigDecimal>, IComparable<BigDecimal>
{
    /// <summary>Significant digits kept by <see cref="Divide(BigDecimal, int, MidpointRounding)"/> by default.</summary>
    public const int DefaultDivisionPrecision = 34;

    private const double Log10Of2 = 0.30102999566398119521;

    private BigDecimal(BigInteger unscaled, int scale)
    {
        this.Unscaled = unscaled;
        this.Scale = scale;
    }

    /// <summary>Gets zero.</summary>
    public static BigDecimal Zero => default;

    /// <summary>Gets one.</summary>
    public static BigDecimal One => new(BigInteger.One, 0);

    /// <summary>Gets the unscaled integer value (no trailing decimal zero unless the value is zero).</summary>
    public BigInteger Unscaled { get; }

    /// <summary>Gets the power of ten the unscaled value is divided by; negative for large integers such as <c>1e400</c>.</summary>
    public int Scale { get; }

    /// <summary>Gets -1, 0 or 1.</summary>
    public int Sign => this.Unscaled.Sign;

    /// <summary>Gets a value indicating whether the value has no fractional part.</summary>
    public bool IsInteger => this.Scale <= 0;

    public static implicit operator BigDecimal(long value) => Create(value, 0);

    public static implicit operator BigDecimal(BigInteger value) => Create(value, 0);

    public static BigDecimal operator +(BigDecimal left, BigDecimal right) => left.Add(right);

    public static BigDecimal operator -(BigDecimal left, BigDecimal right) => left.Subtract(right);

    public static BigDecimal operator *(BigDecimal left, BigDecimal right) => left.Multiply(right);

    public static BigDecimal operator /(BigDecimal left, BigDecimal right) => left.Divide(right);

    public static BigDecimal operator -(BigDecimal value) => value.Negate();

    public static bool operator ==(BigDecimal left, BigDecimal right) => left.Equals(right);

    public static bool operator !=(BigDecimal left, BigDecimal right) => !left.Equals(right);

    public static bool operator <(BigDecimal left, BigDecimal right) => left.CompareTo(right) < 0;

    public static bool operator >(BigDecimal left, BigDecimal right) => left.CompareTo(right) > 0;

    public static bool operator <=(BigDecimal left, BigDecimal right) => left.CompareTo(right) <= 0;

    public static bool operator >=(BigDecimal left, BigDecimal right) => left.CompareTo(right) >= 0;

    /// <summary>Creates the normalized value <paramref name="unscaled"/> * 10^-<paramref name="scale"/>.</summary>
    /// <exception cref="OverflowException">The normalized scale does not fit in an <see cref="int"/>.</exception>
    public static BigDecimal Create(BigInteger unscaled, long scale)
    {
        if (unscaled.IsZero)
        {
            return Zero;
        }

        while (true)
        {
            var quotient = BigInteger.DivRem(unscaled, 10, out var remainder);
            if (!remainder.IsZero)
            {
                break;
            }

            unscaled = quotient;
            scale--;
        }

        return scale is < int.MinValue or > int.MaxValue
            ? throw new OverflowException("BigDecimal scale is out of range.")
            : new BigDecimal(unscaled, (int)scale);
    }

    /// <summary>Parses a JSON number literal (<c>-?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][+-]?[0-9]+)?</c>) exactly.</summary>
    /// <exception cref="FormatException">The text is not a JSON number literal.</exception>
    /// <exception cref="OverflowException">The exponent is out of range.</exception>
    public static BigDecimal Parse(ReadOnlySpan<char> text)
    {
        return TryParseCore(text, out var result, out var overflow)
            ? result
            : overflow
                ? throw new OverflowException($"Number '{text}' is out of range.")
                : throw new FormatException($"'{text}' is not a JSON number literal.");
    }

    /// <summary>Tries to parse a JSON number literal exactly.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out BigDecimal result) => TryParseCore(text, out result, out _);

    /// <summary>Total numeric order; never goes through <see cref="double"/>.</summary>
    public int CompareTo(BigDecimal other)
    {
        if (this.Sign != other.Sign)
        {
            return this.Sign.CompareTo(other.Sign);
        }

        if (this.Sign == 0)
        {
            return 0;
        }

        // Normalized non-zero values with different adjusted exponents differ in magnitude; this avoids
        // aligning scales of e.g. 1e1000000000 and 1, which would allocate a billion-digit integer.
        var adjusted = this.AdjustedExponent().CompareTo(other.AdjustedExponent());
        if (adjusted != 0)
        {
            return this.Sign * adjusted;
        }

        var (left, right) = Align(this, other, out _);
        return left.CompareTo(right);
    }

    /// <inheritdoc/>
    public bool Equals(BigDecimal other) => this.Scale == other.Scale && this.Unscaled.Equals(other.Unscaled);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is BigDecimal other && this.Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(this.Unscaled, this.Scale);

    /// <summary>
    /// Returns the sum: exact, unless the operands' magnitudes are so far apart that the smaller one lies more than
    /// <see cref="DefaultDivisionPrecision"/> + 2 digits below the larger one's last digit. Then the larger operand
    /// is returned, which is the sum correctly rounded to (its digit count + <see cref="DefaultDivisionPrecision"/>
    /// + 2) significant digits; this bounds the work for inputs such as <c>1e999999999 + 1</c>.
    /// </summary>
    public BigDecimal Add(BigDecimal other)
    {
        if (other.Sign == 0)
        {
            return this;
        }

        if (this.Sign == 0)
        {
            return other;
        }

        // Aligning scales costs ~ the exponent gap in digits, which untrusted input can make ~1e9.
        // With P = digits(larger) + cap and gap > P + 1, |smaller| < 10^(adjLarger - P - 1), which is below
        // half a unit in the P-th significant digit of the larger operand (also just below a power of ten),
        // so the larger operand is the correctly rounded sum. Otherwise the alignment shift is bounded by
        // the operands' digit counts plus the cap.
        var thisAdjusted = this.AdjustedExponent();
        var otherAdjusted = other.AdjustedExponent();
        var (larger, gap) = thisAdjusted >= otherAdjusted
            ? (this, thisAdjusted - otherAdjusted)
            : (other, otherAdjusted - thisAdjusted);
        var precision = (long)DigitCount(BigInteger.Abs(larger.Unscaled)) + DefaultDivisionPrecision + 2;
        if (gap > precision + 1)
        {
            return larger;
        }

        var (left, right) = Align(this, other, out var scale);
        return Create(left + right, scale);
    }

    /// <summary>Returns the difference, with the same bounded rounding as <see cref="Add(BigDecimal)"/>.</summary>
    public BigDecimal Subtract(BigDecimal other) => this.Add(other.Negate());

    /// <summary>Returns the exact product.</summary>
    public BigDecimal Multiply(BigDecimal other) => Create(this.Unscaled * other.Unscaled, (long)this.Scale + other.Scale);

    /// <summary>Returns the negated value.</summary>
    public BigDecimal Negate() => new(-this.Unscaled, this.Scale);

    /// <summary>Returns the absolute value.</summary>
    public BigDecimal Abs() => this.Sign < 0 ? this.Negate() : this;

    /// <summary>
    /// Returns the quotient rounded to <paramref name="precision"/> significant digits; exact when the
    /// exact quotient has at most that many significant digits.
    /// </summary>
    /// <exception cref="DivideByZeroException"><paramref name="divisor"/> is zero.</exception>
    public BigDecimal Divide(BigDecimal divisor, int precision = DefaultDivisionPrecision, MidpointRounding mode = MidpointRounding.ToEven)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(precision, 1);
        if (divisor.Sign == 0)
        {
            throw new DivideByZeroException();
        }

        if (this.Sign == 0)
        {
            return Zero;
        }

        // Pick the result scale so the integer quotient has at least precision + 1 digits (so at least one
        // digit is dropped below). The shift is bounded by the operands' digit counts, not their exponents.
        var scale = precision + 1 - (this.AdjustedExponent() - divisor.AdjustedExponent());
        var shift = scale - this.Scale + divisor.Scale;
        var numerator = this.Unscaled;
        var denominator = divisor.Unscaled;
        if (shift >= 0)
        {
            numerator *= Pow10(shift);
        }
        else
        {
            denominator *= Pow10(-shift);
        }

        var sign = numerator.Sign * denominator.Sign;
        var quotient = BigInteger.DivRem(BigInteger.Abs(numerator), BigInteger.Abs(denominator), out var remainder);
        var drop = DigitCount(quotient) - precision;
        var rounded = RoundAbs(quotient, drop, sticky: !remainder.IsZero, sign, mode);
        return Create(sign < 0 ? -rounded : rounded, scale - drop);
    }

    /// <summary>Rounds to <paramref name="decimals"/> fractional digits (negative rounds to tens, hundreds, ...).</summary>
    public BigDecimal Round(int decimals = 0, MidpointRounding mode = MidpointRounding.ToEven)
    {
        if (this.Scale <= decimals)
        {
            return this;
        }

        var drop = (long)this.Scale - decimals;
        var abs = BigInteger.Abs(this.Unscaled);

        // |value| < 10^-decimals / 10 is below the midpoint; avoid building 10^drop for huge drops.
        var rounded = drop > DigitCount(abs)
            ? RoundAbs(BigInteger.Zero, 0, sticky: true, this.Sign, mode)
            : RoundAbs(abs, (int)drop, sticky: false, this.Sign, mode);
        return Create(this.Sign < 0 ? -rounded : rounded, decimals);
    }

    /// <summary>Drops fractional digits beyond <paramref name="decimals"/> (rounds toward zero).</summary>
    public BigDecimal Truncate(int decimals = 0) => this.Round(decimals, MidpointRounding.ToZero);

    /// <summary>Converts to <see cref="long"/> when the value is an integer in range.</summary>
    public bool TryGetInt64(out long value)
    {
        value = 0;
        if (this.Scale > 0 || this.Scale < -19)
        {
            return this.Sign == 0;
        }

        var integer = this.Unscaled * Pow10(-this.Scale);
        if (integer < long.MinValue || integer > long.MaxValue)
        {
            return false;
        }

        value = (long)integer;
        return true;
    }

    /// <summary>
    /// Returns a valid JSON number literal: plain notation for moderate exponents, otherwise
    /// <c>d.ddde+N</c> scientific notation.
    /// </summary>
    public override string ToString()
    {
        var digits = BigInteger.Abs(this.Unscaled).ToString(CultureInfo.InvariantCulture);
        var sign = this.Sign < 0 ? "-" : string.Empty;
        var adjusted = (long)digits.Length - 1 - this.Scale;
        if (this.Scale <= 0 && adjusted < 21)
        {
            return sign + digits + new string('0', -this.Scale);
        }

        if (this.Scale > 0 && adjusted >= -6)
        {
            return adjusted >= 0
                ? sign + digits[..(int)(adjusted + 1)] + "." + digits[(int)(adjusted + 1)..]
                : sign + "0." + new string('0', (int)(-adjusted - 1)) + digits;
        }

        var mantissa = digits.Length == 1 ? digits : digits[..1] + "." + digits[1..];
        return string.Create(CultureInfo.InvariantCulture, $"{sign}{mantissa}e{(adjusted < 0 ? "-" : "+")}{Math.Abs(adjusted)}");
    }

    internal static BigInteger Pow10(long exponent) => BigInteger.Pow(10, checked((int)exponent));

    internal static int DigitCount(BigInteger abs)
    {
        if (abs.IsZero)
        {
            return 1;
        }

        // abs lies in [2^(b-1), 2^b), so the digit count is this estimate or one more.
        var bits = abs.GetBitLength();
        var estimate = (int)((bits - 1) * Log10Of2) + 1;
        return abs >= Pow10(estimate) ? estimate + 1 : estimate;
    }

    private static (BigInteger Left, BigInteger Right) Align(BigDecimal left, BigDecimal right, out int scale)
    {
        scale = Math.Max(left.Scale, right.Scale);
        return (left.Unscaled * Pow10((long)scale - left.Scale), right.Unscaled * Pow10((long)scale - right.Scale));
    }

    // Rounds abs / 10^drop to an integer. sticky = a non-zero tail exists below the dropped digits.
    // When drop == 0 the caller guarantees the tail is below the midpoint.
    private static BigInteger RoundAbs(BigInteger abs, int drop, bool sticky, int sign, MidpointRounding mode)
    {
        var divisor = Pow10(drop);
        var quotient = BigInteger.DivRem(abs, divisor, out var remainder);
        var versusHalf = (remainder * 2).CompareTo(divisor);
        if (versusHalf == 0 && sticky)
        {
            versusHalf = 1;
        }

        var inexact = sticky || !remainder.IsZero;
        var roundUp = mode switch
        {
            MidpointRounding.ToZero => false,
            MidpointRounding.AwayFromZero => versusHalf >= 0,
            MidpointRounding.ToEven => versusHalf > 0 || (versusHalf == 0 && !quotient.IsEven),
            MidpointRounding.ToNegativeInfinity => sign < 0 && inexact,
            MidpointRounding.ToPositiveInfinity => sign > 0 && inexact,
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };
        return roundUp ? quotient + 1 : quotient;
    }

    private static bool TryParseCore(ReadOnlySpan<char> text, out BigDecimal result, out bool overflow)
    {
        result = Zero;
        overflow = false;
        var i = 0;
        var negative = text.Length > 0 && text[0] == '-';
        if (negative)
        {
            i++;
        }

        var intStart = i;
        while (i < text.Length && char.IsAsciiDigit(text[i]))
        {
            i++;
        }

        var intPart = text[intStart..i];
        if (intPart.IsEmpty || (intPart.Length > 1 && intPart[0] == '0'))
        {
            return false;
        }

        var fracPart = ReadOnlySpan<char>.Empty;
        if (i < text.Length && text[i] == '.')
        {
            var fracStart = ++i;
            while (i < text.Length && char.IsAsciiDigit(text[i]))
            {
                i++;
            }

            fracPart = text[fracStart..i];
            if (fracPart.IsEmpty)
            {
                return false;
            }
        }

        long exponent = 0;
        if (i < text.Length && (text[i] == 'e' || text[i] == 'E'))
        {
            i++;
            var negativeExponent = i < text.Length && text[i] == '-';
            if (i < text.Length && (text[i] == '-' || text[i] == '+'))
            {
                i++;
            }

            var expStart = i;
            while (i < text.Length && char.IsAsciiDigit(text[i]))
            {
                // Saturate well beyond int range; the scale check below reports the overflow.
                exponent = Math.Min((exponent * 10) + (text[i] - '0'), 1L << 40);
                i++;
            }

            if (i == expStart)
            {
                return false;
            }

            exponent = negativeExponent ? -exponent : exponent;
        }

        if (i != text.Length)
        {
            return false;
        }

        var digits = string.Concat(intPart, fracPart).AsSpan().TrimStart('0');
        var trimmed = digits.TrimEnd('0');
        if (trimmed.IsEmpty)
        {
            return true;
        }

        var scale = fracPart.Length - exponent - (digits.Length - trimmed.Length);
        if (scale is < int.MinValue or > int.MaxValue)
        {
            overflow = true;
            return false;
        }

        var unscaled = BigInteger.Parse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture);
        result = new BigDecimal(negative ? -unscaled : unscaled, (int)scale);
        return true;
    }

    private long AdjustedExponent() => (long)DigitCount(BigInteger.Abs(this.Unscaled)) - 1 - this.Scale;
}
