// -----------------------------------------------------------------------
// <copyright file="GoFmt.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from golang/go src/fmt/print.go (doPrintf), src/fmt/format.go, src/strconv/ftoa.go, src/strconv/quote.go
// (go1.24) and src/math/big/intconv.go (Int.Format), BSD-3-Clause. Only the operand types OPA's sprintf passes are
// supported: int (long), *big.Int (BigInteger), float64 (double) and string.

namespace OpaNet.Rego.Runtime;

using System.Globalization;
using System.Numerics;
using System.Text;

/// <summary>Go <c>fmt.Sprintf</c> for the <c>sprintf</c> builtin (R-5: never <c>string.Format</c>).</summary>
internal sealed partial class GoFmt
{
    private const string LowerDigits = "0123456789abcdefx";
    private const string UpperDigits = "0123456789ABCDEFX";

    private readonly StringBuilder buf = new();
    private bool sharp, zero, plus, minus, space, sharpV, plusV, widPresent, precPresent;
    private int wid, prec;

    public static string Sprintf(string format, IReadOnlyList<object> args)
    {
        var p = new GoFmt();
        p.DoPrintf(format, args);
        return p.buf.ToString();
    }

    /// <summary>Go <c>strconv.Quote</c> (or <c>QuoteToASCII</c>) with the given quote character.</summary>
    public static string Quote(string s, char quote = '"', bool asciiOnly = false)
    {
        var sb = new StringBuilder().Append(quote);
        foreach (var r in s.EnumerateRunes())
        {
            AppendEscapedRune(sb, r.Value, quote, asciiOnly);
        }

        return sb.Append(quote).ToString();
    }

    private static void AppendEscapedRune(StringBuilder sb, int r, char quote, bool asciiOnly)
    {
        if (r == quote || r == '\\')
        {
            sb.Append('\\').Append((char)r);
            return;
        }

        if (asciiOnly ? r < 0x80 && IsPrint(r) : IsPrint(r))
        {
            sb.Append(char.ConvertFromUtf32(r));
            return;
        }

        sb.Append(r switch
        {
            '\a' => "\\a", '\b' => "\\b", '\f' => "\\f", '\n' => "\\n", '\r' => "\\r", '\t' => "\\t", '\v' => "\\v",
            < ' ' or 0x7f => $"\\x{r:x2}",
            < 0x10000 => $"\\u{r:x4}",
            _ => $"\\U{r:x8}",
        });
    }

    // unicode.IsPrint: letters, marks, numbers, punctuation, symbols and the ASCII space.
    private static bool IsPrint(int r) => r == ' ' || CharUnicodeInfo.GetUnicodeCategory(r) switch
    {
        <= UnicodeCategory.OtherNumber => true, // Lu..No: letters, marks and numbers.
        >= UnicodeCategory.ConnectorPunctuation and <= UnicodeCategory.OtherSymbol => true,
        _ => false,
    };

    private static bool CanBackquote(string s) =>
        !s.EnumerateRunes().Any(r => r.Value == '`' || r.Value == 0xFEFF || r.Value == 0x7F || (r.Value < ' ' && r.Value != '\t'));

    private static string GoTypeName(object arg) => arg switch
    {
        long => "int",
        BigInteger => "*big.Int",
        double => "float64",
        _ => "string",
    };

    private static (int Value, bool Ok) ParseNum(string s, ref int i)
    {
        int num = 0, start = i;
        for (; i < s.Length && s[i] is >= '0' and <= '9'; i++)
        {
            if (num > 1_000_000)
            {
                i = s.Length;
                return (0, false);
            }

            num = (num * 10) + (s[i] - '0');
        }

        return (num, i > start);
    }

    private void DoPrintf(string format, IReadOnlyList<object> a)
    {
        int end = format.Length, argNum = 0;
        var reordered = false;
        for (var i = 0; i < end;)
        {
            var goodArgNum = true;
            var lasti = i;
            while (i < end && format[i] != '%')
            {
                i++;
            }

            this.buf.Append(format, lasti, i - lasti);
            if (i >= end)
            {
                break;
            }

            i++;
            this.sharp = this.zero = this.plus = this.minus = this.space = this.sharpV = this.plusV = false;
            this.widPresent = this.precPresent = false;
            this.wid = this.prec = 0;
            for (; i < end && format[i] is '#' or '0' or '+' or '-' or ' '; i++)
            {
                _ = format[i] switch
                {
                    '#' => this.sharp = true,
                    '0' => this.zero = true,
                    '+' => this.plus = true,
                    '-' => this.minus = true,
                    _ => this.space = true,
                };
            }

            var afterIndex = this.ArgNumber(ref argNum, format, ref i, a.Count, ref reordered, ref goodArgNum);
            if (i < end && format[i] == '*')
            {
                i++;
                (this.wid, this.widPresent) = IntFromArg(a, ref argNum);
                if (!this.widPresent)
                {
                    this.buf.Append("%!(BADWIDTH)");
                }

                if (this.wid < 0)
                {
                    this.wid = -this.wid;
                    this.minus = true;
                    this.zero = false;
                }

                afterIndex = false;
            }
            else
            {
                (this.wid, this.widPresent) = ParseNum(format, ref i);
                goodArgNum &= !(afterIndex && this.widPresent);
            }

            if (i + 1 < end && format[i] == '.')
            {
                i++;
                goodArgNum &= !afterIndex;
                afterIndex = this.ArgNumber(ref argNum, format, ref i, a.Count, ref reordered, ref goodArgNum);
                if (i < end && format[i] == '*')
                {
                    i++;
                    (this.prec, this.precPresent) = IntFromArg(a, ref argNum);
                    if (this.prec < 0)
                    {
                        (this.prec, this.precPresent) = (0, false);
                    }

                    if (!this.precPresent)
                    {
                        this.buf.Append("%!(BADPREC)");
                    }

                    afterIndex = false;
                }
                else
                {
                    (this.prec, this.precPresent) = ParseNum(format, ref i);
                    this.precPresent = true;
                }
            }

            if (!afterIndex)
            {
                this.ArgNumber(ref argNum, format, ref i, a.Count, ref reordered, ref goodArgNum);
            }

            if (i >= end)
            {
                this.buf.Append("%!(NOVERB)");
                break;
            }

            var verb = Rune.GetRuneAt(format, i);
            i += verb.Utf16SequenceLength;
            if (verb.Value == '%')
            {
                this.buf.Append('%');
            }
            else if (!goodArgNum)
            {
                this.buf.Append("%!").Append(verb.ToString()).Append("(BADINDEX)");
            }
            else if (argNum >= a.Count)
            {
                this.buf.Append("%!").Append(verb.ToString()).Append("(MISSING)");
            }
            else
            {
                if (verb.Value == 'v')
                {
                    (this.sharpV, this.sharp, this.plusV, this.plus) = (this.sharp, false, this.plus, false);
                }

                this.PrintArg(a[argNum++], verb.Value);
            }
        }

        if (!reordered && argNum < a.Count)
        {
            this.sharp = this.zero = this.plus = this.minus = this.space = this.sharpV = this.plusV = false;
            this.widPresent = this.precPresent = false;
            this.buf.Append("%!(EXTRA ");
            for (var k = argNum; k < a.Count; k++)
            {
                this.buf.Append(k > argNum ? ", " : string.Empty).Append(GoTypeName(a[k])).Append('=');
                this.PrintArg(a[k], 'v');
            }

            this.buf.Append(')');
        }
    }

    private static (int Value, bool Ok) IntFromArg(IReadOnlyList<object> a, ref int argNum)
    {
        if (argNum >= a.Count)
        {
            return (0, false);
        }

        var arg = a[argNum++];
        return arg is long n && n is >= -1_000_000 and <= 1_000_000 ? ((int)n, true) : (0, false);
    }

    // print.go argNumber/parseArgNumber: an explicit "[n]" (1-based) argument index.
    private bool ArgNumber(ref int argNum, string format, ref int i, int numArgs, ref bool reordered, ref bool goodArgNum)
    {
        if (i >= format.Length || format[i] != '[')
        {
            return false;
        }

        reordered = true;
        var close = format.IndexOf(']', i + 1);
        if (format.Length - i < 3 || close < 0)
        {
            i++;
            goodArgNum = false;
            return false;
        }

        var j = i + 1;
        var (index, ok) = ParseNum(format, ref j);
        ok &= j == close;
        i = close + 1;
        if (ok && index - 1 >= 0 && index - 1 < numArgs)
        {
            argNum = index - 1;
            return true;
        }

        goodArgNum = false;
        return ok;
    }

    private void PrintArg(object arg, int verb)
    {
        switch (arg)
        {
            case long n:
                this.FormatInt(n, verb);
                break;
            case BigInteger b:
                this.FormatBigInt(b, verb);
                break;
            case double d:
                this.FormatFloat(d, verb);
                break;
            default:
                this.FormatString((string)arg, verb);
                break;
        }
    }

    private void BadVerb(object arg, int verb)
    {
        this.buf.Append("%!").Append(char.ConvertFromUtf32(verb)).Append('(').Append(GoTypeName(arg)).Append('=');
        this.PrintArg(arg, 'v');
        this.buf.Append(')');
    }

    private void WritePadding(int n) => this.buf.Append(this.zero && !this.minus ? '0' : ' ', Math.Max(n, 0));

    private void Pad(string s)
    {
        if (!this.widPresent || this.wid == 0)
        {
            this.buf.Append(s);
            return;
        }

        var width = this.wid - s.EnumerateRunes().Count();
        if (this.minus)
        {
            this.buf.Append(s);
            this.WritePadding(width);
        }
        else
        {
            this.WritePadding(width);
            this.buf.Append(s);
        }
    }

    private void PadNoZero(string s)
    {
        var oldZero = this.zero;
        this.zero = false;
        this.Pad(s);
        this.zero = oldZero;
    }

    private string Truncate(string s)
    {
        if (!this.precPresent)
        {
            return s;
        }

        var n = this.prec;
        var sb = new StringBuilder();
        foreach (var r in s.EnumerateRunes())
        {
            if (n-- <= 0)
            {
                break;
            }

            sb.Append(r.ToString());
        }

        return sb.ToString();
    }

    private void FormatString(string s, int verb)
    {
        switch (verb)
        {
            case 'v' when this.sharpV:
            case 'q':
                s = this.Truncate(s);
                this.Pad(this.sharp && CanBackquote(s) ? $"`{s}`" : Quote(s, '"', this.plus));
                break;
            case 'v' or 's':
                this.Pad(this.Truncate(s));
                break;
            case 'x' or 'X':
                this.FormatHexBytes(Encoding.UTF8.GetBytes(s), verb == 'x' ? LowerDigits : UpperDigits);
                break;
            default:
                this.BadVerb(s, verb);
                break;
        }
    }

    // format.go fmtSbx.
    private void FormatHexBytes(byte[] bytes, string digits)
    {
        var length = this.precPresent && this.prec < bytes.Length ? this.prec : bytes.Length;
        var width = 2 * length;
        if (width == 0)
        {
            if (this.widPresent)
            {
                this.WritePadding(this.wid);
            }

            return;
        }

        width = this.space ? (this.sharp ? width * 2 : width) + length - 1 : this.sharp ? width + 2 : width;
        if (this.widPresent && this.wid > width && !this.minus)
        {
            this.WritePadding(this.wid - width);
        }

        if (this.sharp)
        {
            this.buf.Append('0').Append(digits[16]);
        }

        for (var i = 0; i < length; i++)
        {
            if (this.space && i > 0)
            {
                this.buf.Append(' ');
                if (this.sharp)
                {
                    this.buf.Append('0').Append(digits[16]);
                }
            }

            this.buf.Append(digits[bytes[i] >> 4]).Append(digits[bytes[i] & 0xF]);
        }

        if (this.widPresent && this.wid > width && this.minus)
        {
            this.WritePadding(this.wid - width);
        }
    }
}
