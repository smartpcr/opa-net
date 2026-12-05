// -----------------------------------------------------------------------
// <copyright file="GoFmt.Numbers.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from golang/go src/fmt/format.go (fmtInteger, fmtUnicode, fmtFloat), src/strconv/ftoa.go (%e %f %g %x digit
// layout, decimal rounding) and src/math/big/intconv.go (go1.24), BSD-3-Clause.

namespace OpaNet.Rego.Runtime;

using System.Globalization;
using System.Numerics;
using System.Text;

/// <content>Integer, big-integer and float64 verbs.</content>
internal sealed partial class GoFmt
{
    private static string ToBase(BigInteger magnitude, int radix, string digits)
    {
        if (magnitude.IsZero)
        {
            return "0";
        }

        var chars = new StringBuilder();
        while (!magnitude.IsZero)
        {
            magnitude = BigInteger.DivRem(magnitude, radix, out var digit);
            chars.Insert(0, digits[(int)digit]);
        }

        return chars.ToString();
    }

    private void FormatInt(long n, int verb)
    {
        switch (verb)
        {
            case 'v' or 'd':
                this.FmtInteger(n, 10, verb, LowerDigits);
                break;
            case 'b':
                this.FmtInteger(n, 2, verb, LowerDigits);
                break;
            case 'o' or 'O':
                this.FmtInteger(n, 8, verb, LowerDigits);
                break;
            case 'x' or 'X':
                this.FmtInteger(n, 16, verb, verb == 'x' ? LowerDigits : UpperDigits);
                break;
            case 'c':
                this.Pad(char.ConvertFromUtf32(ToRune(n)));
                break;
            case 'q':
                var quoted = new StringBuilder().Append('\'');
                AppendEscapedRune(quoted, ToRune(n), '\'', this.plus);
                this.Pad(quoted.Append('\'').ToString());
                break;
            case 'U':
                this.FmtUnicode(unchecked((ulong)n));
                break;
            default:
                this.BadVerb(n, verb);
                break;
        }

        // utf8.AppendRune: values beyond U+10FFFF (negatives are huge as uint64) and surrogates become U+FFFD.
        static int ToRune(long n) => n is < 0 or > 0x10FFFF or (>= 0xD800 and <= 0xDFFF) ? 0xFFFD : (int)n;
    }

    // format.go fmtInteger.
    private void FmtInteger(long n, int radix, int verb, string digits)
    {
        var negative = n < 0;
        var magnitude = BigInteger.Abs(n);
        var prec = 0;
        if (this.precPresent)
        {
            prec = this.prec;
            if (prec == 0 && magnitude.IsZero)
            {
                var oldZero = this.zero;
                this.zero = false;
                this.WritePadding(this.wid);
                this.zero = oldZero;
                return;
            }
        }
        else if (this.zero && !this.minus && this.widPresent)
        {
            prec = negative || this.plus || this.space ? this.wid - 1 : this.wid;
        }

        var text = ToBase(magnitude, radix, digits).PadLeft(prec, '0');
        if (this.sharp)
        {
            text = radix switch
            {
                2 => "0b" + text,
                8 when text[0] != '0' => "0" + text,
                16 => "0" + digits[16] + text,
                _ => text,
            };
        }

        text = (verb == 'O' ? "0o" : string.Empty) + text;
        text = (negative ? "-" : this.plus ? "+" : this.space ? " " : string.Empty) + text;
        this.PadNoZero(text);
    }

    // format.go fmtUnicode: "U+0078", or "U+0078 'x'" with '#'.
    private void FmtUnicode(ulong u)
    {
        var prec = this.precPresent && this.prec > 4 ? this.prec : 4;
        var text = "U+" + u.ToString("X", CultureInfo.InvariantCulture).PadLeft(prec, '0');
        if (this.sharp && u <= 0x10FFFF && !(u is >= 0xD800 and <= 0xDFFF) && IsPrint((int)u))
        {
            text += $" '{char.ConvertFromUtf32((int)u)}'";
        }

        this.PadNoZero(text);
    }

    // math/big Int.Format.
    private void FormatBigInt(BigInteger x, int verb)
    {
        var radix = verb switch { 'b' => 2, 'o' or 'O' => 8, 'd' or 's' or 'v' => 10, 'x' or 'X' => 16, _ => 0 };
        if (radix == 0)
        {
            this.buf.Append("%!").Append(char.ConvertFromUtf32(verb)).Append("(big.Int=").Append(x.ToString(CultureInfo.InvariantCulture)).Append(')');
            return;
        }

        var sign = x.Sign < 0 ? "-" : this.plus || this.plusV ? "+" : this.space ? " " : string.Empty;
        var prefix = !(this.sharp || this.sharpV) ? string.Empty : verb switch
        {
            'b' => "0b", 'o' => "0", 'x' => "0x", 'X' => "0X", _ => string.Empty,
        };
        prefix = verb == 'O' ? "0o" : prefix;
        var digits = ToBase(BigInteger.Abs(x), radix, verb == 'X' ? UpperDigits : LowerDigits);
        int left = 0, zeros = 0, right = 0;
        if (this.precPresent)
        {
            if (digits.Length < this.prec)
            {
                zeros = this.prec - digits.Length;
            }
            else if (digits == "0" && this.prec == 0)
            {
                return;
            }
        }

        var length = sign.Length + prefix.Length + zeros + digits.Length;
        if (this.widPresent && length < this.wid)
        {
            var d = this.wid - length;
            _ = this.minus ? right = d : this.zero && !this.precPresent ? zeros = d : left = d;
        }

        this.buf.Append(' ', left).Append(sign).Append(prefix).Append('0', zeros).Append(digits).Append(' ', right);
    }

    private void FormatFloat(double v, int verb)
    {
        switch (verb)
        {
            case 'v':
                this.FmtFloat(v, 'g', -1);
                break;
            case 'b' or 'g' or 'G' or 'x' or 'X':
                this.FmtFloat(v, verb, -1);
                break;
            case 'f' or 'e' or 'E':
                this.FmtFloat(v, verb, 6);
                break;
            case 'F':
                this.FmtFloat(v, 'f', 6);
                break;
            default:
                this.BadVerb(v, verb);
                break;
        }
    }

    // format.go fmtFloat.
    private void FmtFloat(double v, int verb, int prec)
    {
        prec = this.precPresent ? this.prec : prec;
        var num = AppendFloat(v, (char)verb, prec);
        num = num[0] is '-' or '+' ? num : "+" + num;
        if (this.space && num[0] == '+' && !this.plus)
        {
            num = " " + num[1..];
        }

        if (num[1] is 'I' or 'N')
        {
            var oldZero = this.zero;
            this.zero = false;
            this.Pad(num[1] == 'N' && !this.space && !this.plus ? num[1..] : num);
            this.zero = oldZero;
            return;
        }

        if (this.sharp && verb != 'b')
        {
            num = Alternate(num, verb, prec);
        }

        if (!this.plus && num[0] == '+')
        {
            this.Pad(num[1..]);
        }
        else if (this.zero && !this.minus && this.widPresent && this.wid > num.Length)
        {
            this.buf.Append(num[0]);
            this.WritePadding(this.wid - num.Length);
            this.buf.Append(num, 1, num.Length - 1);
        }
        else
        {
            this.Pad(num);
        }
    }

    // strconv.FormatFloat(v, fmt, prec, 64) for fmt in b, e, E, f, g, G.
    private static string AppendFloat(double v, char fmt, int prec)
    {
        if (double.IsNaN(v))
        {
            return "NaN";
        }

        var neg = double.IsNegative(v);
        if (double.IsInfinity(v))
        {
            return neg ? "-Inf" : "+Inf";
        }

        if (fmt is 'b' or 'x' or 'X')
        {
            var bits = BitConverter.DoubleToInt64Bits(v);
            var exp = (int)((bits >> 52) & 0x7FF);
            var mant = bits & ((1L << 52) - 1);
            _ = exp == 0 ? exp++ : mant |= 1L << 52;
            if (fmt != 'b')
            {
                return FmtX(neg, (ulong)mant, exp - 1023, prec, fmt);
            }

            exp -= 1075;
            return $"{(neg ? "-" : string.Empty)}{mant}p{(exp >= 0 ? "+" : "-")}{Math.Abs(exp)}";
        }

        var shortest = prec < 0;
        var (d, dp) = shortest ? ShortestDecimal(Math.Abs(v)) : ExactDecimal(Math.Abs(v));
        if (shortest)
        {
            prec = fmt switch { 'e' or 'E' => Math.Max(d.Length - 1, 0), 'f' => Math.Max(d.Length - dp, 0), _ => d.Length };
        }
        else
        {
            (d, dp) = fmt switch
            {
                'f' => Round(d, dp, dp + prec),
                'e' or 'E' => Round(d, dp, prec + 1),
                _ => Round(d, dp, prec = Math.Max(prec, 1)),
            };
        }

        var sb = new StringBuilder(neg ? "-" : string.Empty);
        if (fmt is 'e' or 'E')
        {
            return FmtE(sb, d, dp, prec, fmt);
        }

        if (fmt == 'f')
        {
            return FmtF(sb, d, dp, prec);
        }

        var eprec = shortest ? 6 : prec > d.Length && d.Length >= dp ? d.Length : prec;
        if (dp - 1 < -4 || dp - 1 >= eprec)
        {
            return FmtE(sb, d, dp, Math.Min(prec, d.Length) - 1, (char)(fmt + 'e' - 'g'));
        }

        return FmtF(sb, d, dp, Math.Max((prec > dp ? d.Length : prec) - dp, 0));
    }

    // strconv/ftoa.go fmtX: -0x1.yyyyp±dd, or 0x0p+00 for zero.
    private static string FmtX(bool neg, ulong mant, int exp, int prec, char fmt)
    {
        if (mant == 0)
        {
            exp = 0;
        }

        mant <<= 60 - 52;
        while (mant != 0 && (mant & (1UL << 60)) == 0)
        {
            mant <<= 1;
            exp--;
        }

        if (prec is >= 0 and < 15)
        {
            var shift = prec * 4;
            var extra = (mant << shift) & ((1UL << 60) - 1);
            mant >>= 60 - shift;
            if ((extra | (mant & 1)) > 1UL << 59)
            {
                mant++;
            }

            mant <<= 60 - shift;
            if ((mant & (1UL << 61)) != 0)
            {
                mant >>= 1;
                exp++;
            }
        }

        var hex = fmt == 'X' ? UpperDigits : LowerDigits;
        var sb = new StringBuilder(neg ? "-" : string.Empty).Append('0').Append(fmt).Append((char)('0' + (int)((mant >> 60) & 1)));
        mant <<= 4;
        if ((prec < 0 && mant != 0) || prec > 0)
        {
            sb.Append('.');
            for (var i = 0; prec < 0 ? mant != 0 : i < prec; i++)
            {
                sb.Append(hex[(int)((mant >> 60) & 15)]);
                mant <<= 4;
            }
        }

        sb.Append(fmt == 'X' ? 'P' : 'p').Append(exp < 0 ? '-' : '+');
        return sb.Append(Math.Abs(exp).ToString("00", CultureInfo.InvariantCulture)).ToString();
    }

    // format.go fmtFloat '#' handling: always print a decimal point and, for %g/%x, keep trailing zeros.
    private static string Alternate(string num, int verb, int prec)
    {
        var digits = verb is 'v' or 'g' or 'G' or 'x' ? (prec == -1 ? 6 : prec) : 0;
        var tail = string.Empty;
        bool hasDecimalPoint = false, sawNonzeroDigit = false;
        for (var i = 1; i < num.Length; i++)
        {
            var c = num[i];
            if (c == '.')
            {
                hasDecimalPoint = true;
            }
            else if (c is 'p' or 'P' || (c is 'e' or 'E' && verb is not ('x' or 'X')))
            {
                tail = num[i..];
                num = num[..i];
            }
            else
            {
                sawNonzeroDigit |= c != '0';
                digits -= sawNonzeroDigit ? 1 : 0;
            }
        }

        if (!hasDecimalPoint)
        {
            digits -= num.Length == 2 && num[1] == '0' ? 1 : 0;
            num += ".";
        }

        return num + new string('0', Math.Max(digits, 0)) + tail;
    }

    private static string FmtE(StringBuilder sb, string d, int dp, int prec, char fmt)
    {
        sb.Append(d.Length == 0 ? '0' : d[0]);
        if (prec > 0)
        {
            sb.Append('.').Append(d, Math.Min(1, d.Length), Math.Max(Math.Min(d.Length, prec + 1) - 1, 0));
            sb.Append('0', prec + 1 - Math.Max(Math.Min(d.Length, prec + 1), 1));
        }

        var exp = d.Length == 0 ? 0 : dp - 1;
        return sb.Append(fmt).Append(exp < 0 ? '-' : '+').Append(Math.Abs(exp).ToString("00", CultureInfo.InvariantCulture)).ToString();
    }

    private static string FmtF(StringBuilder sb, string d, int dp, int prec)
    {
        if (dp > 0)
        {
            var m = Math.Min(d.Length, dp);
            sb.Append(d, 0, m).Append('0', dp - m);
        }
        else
        {
            sb.Append('0');
        }

        if (prec > 0)
        {
            sb.Append('.');
            for (var i = 1; i <= prec; i++)
            {
                var j = dp + i - 1;
                sb.Append(j >= 0 && j < d.Length ? d[j] : '0');
            }
        }

        return sb.ToString();
    }

    // The shortest round-tripping digits (Go's Ryu path) and decimal point position, from .NET's "R" format.
    private static (string Digits, int Dp) ShortestDecimal(double v)
    {
        var text = v.ToString("R", CultureInfo.InvariantCulture);
        var e = text.IndexOfAny(['E', 'e']);
        var exp = e < 0 ? 0 : int.Parse(text[(e + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        var mantissa = e < 0 ? text : text[..e];
        var point = mantissa.IndexOf('.');
        var digits = mantissa.Replace(".", string.Empty, StringComparison.Ordinal);
        return Normalize(digits, (point < 0 ? mantissa.Length : point) + exp);
    }

    // The exact decimal expansion of a finite non-negative double.
    private static (string Digits, int Dp) ExactDecimal(double v)
    {
        var bits = BitConverter.DoubleToInt64Bits(v);
        var exp = (int)((bits >> 52) & 0x7FF);
        var mant = new BigInteger(bits & ((1L << 52) - 1));
        _ = exp == 0 ? exp++ : mant += BigInteger.One << 52;
        exp -= 1075;
        if (exp >= 0)
        {
            var integer = (mant << exp).ToString(CultureInfo.InvariantCulture);
            return Normalize(integer, integer.Length);
        }

        var scaled = (mant * BigInteger.Pow(5, -exp)).ToString(CultureInfo.InvariantCulture);
        return Normalize(scaled, scaled.Length + exp);
    }

    private static (string Digits, int Dp) Normalize(string digits, int dp)
    {
        var lead = digits.Length - digits.TrimStart('0').Length;
        digits = digits.Trim('0');
        return digits.Length == 0 ? (string.Empty, 0) : (digits, dp - lead);
    }

    // strconv decimal.Round: round half to even on an exact tie; nd outside [0, len) leaves the digits alone.
    private static (string Digits, int Dp) Round(string d, int dp, int nd)
    {
        if (nd < 0 || nd >= d.Length)
        {
            return (d, dp);
        }

        var up = d[nd] == '5' && nd + 1 == d.Length ? nd > 0 && (d[nd - 1] - '0') % 2 == 1 : d[nd] >= '5';
        if (!up)
        {
            return Normalize(d[..nd], dp);
        }

        var i = nd - 1;
        while (i >= 0 && d[i] == '9')
        {
            i--;
        }

        return i < 0 ? ("1", dp + 1) : (d[..i] + (char)(d[i] + 1), dp);
    }
}
