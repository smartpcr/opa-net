// -----------------------------------------------------------------------
// <copyright file="AstComparer.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Ast;

using System.Globalization;
using System.Numerics;

/// <summary>
/// Port of upstream <c>ast.Compare</c> (<c>v1/ast/compare.go</c>): the total order that sorts object keys and set
/// elements when <see cref="AstJsonWriter"/> emits them, so output matches <c>opa parse --format json</c>.
/// Strings and vars compare by UTF-8 bytes, as Go does; numbers compare by exact decimal value.
/// </summary>
public static class AstComparer
{
    private const long MaxExponent = 1L << 60;

    /// <summary>Gets a comparer of terms by value.</summary>
    public static IComparer<Term> Terms { get; } = Comparer<Term>.Create(Compare);

    /// <summary>Compares two terms by value; <see langword="null"/> sorts first.</summary>
    public static int Compare(Term? a, Term? b) => ReferenceEquals(a, b) ? 0 : Compare(a?.Value, b?.Value);

    /// <summary>Compares two values; <see langword="null"/> sorts first.</summary>
    public static int Compare(AstValue? a, AstValue? b)
    {
        if (ReferenceEquals(a, b))
        {
            return 0;
        }

        if (a is null || b is null)
        {
            return a is null ? -1 : 1;
        }

        var order = SortOrder(a).CompareTo(SortOrder(b));
        if (order != 0)
        {
            return order;
        }

        return (a, b) switch
        {
            (NullValue, _) => 0,
            (BooleanValue x, BooleanValue y) => x.Value.CompareTo(y.Value),
            (NumberValue x, NumberValue y) => CompareNumbers(x.Text, y.Text),
            (StringValue x, StringValue y) => CompareUtf8(x.Value, y.Value),
            (TemplateString x, TemplateString y) => CompareTemplates(x, y),
            (Var x, Var y) => CompareUtf8(x.Name, y.Name),
            (Ref x, Ref y) => CompareLists(x.Terms, y.Terms, Compare),
            (ArrayValue x, ArrayValue y) => CompareLists(x.Elements, y.Elements, Compare),
            (ObjectValue x, ObjectValue y) => CompareObjects(x, y),
            (SetValue x, SetValue y) => CompareLists(Sorted(x.Elements), Sorted(y.Elements), Compare),
            (ArrayComprehension x, ArrayComprehension y) => Then(Compare(x.Term, y.Term), x.Body, y.Body),
            (ObjectComprehension x, ObjectComprehension y) =>
                Compare(x.Key, y.Key) is var k and not 0 ? k : Then(Compare(x.Value, y.Value), x.Body, y.Body),
            (SetComprehension x, SetComprehension y) => Then(Compare(x.Term, y.Term), x.Body, y.Body),
            (Call x, Call y) => CompareLists(x.Terms, y.Terms, Compare),
            _ => throw new InvalidOperationException($"Cannot compare {a.GetType().Name} values."),
        };
    }

    /// <summary>Compares two bodies expression by expression.</summary>
    public static int Compare(Body a, Body b) => CompareLists(a.Exprs, b.Exprs, Compare);

    /// <summary>Compares two expressions (<c>Expr.Compare</c>).</summary>
    public static int Compare(Expr? a, Expr? b)
    {
        if (ReferenceEquals(a, b))
        {
            return 0;
        }

        if (a is null || b is null)
        {
            return a is null ? -1 : 1;
        }

        var c = ExprSortOrder(a.Terms).CompareTo(ExprSortOrder(b.Terms));
        if (c != 0)
        {
            return c;
        }

        c = a.Index.CompareTo(b.Index);
        if (c != 0)
        {
            return c;
        }

        c = a.Negated.CompareTo(b.Negated);
        if (c != 0)
        {
            return c;
        }

        c = (a.Terms, b.Terms) switch
        {
            (Term x, Term y) => Compare(x, y),
            (CallTerms x, CallTerms y) => CompareLists(x.Terms, y.Terms, Compare),
            (SomeDecl x, SomeDecl y) => CompareLists(x.Symbols, y.Symbols, Compare),
            (Every x, Every y) => Compare(x.Key, y.Key) is var k and not 0 ? k
                : Compare(x.Value, y.Value) is var v and not 0 ? v
                : Then(Compare(x.Domain, y.Domain), x.Body, y.Body),
            (Not x, Not y) => Compare(x.Body, y.Body),
            (LogicalAnd x, LogicalAnd y) => Then(Compare(x.Lhs, y.Lhs), x.Rhs, y.Rhs),
            (LogicalOr x, LogicalOr y) => Then(Compare(x.Lhs, y.Lhs), x.Rhs, y.Rhs),
            _ => 0,
        };

        return c != 0 ? c : CompareLists(a.With, b.With, CompareWith);
    }

    /// <summary>Returns <paramref name="terms"/> in upstream sorted order (stable copy).</summary>
    public static IReadOnlyList<Term> Sorted(IReadOnlyList<Term> terms)
    {
        ArgumentNullException.ThrowIfNull(terms);
        var copy = terms.ToArray();
        Array.Sort(copy, Terms);
        return copy;
    }

    /// <summary>Returns the items of <paramref name="value"/> sorted by key (upstream <c>object.sortedKeys</c>).</summary>
    public static IReadOnlyList<ObjectItem> SortedItems(ObjectValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var copy = value.Items.ToArray();
        Array.Sort(copy, (x, y) => Compare(x.Key, y.Key));
        return copy;
    }

    /// <summary>
    /// Compares two JSON number texts by exact value (<c>ast.NumberCompare</c>), so <c>1.0</c> equals <c>1</c> and
    /// <c>1e400</c> is compared without overflow.
    /// </summary>
    public static int CompareNumbers(string x, string y)
    {
        if (string.Equals(x, y, StringComparison.Ordinal))
        {
            return 0;
        }

        var (xm, xe) = ParseDecimal(x);
        var (ym, ye) = ParseDecimal(y);
        if (xm.Sign != ym.Sign)
        {
            return xm.Sign.CompareTo(ym.Sign);
        }

        if (xm.IsZero)
        {
            return 0;
        }

        // Same sign: compare magnitudes by order of magnitude first, then by aligned mantissas.
        var xMagnitude = Digits(xm) + xe;
        var yMagnitude = Digits(ym) + ye;
        var magnitude = xMagnitude.CompareTo(yMagnitude);
        if (magnitude == 0)
        {
            // Equal magnitudes bound the exponent gap by the digit counts, so the shift fits an int.
            var shift = (int)(xe - ye);
            magnitude = shift >= 0
                ? BigInteger.Abs(xm * BigInteger.Pow(10, shift)).CompareTo(BigInteger.Abs(ym))
                : BigInteger.Abs(xm).CompareTo(BigInteger.Abs(ym * BigInteger.Pow(10, -shift)));
        }

        return xm.Sign * magnitude;
    }

    /// <summary>Compares two strings by their UTF-8 bytes (equivalently, by code point), as Go compares strings.</summary>
    public static int CompareUtf8(string a, string b)
    {
        var length = Math.Min(a.Length, b.Length);
        for (var i = 0; i < length; i++)
        {
            if (a[i] != b[i])
            {
                return CodePointOrder(a[i]).CompareTo(CodePointOrder(b[i]));
            }
        }

        return a.Length.CompareTo(b.Length);
    }

    // UTF-16 order differs from code-point order only because surrogates (D800-DFFF) sort below E000-FFFF;
    // lifting surrogates above FFFF restores code-point (and so UTF-8 byte) order.
    private static int CodePointOrder(char c) => char.IsSurrogate(c) ? c + 0x2800 : c;

    private static int Then(int first, Body a, Body b) => first != 0 ? first : Compare(a, b);

    private static int CompareWith(With a, With b) => Compare(a.Target, b.Target) is var t and not 0 ? t : Compare(a.Value, b.Value);

    private static int CompareObjects(ObjectValue a, ObjectValue b)
    {
        var x = SortedItems(a);
        var y = SortedItems(b);
        for (var i = 0; i < Math.Min(x.Count, y.Count); i++)
        {
            var c = Compare(x[i].Key, y[i].Key);
            if (c == 0)
            {
                c = Compare(x[i].Value, y[i].Value);
            }

            if (c != 0)
            {
                return c;
            }
        }

        return x.Count.CompareTo(y.Count);
    }

    private static int CompareTemplates(TemplateString a, TemplateString b)
    {
        if (a.MultiLine != b.MultiLine)
        {
            return a.MultiLine ? 1 : -1;
        }

        if (a.Parts.Count != b.Parts.Count)
        {
            return a.Parts.Count.CompareTo(b.Parts.Count);
        }

        for (var i = 0; i < a.Parts.Count; i++)
        {
            var c = (a.Parts[i], b.Parts[i]) switch
            {
                (Term x, Term y) => Compare(x, y),
                (Expr x, Expr y) => Compare(x, y),
                (Term, _) => -1,
                _ => 1,
            };
            if (c != 0)
            {
                return c;
            }
        }

        return 0;
    }

    private static int CompareLists<T>(IReadOnlyList<T> a, IReadOnlyList<T> b, Func<T, T, int> compare)
    {
        for (var i = 0; i < Math.Min(a.Count, b.Count); i++)
        {
            var c = compare(a[i], b[i]);
            if (c != 0)
            {
                return c;
            }
        }

        return a.Count.CompareTo(b.Count);
    }

    private static int SortOrder(AstValue value) => value switch
    {
        NullValue => 0,
        BooleanValue => 1,
        NumberValue => 2,
        StringValue => 3,
        TemplateString => 4,
        Var => 5,
        Ref => 6,
        ArrayValue => 7,
        ObjectValue => 8,
        SetValue => 9,
        ArrayComprehension => 10,
        ObjectComprehension => 11,
        SetComprehension => 12,
        Call => 13,
        _ => int.MaxValue,
    };

    private static int ExprSortOrder(AstNode terms) => terms switch
    {
        SomeDecl => 0,
        Term => 1,
        CallTerms => 2,
        Every => 3,
        Not => 4,
        LogicalAnd => 5,
        LogicalOr => 6,
        _ => -1,
    };

    private static int Digits(BigInteger value) => value.IsZero ? 1 : BigInteger.Abs(value).ToString(CultureInfo.InvariantCulture).Length;

    /// <summary>Splits a JSON number into an integer mantissa and a base-10 exponent: value = mantissa * 10^exponent.</summary>
    private static (BigInteger Mantissa, long Exponent) ParseDecimal(string text)
    {
        var span = text.AsSpan();
        var exponent = 0L;
        var e = span.IndexOfAny('e', 'E');
        if (e >= 0)
        {
            // Exponents beyond +/-2^60 saturate: such numbers differ in magnitude from anything a text can hold.
            var exponentText = span[(e + 1)..];
            if (!long.TryParse(exponentText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out exponent) ||
                Math.Abs(exponent) > MaxExponent)
            {
                exponent = exponentText.StartsWith("-") ? -MaxExponent : MaxExponent;
            }

            span = span[..e];
        }

        var dot = span.IndexOf('.');
        string digits;
        if (dot >= 0)
        {
            digits = string.Concat(span[..dot], span[(dot + 1)..]);
            exponent -= span.Length - dot - 1;
        }
        else
        {
            digits = span.ToString();
        }

        var mantissa = BigInteger.Parse(digits, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        return (mantissa, exponent);
    }
}
