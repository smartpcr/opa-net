// -----------------------------------------------------------------------
// <copyright file="GoBigFloat.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Emulates the parts of Go's math/big.Float (go/src/math/big: float.go, floatconv.go, ftoa.go, decimal.go; BSD-3-Clause)
// that OPA v1.23.0 uses for non-integer arithmetic: SetString, Add, Sub, Mul, Quo, Int and Text('f'|'g', -1), all with
// ToNearestEven rounding to a binary mantissa of a given precision.

namespace OpaNet.Rego.Runtime.Numerics;

using System.Globalization;
using System.Numerics;
using System.Text;

/// <summary>A binary floating-point value <c>±Mantissa·2^Exponent</c> rounded like Go's <c>big.Float</c>.</summary>
internal readonly struct GoBigFloat
{
    /// <summary>The mantissa precision Go gives a <c>big.Float</c> parsed by <c>SetString</c> or created by an operation on such values.</summary>
    public const int DefaultPrecision = 64;

    /// <summary>OPA's <c>maxNumberExp</c> (ast/term.go): numbers in exponent form beyond <c>2^±1e5</c> are "too big".</summary>
    public const long MaxNumberExp = 100_000;

    private const string TooBig = "number too big";

    private readonly bool isInf;

    private GoBigFloat(bool negative, BigInteger mantissa, long exponent, int precision, bool isInf = false)
    {
        this.isInf = isInf;
        if (isInf)
        {
            mantissa = BigInteger.Zero;
        }

        if (mantissa.IsZero)
        {
            exponent = 0;
        }
        else
        {
            var zeros = (long)BigInteger.TrailingZeroCount(mantissa);
            mantissa >>= (int)zeros;
            exponent += zeros;
        }

        this.Negative = negative;
        this.Mantissa = mantissa;
        this.Exponent = exponent;
        this.Precision = precision;
    }

    /// <summary>Gets a value indicating whether the sign bit is set (including <c>-0</c>).</summary>
    public bool Negative { get; }

    /// <summary>Gets the odd (or zero) magnitude mantissa.</summary>
    public BigInteger Mantissa { get; }

    /// <summary>Gets the binary exponent of the mantissa's least significant bit.</summary>
    public long Exponent { get; }

    /// <summary>Gets the mantissa precision in bits.</summary>
    public int Precision { get; }

    /// <summary>Gets a value indicating whether the value is zero.</summary>
    public bool IsZero => !this.isInf && this.Mantissa.IsZero;

    /// <summary>Gets a value indicating whether the value overflowed Go's int32 exponent range to <c>±Inf</c>.</summary>
    public bool IsInf => this.isInf;

    /// <summary>Gets a value indicating whether OPA's <c>validateNumber</c> calls the value "number too big".</summary>
    public bool IsTooBig => this.isInf || this.MantExp is > MaxNumberExp or < -MaxNumberExp;

    /// <summary>Gets a value indicating whether the value is an integer (Go's <c>IsInt</c>).</summary>
    public bool IsInt => this.IsZero || (!this.isInf && this.Exponent >= 0);

    /// <summary>Gets Go's <c>MantExp</c> exponent: the value is in <c>[2^(e-1), 2^e)</c>; zero for zero and infinity.</summary>
    public long MantExp => this.IsZero || this.isInf ? 0 : this.Exponent + (long)this.Mantissa.GetBitLength();

    /// <summary>Converts a number like <c>builtins.NumberToFloat</c>: Go's <c>SetString</c> on the number's JSON text.</summary>
    /// <exception cref="BuiltinException">
    /// The number is one OPA's parser and <c>NumberChecked</c> reject (<c>validateNumber</c>): an unparsable exponent, or an
    /// exponent form beyond <see cref="MaxNumberExp"/> or Go's int32 exponent range. Such numbers never reach upstream
    /// arithmetic, and computing with them would need unbounded memory.
    /// </exception>
    public static GoBigFloat FromNumber(RegoNumber number)
    {
        if (number.RawText is { } text)
        {
            GoBigFloat parsed;
            try
            {
                parsed = Parse(text);
            }
            catch (Exception ex) when (ex is FormatException or OverflowException)
            {
                throw new BuiltinException("invalid float");
            }

            return parsed.isInf || (text.AsSpan().IndexOfAny('e', 'E') >= 0 && parsed.IsTooBig) ? throw new BuiltinException(TooBig) : parsed;
        }

        if (number.Small is { } small)
        {
            return Rounded(small < 0, BigInteger.Abs(small), 0, DefaultPrecision, false);
        }

        var big = number.Big!.Value;
        var value = FromDecimal(big.Sign < 0, BigInteger.Abs(big.Unscaled), -(long)big.Scale);
        return value.isInf ? throw new BuiltinException(TooBig) : value;
    }

    /// <summary>Go's <c>new(big.Float).SetString(text)</c> for a JSON number literal.</summary>
    /// <exception cref="FormatException">The text is not a decimal literal, or its exponent overflows (Go's <c>!ok</c>).</exception>
    /// <exception cref="OverflowException">The decimal exponent does not fit in an <see cref="long"/>.</exception>
    public static GoBigFloat Parse(string text)
    {
        var i = 0;
        var negative = false;
        if (i < text.Length && text[i] is '+' or '-')
        {
            negative = text[i++] == '-';
        }

        var digits = new StringBuilder();
        long fraction = 0;
        var seenPoint = false;
        for (; i < text.Length && (char.IsAsciiDigit(text[i]) || (text[i] == '.' && !seenPoint)); i++)
        {
            if (text[i] == '.')
            {
                seenPoint = true;
                continue;
            }

            digits.Append(text[i]);
            fraction += seenPoint ? 1 : 0;
        }

        long exponent = 0;
        if (i < text.Length && text[i] is 'e' or 'E')
        {
            exponent = long.Parse(text.AsSpan(i + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            i = text.Length;
        }

        if (digits.Length == 0 || i != text.Length)
        {
            throw new FormatException($"invalid number literal '{text}'");
        }

        return FromDecimal(negative, BigInteger.Parse(digits.ToString(), CultureInfo.InvariantCulture), exponent - fraction);
    }

    /// <summary>Creates an exact integer with Go's <c>SetInt</c> precision: <c>max(bits, 64)</c>.</summary>
    public static GoBigFloat FromInteger(BigInteger value) =>
        new(value.Sign < 0, BigInteger.Abs(value), 0, Math.Max((int)BigInteger.Abs(value).GetBitLength(), DefaultPrecision));

    /// <summary>Go's <c>z.Add(x, y)</c>, rounding to <paramref name="precision"/> bits.</summary>
    public static GoBigFloat Add(GoBigFloat x, GoBigFloat y, int precision = DefaultPrecision)
    {
        if (x.isInf || y.isInf)
        {
            return Infinity(x.isInf ? x.Negative : y.Negative, precision);
        }

        if (x.IsZero && y.IsZero)
        {
            return new GoBigFloat(x.Negative && y.Negative, BigInteger.Zero, 0, precision);
        }

        var exponent = Math.Min(x.IsZero ? y.Exponent : x.Exponent, y.IsZero ? x.Exponent : y.Exponent);
        var sum = Signed(x, exponent) + Signed(y, exponent);
        return Rounded(sum.Sign < 0, BigInteger.Abs(sum), exponent, precision, false);
    }

    /// <summary>Go's <c>z.Sub(x, y)</c>.</summary>
    public static GoBigFloat Subtract(GoBigFloat x, GoBigFloat y, int precision = DefaultPrecision) =>
        Add(x, new GoBigFloat(!y.Negative, y.Mantissa, y.Exponent, y.Precision, y.isInf), precision);

    /// <summary>Go's <c>z.Mul(x, y)</c>.</summary>
    public static GoBigFloat Multiply(GoBigFloat x, GoBigFloat y, int precision = DefaultPrecision) =>
        x.isInf || y.isInf
            ? Infinity(x.Negative != y.Negative, precision)
            : x.IsZero || y.IsZero
            ? new GoBigFloat(x.Negative != y.Negative, BigInteger.Zero, 0, precision)
            : Rounded(x.Negative != y.Negative, x.Mantissa * y.Mantissa, x.Exponent + y.Exponent, precision, false);

    /// <summary>Go's <c>z.Quo(x, y)</c> for a nonzero divisor.</summary>
    /// <exception cref="BuiltinException">The divisor is zero (OPA's <c>divide by zero</c>).</exception>
    public static GoBigFloat Divide(GoBigFloat x, GoBigFloat y, int precision = DefaultPrecision)
    {
        if (y.IsZero)
        {
            throw new BuiltinException("divide by zero");
        }

        var negative = x.Negative != y.Negative;
        if (x.isInf)
        {
            return Infinity(negative, precision);
        }

        if (x.IsZero || y.isInf)
        {
            return new GoBigFloat(negative, BigInteger.Zero, 0, precision);
        }

        // Enough quotient bits for the rounding bit, with the remainder as the sticky bit.
        var shift = Math.Max(0, precision + 2 + (long)y.Mantissa.GetBitLength() - (long)x.Mantissa.GetBitLength());
        var quotient = BigInteger.DivRem(x.Mantissa << (int)shift, y.Mantissa, out var remainder);
        return Rounded(negative, quotient, x.Exponent - y.Exponent - shift, precision, !remainder.IsZero);
    }

    /// <summary>Go's <c>x.Int(nil)</c>: the value truncated toward zero and the sign of <c>result - x</c>.</summary>
    /// <exception cref="BuiltinException">The value is infinite or too large to hold as an integer.</exception>
    public BigInteger Truncate(out int accuracy)
    {
        BigInteger magnitude;
        var exact = true;
        if (this.isInf)
        {
            throw new BuiltinException(TooBig);
        }

        if (this.Exponent >= 0)
        {
            magnitude = this.Mantissa << Bits(this.Exponent);
        }
        else
        {
            magnitude = this.Exponent < -(long)this.Mantissa.GetBitLength() ? BigInteger.Zero : this.Mantissa >> Bits(-this.Exponent);
            exact = this.IsZero;
        }

        accuracy = exact ? 0 : this.Negative ? 1 : -1;
        return this.Negative ? -magnitude : magnitude;
    }

    /// <summary>The number OPA's <c>builtins.FloatToNumber</c> makes: <c>Text('f', -1)</c> for integers, else <c>Text('g', -1)</c>.</summary>
    /// <exception cref="BuiltinException">The value is infinite (Go's <c>Text</c> would print <c>+Inf</c>, not a number).</exception>
    public RegoNumber ToNumber() => RegoNumber.Parse(this.ToText());

    /// <summary>Go's shortest <c>Text</c> in the format <see cref="ToNumber"/> picks.</summary>
    public string ToText()
    {
        if (this.isInf)
        {
            throw new BuiltinException(TooBig);
        }

        var builder = new StringBuilder(this.Negative ? "-" : string.Empty);
        var d = DecimalOf(this.Mantissa, this.Exponent);
        if (!this.IsZero)
        {
            this.RoundShortest(d);
        }

        if (this.IsInt)
        {
            return FormatF(builder, Math.Max(d.Digits.Count - d.Exp, 0), d);
        }

        var exp = d.Exp - 1;
        if (exp < -4 || exp >= 6)
        {
            FormatE(builder, d.Digits.Count - 1, d);
            return builder.ToString();
        }

        return FormatF(builder, Math.Max(d.Digits.Count - d.Exp, 0), d);
    }

    // floatconv.go scan: the digits as an exact mantissa times 2^exp5, then one rounded Mul or Quo by 5^|exp5|
    // computed at precision + 64 bits.
    private static GoBigFloat FromDecimal(bool negative, BigInteger digits, long exp5)
    {
        if (digits.IsZero)
        {
            return new GoBigFloat(negative, BigInteger.Zero, 0, DefaultPrecision);
        }

        if (exp5 == 0)
        {
            return Rounded(negative, digits, 0, DefaultPrecision, false);
        }

        // scan applies 2^exp2 first and reports "exponent overflow" (SetString's !ok) outside Go's int32 exponent range.
        if (digits.GetBitLength() + exp5 is < int.MinValue or > int.MaxValue)
        {
            throw new FormatException("exponent overflow");
        }

        var exact = new GoBigFloat(negative, digits, exp5, int.MaxValue);
        var power = Pow5((ulong)Math.Abs(exp5), DefaultPrecision + 64);
        return exp5 < 0 ? Divide(exact, power) : Multiply(exact, power);
    }

    // floatconv.go pow5.
    private static GoBigFloat Pow5(ulong n, int precision)
    {
        const int Small = 27;
        if (n <= Small)
        {
            return new GoBigFloat(false, BigInteger.Pow(5, (int)n), 0, precision);
        }

        var z = new GoBigFloat(false, BigInteger.Pow(5, Small), 0, precision);
        var f = new GoBigFloat(false, 5, 0, precision + 64);
        for (n -= Small; n > 0; n >>= 1)
        {
            if ((n & 1) != 0)
            {
                z = Multiply(z, f, precision);
            }

            f = Multiply(f, f, precision + 64);
        }

        return z;
    }

    private static BigInteger Signed(GoBigFloat value, long exponent)
    {
        if (value.IsZero)
        {
            return BigInteger.Zero;
        }

        var aligned = value.Mantissa << Bits(value.Exponent - exponent);
        return value.Negative ? -aligned : aligned;
    }

    private static GoBigFloat Infinity(bool negative, int precision) => new(negative, BigInteger.Zero, 0, precision, isInf: true);

    // A shift or power of a magnitude: one beyond int range cannot be materialized, so it is an explicit error rather
    // than a silently truncated cast.
    private static int Bits(long n) => n is >= 0 and <= int.MaxValue ? (int)n : throw new BuiltinException(TooBig);

    // ToNearestEven rounding of magnitude·2^exponent (plus a sticky fraction below it) to precision bits; a result beyond
    // Go's int32 exponent range overflows to ±Inf or underflows to ±0, as big.Float does.
    private static GoBigFloat Rounded(bool negative, BigInteger magnitude, long exponent, int precision, bool sticky)
    {
        if (magnitude.IsZero)
        {
            return new GoBigFloat(false, BigInteger.Zero, 0, precision);
        }

        var excess = (long)magnitude.GetBitLength() - precision;
        if (excess > 0)
        {
            var shift = (int)excess;
            var kept = magnitude >> shift;
            var half = !(magnitude >> (shift - 1)).IsEven;
            var rest = sticky || !(magnitude & ((BigInteger.One << (shift - 1)) - 1)).IsZero;
            magnitude = half && (rest || !kept.IsEven) ? kept + 1 : kept;
            exponent += shift;
        }

        return ((long)magnitude.GetBitLength() + exponent) switch
        {
            > int.MaxValue => Infinity(negative, precision),
            < int.MinValue => new GoBigFloat(negative, BigInteger.Zero, 0, precision),
            _ => new GoBigFloat(negative, magnitude, exponent, precision),
        };
    }

    // decimal.go init: the digits of mantissa·2^exponent with trailing zeros trimmed; value = 0.digits × 10^Exp.
    private static Dec DecimalOf(BigInteger mantissa, long exponent)
    {
        if (mantissa.IsZero)
        {
            return new Dec(new List<char>(), 0);
        }

        var scale = 0L;
        if (exponent >= 0)
        {
            mantissa <<= Bits(exponent);
        }
        else
        {
            mantissa *= BigInteger.Pow(5, Bits(-exponent));
            scale = -exponent;
        }

        var text = mantissa.ToString(CultureInfo.InvariantCulture);
        var d = new Dec(text.TrimEnd('0').ToList(), checked((int)(text.Length - scale)));
        return d;
    }

    // ftoa.go roundShortest.
    private void RoundShortest(Dec d)
    {
        var mant = this.Mantissa;
        var exp = this.Exponent;
        var s = (long)mant.GetBitLength() - (this.Precision + 1L);
        mant = s < 0 ? mant << Bits(-s) : mant >> Bits(s);
        exp += s;

        var lower = DecimalOf(mant - 1, exp);
        var upper = DecimalOf(mant + 1, exp);
        var inclusive = (mant & 2).IsZero;
        for (var i = 0; i < d.Digits.Count; i++)
        {
            var m = d.Digits[i];
            var l = lower.At(i);
            var u = upper.At(i);
            var okdown = l != m || (inclusive && i + 1 == lower.Digits.Count);
            var okup = m != u && (inclusive || m + 1 < u || i + 1 < upper.Digits.Count || (i >= upper.Digits.Count && m < '9'));
            if (okdown && okup)
            {
                d.Round(i + 1);
                return;
            }

            if (okdown)
            {
                d.RoundDown(i + 1);
                return;
            }

            if (okup)
            {
                d.RoundUp(i + 1);
                return;
            }
        }
    }

    // ftoa.go fmtF.
    private static string FormatF(StringBuilder builder, int prec, Dec d)
    {
        if (d.Exp > 0)
        {
            var m = Math.Min(d.Digits.Count, d.Exp);
            builder.Append(d.Digits.Take(m).ToArray()).Append('0', d.Exp - m);
        }
        else
        {
            builder.Append('0');
        }

        if (prec > 0)
        {
            builder.Append('.');
            for (var i = 0; i < prec; i++)
            {
                builder.Append(d.At(d.Exp + i));
            }
        }

        return builder.ToString();
    }

    // ftoa.go fmtE: d.ddde±dd.
    private static void FormatE(StringBuilder builder, int prec, Dec d)
    {
        builder.Append(d.Digits.Count > 0 ? d.Digits[0] : '0');
        if (prec > 0)
        {
            builder.Append('.');
            for (var i = 1; i <= prec; i++)
            {
                builder.Append(d.At(i));
            }
        }

        var exp = d.Digits.Count > 0 ? d.Exp - 1L : 0L;
        builder.Append('e').Append(exp < 0 ? '-' : '+');
        exp = Math.Abs(exp);
        builder.Append(exp < 10 ? "0" : string.Empty).Append(exp.ToString(CultureInfo.InvariantCulture));
    }

    // decimal.go decimal: mantissa digits (no trailing zeros) and the decimal point position.
    private sealed class Dec(List<char> digits, int exp)
    {
        public List<char> Digits { get; } = digits;

        public int Exp { get; private set; } = exp;

        public char At(int i) => i >= 0 && i < this.Digits.Count ? this.Digits[i] : '0';

        public void Round(int n)
        {
            if (n < 0 || n >= this.Digits.Count)
            {
                return;
            }

            // shouldRoundUp: exactly halfway rounds to even.
            var up = this.Digits[n] == '5' && n + 1 == this.Digits.Count
                ? n > 0 && ((this.Digits[n - 1] - '0') & 1) != 0
                : this.Digits[n] >= '5';
            if (up)
            {
                this.RoundUp(n);
            }
            else
            {
                this.RoundDown(n);
            }
        }

        public void RoundUp(int n)
        {
            if (n < 0 || n >= this.Digits.Count)
            {
                return;
            }

            while (n > 0 && this.Digits[n - 1] >= '9')
            {
                n--;
            }

            if (n == 0)
            {
                this.Digits.Clear();
                this.Digits.Add('1');
                this.Exp++;
                return;
            }

            this.Digits[n - 1]++;
            this.Digits.RemoveRange(n, this.Digits.Count - n);
        }

        public void RoundDown(int n)
        {
            if (n < 0 || n >= this.Digits.Count)
            {
                return;
            }

            this.Digits.RemoveRange(n, this.Digits.Count - n);
            while (this.Digits.Count > 0 && this.Digits[^1] == '0')
            {
                this.Digits.RemoveAt(this.Digits.Count - 1);
            }

            if (this.Digits.Count == 0)
            {
                this.Exp = 0;
            }
        }
    }
}
