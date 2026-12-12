// -----------------------------------------------------------------------
// <copyright file="NumberBuiltins.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/topdown/arithmetic.go, numbers.go and casts.go at commit 7c0ba9d (v1.23.0),
// Apache-2.0. Integer arithmetic is exact; anything else goes through GoBigFloat, upstream's 64-bit big.Float, so results
// round and print like `opa eval` (A6).

namespace OpaNet.Rego.Runtime;

using System.Globalization;
using System.Numerics;
using System.Text;
using OpaNet.Rego.Runtime.Numerics;

/// <summary>Numbers: arithmetic operators, rounding, <c>numbers.range</c>, <c>to_number</c> and <c>format_int</c>.</summary>
internal static class NumberBuiltins
{
    private enum RoundMode
    {
        HalfAwayFromZero,
        Ceiling,
        Floor,
    }

    public static void Register(IBuiltinRegistryBuilder builder)
    {
        builder.Add(new FuncBuiltin("plus", (_, a) => Plus(Operands.Number(a[0], 1), Operands.Number(a[1], 2))));
        builder.Add(new FuncBuiltin("minus", (_, a) => Minus(a[0], a[1])));
        builder.Add(new FuncBuiltin("mul", (_, a) => Multiply(Operands.Number(a[0], 1), Operands.Number(a[1], 2))));
        builder.Add(new FuncBuiltin("div", (_, a) => Divide(Operands.Number(a[0], 1), Operands.Number(a[1], 2))));
        builder.Add(new FuncBuiltin("rem", (_, a) => Remainder(Operands.Number(a[0], 1), Operands.Number(a[1], 2))));
        builder.Add(new FuncBuiltin("abs", (_, a) => Abs(Operands.Number(a[0], 1))));
        builder.Add(new FuncBuiltin("round", (_, a) => Round(a[0], RoundMode.HalfAwayFromZero)));
        builder.Add(new FuncBuiltin("ceil", (_, a) => Round(a[0], RoundMode.Ceiling)));
        builder.Add(new FuncBuiltin("floor", (_, a) => Round(a[0], RoundMode.Floor)));
        builder.Add(new FuncBuiltin("numbers.range", (ctx, a) => Range(ctx, Operands.Integer(a[0], 1), Operands.Integer(a[1], 2))));
        builder.Add(new FuncBuiltin("to_number", (_, a) => ToNumber(a[0])));
        builder.Add(new FuncBuiltin("format_int", (_, a) => FormatInt(Operands.Number(a[0], 1), Operands.Number(a[1], 2))));
    }

    // arithmetic.go builtinMinus: numbers subtract, sets diff; the operand errors name whichever kind operand 1 is.
    private static RegoValue Minus(RegoValue left, RegoValue right) => (left, right) switch
    {
        (RegoNumber a, RegoNumber b) => Subtract(a, b),
        (RegoSet a, RegoSet b) => new RegoSet(a.Items.Where(x => !b.Contains(x))),
        (RegoNumber or RegoSet, _) => throw Operands.TypeError(2, right, left is RegoNumber ? "number" : "set"),
        _ => throw Operands.TypeError(1, left, "number", "set"),
    };

    private static RegoNumber Divide(RegoNumber dividend, RegoNumber divisor)
    {
        // arithmetic.go opDivide tests the parsed big.Float, not the literal: 1e-700000000 underflows to zero there.
        var y = GoBigFloat.FromNumber(divisor);
        if (y.IsZero)
        {
            throw new BuiltinException("divide by zero");
        }

        // arithmetic.go opDivide: only a nonzero dividend the divisor divides stays an integer (0 / -1 is -0); the rest is
        // a big.Float quotient. long.MinValue % -1 throws OverflowException in .NET, so that pair is excluded first.
        return dividend.Small is { } a && divisor.Small is { } b && a != 0 && !(a == long.MinValue && b == -1) && a % b == 0
            ? RegoNumber.FromInt64(a / b)
            : GoBigFloat.Divide(GoBigFloat.FromNumber(dividend), y).ToNumber();
    }

    // arithmetic.go opPlus/opMinus/opMultiply: exact on integers of any size, otherwise big.Float.
    private static RegoNumber Plus(RegoNumber x, RegoNumber y) => Exact(x, y, BigInteger.Add, GoBigFloat.Add);

    private static RegoNumber Subtract(RegoNumber x, RegoNumber y) => Exact(x, y, BigInteger.Subtract, GoBigFloat.Subtract);

    private static RegoNumber Multiply(RegoNumber x, RegoNumber y) => Exact(x, y, BigInteger.Multiply, GoBigFloat.Multiply);

    private static RegoNumber Exact(
        RegoNumber x,
        RegoNumber y,
        Func<BigInteger, BigInteger, BigInteger> exact,
        Func<GoBigFloat, GoBigFloat, int, GoBigFloat> inexact) =>
        Operands.TryGetInteger(x, out var a) && Operands.TryGetInteger(y, out var b)
            ? Operands.Number(exact(a, b))
            : inexact(GoBigFloat.FromNumber(x), GoBigFloat.FromNumber(y), GoBigFloat.DefaultPrecision).ToNumber();

    // arithmetic.go opAbs: a machine integer stays exact; anything else is the 64-bit big.Float's magnitude.
    private static RegoNumber Abs(RegoNumber number)
    {
        if (number.Small is { } small)
        {
            return Operands.Number(BigInteger.Abs(small));
        }

        var value = GoBigFloat.FromNumber(number);
        return (value.Negative ? GoBigFloat.Subtract(GoBigFloat.FromInteger(0), value) : value).ToNumber();
    }

    // arithmetic.go builtinRem: truncated remainder (sign of the dividend) of integral operands only.
    private static RegoNumber Remainder(RegoNumber dividend, RegoNumber divisor)
    {
        if (!Operands.TryGetInteger(dividend, out var a) || !Operands.TryGetInteger(divisor, out var b))
        {
            throw new BuiltinException("modulo on floating-point number");
        }

        return b.IsZero ? throw new BuiltinException("modulo by zero") : Operands.Number(BigInteger.Remainder(a, b));
    }

    // arithmetic.go arithRound/arithCeil/arithFloor on the operand parsed to a 64-bit big.Float, so a fraction beyond
    // its mantissa is already gone: round(12345678901234567890.5) is 12345678901234567890.
    private static RegoNumber Round(RegoValue value, RoundMode mode)
    {
        var number = Operands.Number(value, 1);
        if (number.Small.HasValue)
        {
            return number;
        }

        var x = GoBigFloat.FromNumber(number);
        if (mode == RoundMode.HalfAwayFromZero)
        {
            var half = GoBigFloat.Parse("0.5");
            return Operands.Number((x.Negative ? GoBigFloat.Subtract(x, half) : GoBigFloat.Add(x, half)).Truncate(out _));
        }

        var truncated = x.Truncate(out var accuracy);
        return Operands.Number(mode switch
        {
            RoundMode.Ceiling when accuracy < 0 => truncated + 1,
            RoundMode.Floor when accuracy > 0 => truncated - 1,
            _ => truncated,
        });
    }

    // numbers.go builtinNumbersRange: inclusive, descending when the start is above the end.
    private static RegoArray Range(BuiltinContext context, BigInteger start, BigInteger end)
    {
        var step = start <= end ? BigInteger.One : BigInteger.MinusOne;
        var items = new List<RegoValue>();
        for (var i = start; step.Sign > 0 ? i <= end : i >= end; i += step)
        {
            if ((items.Count & 0xFFF) == 0)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
            }

            items.Add(Operands.Number(i));
        }

        return new RegoArray(items);
    }

    // casts.go builtinToNumber.
    private static RegoNumber ToNumber(RegoValue value)
    {
        switch (value)
        {
            case RegoNull:
                return RegoNumber.FromInt64(0);
            case RegoBoolean b:
                return RegoNumber.FromInt64(b.Value ? 1 : 0);
            case RegoNumber n:
                return n;
            case RegoString s:
                var lower = s.Value.TrimStart('+', '-').ToLowerInvariant();
                if (lower is "inf" or "infinity" or "nan")
                {
                    throw Operands.TypeError(1, value, "valid number string");
                }

                return ParseGoFloat(s.Value);
            default:
                throw Operands.TypeError(1, value, "null", "boolean", "number", "string");
        }
    }

    // The decimal subset of Go's strconv.ParseFloat(s, 64) syntax, keeping the exact value; errors are Go's text.
    private static RegoNumber ParseGoFloat(string text)
    {
        var syntaxError = new BuiltinException($"strconv.ParseFloat: parsing {GoQuote(text)}: invalid syntax");
        var signed = text.Length > 0 && (text[0] == '+' || text[0] == '-');
        var negative = signed && text[0] == '-';
        var i = signed ? 1 : 0;
        var intStart = i;
        while (i < text.Length && char.IsAsciiDigit(text[i]))
        {
            i++;
        }

        var intDigits = text[intStart..i].TrimStart('0');
        var fracDigits = string.Empty;
        if (i < text.Length && text[i] == '.')
        {
            var fracStart = ++i;
            while (i < text.Length && char.IsAsciiDigit(text[i]))
            {
                i++;
            }

            fracDigits = text[fracStart..i];
        }

        if (i == intStart || text[intStart..i] == ".")
        {
            throw syntaxError;
        }

        var exponent = string.Empty;
        if (i < text.Length && text[i] is 'e' or 'E')
        {
            var expStart = ++i;
            i += i < text.Length && (text[i] == '+' || text[i] == '-') ? 1 : 0;
            var digitsStart = i;
            while (i < text.Length && char.IsAsciiDigit(text[i]))
            {
                i++;
            }

            if (i == digitsStart)
            {
                throw syntaxError;
            }

            exponent = "e" + text[expStart..i];
        }

        if (i != text.Length)
        {
            throw syntaxError;
        }

        var json = (negative ? "-" : string.Empty) + (intDigits.Length == 0 ? "0" : intDigits)
                   + (fracDigits.Length == 0 ? string.Empty : "." + fracDigits) + exponent;
        if (double.IsInfinity(double.Parse(json, CultureInfo.InvariantCulture)))
        {
            throw new BuiltinException($"strconv.ParseFloat: parsing {GoQuote(text)}: value out of range");
        }

        // casts.go keeps the string as a json.Number, so an integer string stays an exact integer of any size.
        if (fracDigits.Length == 0 && exponent.Length == 0)
        {
            return RegoNumber.Parse(json);
        }

        return BigDecimal.TryParse(json, out var exact) ? RegoNumber.FromBigDecimal(exact) : throw syntaxError;
    }

    // numbers.go builtinFormatInt: the number truncated toward zero, printed in base 2, 8, 10 or 16 (lower case).
    private static RegoString FormatInt(RegoNumber number, RegoNumber radix)
    {
        var digitBase = radix.Small switch
        {
            2 => 2,
            8 => 8,
            10 => 10,
            16 => 16,
            _ => throw Operands.EnumError(2, "2", "8", "10", "16"),
        };
        var big = number.ToBigDecimal().Truncate();
        var value = big.Unscaled * BigInteger.Pow(10, -big.Scale);
        var abs = BigInteger.Abs(value);
        var digits = new StringBuilder();
        do
        {
            abs = BigInteger.DivRem(abs, digitBase, out var digit);
            digits.Insert(0, "0123456789abcdef"[(int)digit]);
        }
        while (!abs.IsZero);

        return new RegoString((value.Sign < 0 ? "-" : string.Empty) + digits);
    }

    // strconv.Quote for the ASCII text these errors usually carry; non-printable characters are escaped as \x or \u.
    private static string GoQuote(string text)
    {
        var builder = new StringBuilder("\"");
        foreach (var c in text)
        {
            builder.Append(c switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\n' => "\\n",
                '\t' => "\\t",
                '\r' => "\\r",
                < ' ' => $"\\x{(int)c:x2}",
                _ => c.ToString(),
            });
        }

        return builder.Append('"').ToString();
    }
}
