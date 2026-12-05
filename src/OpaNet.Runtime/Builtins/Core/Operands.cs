// -----------------------------------------------------------------------
// <copyright file="Operands.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/topdown/builtins/builtins.go (operand accessors and ErrOperand messages) at
// commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Runtime;

using System.Globalization;
using System.Numerics;

/// <summary>A builtin body over the operand values (the output operand is not included).</summary>
internal delegate RegoValue? BuiltinFunc(BuiltinContext context, ReadOnlySpan<RegoValue> args);

/// <summary>An <see cref="IBuiltinImplementation"/> backed by a delegate.</summary>
internal sealed class FuncBuiltin(string name, BuiltinFunc body) : IBuiltinImplementation
{
    /// <inheritdoc/>
    public string Name { get; } = name;

    /// <inheritdoc/>
    public RegoValue? Invoke(BuiltinContext context, ReadOnlySpan<RegoValue> args) => body(context, args);
}

/// <summary>
/// Operand accessors raising OPA's <c>builtins.ErrOperand</c> messages verbatim. An operand error is reported with
/// code <c>eval_type_error</c>, like upstream's <c>handleBuiltinErr</c>.
/// </summary>
internal static class Operands
{
    /// <summary>OPA <c>ast.ValueName</c>: the type name used in operand errors and by <c>type_name</c>.</summary>
    public static string TypeName(RegoValue value) => value.Kind switch
    {
        RegoValueKind.Null => "null",
        RegoValueKind.Boolean => "boolean",
        RegoValueKind.Number => "number",
        RegoValueKind.String => "string",
        RegoValueKind.Array => "array",
        RegoValueKind.Object => "object",
        _ => "set",
    };

    /// <summary>OPA <c>NewOperandErr</c>: <c>operand N &lt;message&gt;</c>, code <c>eval_type_error</c>.</summary>
    public static BuiltinException Error(int position, string message) =>
        new($"operand {position} {message}", RegoEvalException.TypeErrorCode);

    /// <summary>OPA <c>NewOperandTypeErr</c>.</summary>
    public static BuiltinException TypeError(int position, RegoValue got, params string[] expected) =>
        Error(position, expected.Length == 1
            ? $"must be {expected[0]} but got {TypeName(got)}"
            : $"must be one of {{{string.Join(", ", expected)}}} but got {TypeName(got)}");

    /// <summary>OPA <c>NewOperandElementErr</c>.</summary>
    public static BuiltinException ElementError(int position, RegoValue composite, RegoValue got, params string[] expected)
    {
        var type = TypeName(composite);
        return Error(position, expected.Length == 1
            ? $"must be {type} of {expected[0]}s but got {type} containing {TypeName(got)}"
            : $"must be {type} of (any of) {{{string.Join(", ", expected)}}} but got {type} containing {TypeName(got)}");
    }

    /// <summary>OPA <c>NewOperandEnumErr</c>.</summary>
    public static BuiltinException EnumError(int position, params string[] expected) =>
        Error(position, $"must be one of {{{string.Join(", ", expected)}}}");

    public static RegoNumber Number(RegoValue value, int position) =>
        value as RegoNumber ?? throw TypeError(position, value, "number");

    public static string String(RegoValue value, int position) =>
        (value as RegoString)?.Value ?? throw TypeError(position, value, "string");

    public static RegoArray Array(RegoValue value, int position) =>
        value as RegoArray ?? throw TypeError(position, value, "array");

    public static RegoObject Object(RegoValue value, int position) =>
        value as RegoObject ?? throw TypeError(position, value, "object");

    public static RegoSet Set(RegoValue value, int position) =>
        value as RegoSet ?? throw TypeError(position, value, "set");

    /// <summary>OPA <c>BigIntOperand</c>: an integral number (<c>4.0</c> qualifies).</summary>
    public static BigInteger Integer(RegoValue value, int position)
    {
        var number = value as RegoNumber ?? throw TypeError(position, value, "integer");
        return TryGetInteger(number, out var integer)
            ? integer
            : throw Error(position, "must be integer number but got floating-point number");
    }

    /// <summary>
    /// OPA <c>IntOperand</c>: <c>ast.Number.Int()</c>, i.e. <c>strconv.ParseInt</c> of the number text, so a literal
    /// such as <c>1.0</c> or <c>1e0</c> is rejected. A computed number has no literal text and OPA prints an integral
    /// result as integer text, so it is classed by its exact value.
    /// </summary>
    public static long Int(RegoValue value, int position)
    {
        var number = Number(value, position);
        if (number.RawText is { } text)
        {
            return long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : throw Error(position, "must be integer number but got floating-point number");
        }

        return TryGetInteger(number, out var integer) && integer >= long.MinValue && integer <= long.MaxValue
            ? (long)integer
            : throw Error(position, "must be integer number but got floating-point number");
    }

    /// <summary>
    /// OPA <c>builtins.NumberToInt</c>: <c>big.Int.SetString</c>, else an integral <c>big.Rat.SetString</c>, which refuses a
    /// decimal exponent (exponent minus fraction digits) beyond <c>1e6</c>, so <c>1e700000000</c> is not an integer.
    /// </summary>
    public static bool TryGetInteger(RegoNumber number, out BigInteger integer)
    {
        if (number.Small is { } small)
        {
            integer = small;
            return true;
        }

        if (number.RawText is { } text && RatExponentTooLarge(text))
        {
            integer = BigInteger.Zero;
            return false;
        }

        var big = number.Big!.Value;
        integer = big.IsInteger ? big.Unscaled * BigInteger.Pow(10, -big.Scale) : BigInteger.Zero;
        return big.IsInteger;
    }

    // ratconv.go SetString: |exp5| > 1e6 is rejected ("avoid excessively large exponents").
    private static bool RatExponentTooLarge(string text)
    {
        const long MaxExp5 = 1_000_000;
        var e = text.AsSpan().IndexOfAny('e', 'E');
        var mantissa = e < 0 ? text.AsSpan() : text.AsSpan(0, e);
        var point = mantissa.IndexOf('.');
        long exp5 = point < 0 ? 0 : -(mantissa.Length - point - 1);
        if (e >= 0)
        {
            if (!long.TryParse(text.AsSpan(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var exp))
            {
                return true;
            }

            exp5 = exp < long.MinValue / 2 ? exp : exp5 + exp;
        }

        return exp5 is > MaxExp5 or < -MaxExp5;
    }

    /// <summary>The elements of an array or set operand, or an operand type error naming <c>{set, array}</c>.</summary>
    public static IReadOnlyList<RegoValue> SetOrArray(RegoValue value, int position) => value switch
    {
        RegoArray array => array.Items,
        RegoSet set => set.Items,
        _ => throw TypeError(position, value, "set", "array"),
    };

    // builtins.IntToNumber: a big integer keeps its plain decimal text, as upstream prints it.
    public static RegoNumber Number(BigInteger value) =>
        value >= long.MinValue && value <= long.MaxValue
            ? RegoNumber.FromInt64((long)value)
            : RegoNumber.Parse(value.ToString(CultureInfo.InvariantCulture));
}
