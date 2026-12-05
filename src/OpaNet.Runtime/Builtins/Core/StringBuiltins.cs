// -----------------------------------------------------------------------
// <copyright file="StringBuiltins.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/topdown/strings.go and type.go at commit 7c0ba9d (v1.23.0), Apache-2.0.
// Positions and lengths count Unicode code points, like Go's []rune.

namespace OpaNet.Rego.Runtime;

using System.Globalization;
using System.Numerics;
using System.Text;

/// <summary>Strings, <c>sprintf</c> and the type builtins (<c>is_*</c>, <c>type_name</c>).</summary>
internal static class StringBuiltins
{
    public static void Register(IBuiltinRegistryBuilder builder)
    {
        builder.Add(new FuncBuiltin("concat", (_, a) => Concat(Operands.String(a[0], 1), a[1])));
        builder.Add(Predicate("contains", (s, t) => s.Contains(t, StringComparison.Ordinal)));
        builder.Add(Predicate("startswith", (s, t) => s.StartsWith(t, StringComparison.Ordinal)));
        builder.Add(Predicate("endswith", (s, t) => s.EndsWith(t, StringComparison.Ordinal)));
        builder.Add(new FuncBuiltin("lower", (_, a) => new RegoString(GoCase(Operands.String(a[0], 1), upper: false))));
        builder.Add(new FuncBuiltin("upper", (_, a) => new RegoString(GoCase(Operands.String(a[0], 1), upper: true))));
        builder.Add(new FuncBuiltin("split", (_, a) => Split(Operands.String(a[0], 1), Operands.String(a[1], 2))));
        builder.Add(new FuncBuiltin("trim_space", (_, a) => new RegoString(Operands.String(a[0], 1).Trim())));
        builder.Add(new FuncBuiltin("replace", (_, a) =>
            new RegoString(Replace(Operands.String(a[0], 1), Operands.String(a[1], 2), Operands.String(a[2], 3)))));
        builder.Add(new FuncBuiltin("trim", (_, a) => new RegoString(Trim(Operands.String(a[0], 1), Operands.String(a[1], 2)))));
        builder.Add(new FuncBuiltin("indexof", (_, a) => IndexOf(Operands.String(a[0], 1), Operands.String(a[1], 2))));
        builder.Add(new FuncBuiltin("indexof_n", (_, a) => IndexOfN(Operands.String(a[0], 1), Operands.String(a[1], 2))));
        builder.Add(new FuncBuiltin("strings.reverse", (_, a) =>
            new RegoString(string.Concat(Operands.String(a[0], 1).EnumerateRunes().Reverse()))));
        builder.Add(new FuncBuiltin("substring", (_, a) =>
            Substring(a[0] as RegoString ?? throw Operands.TypeError(1, a[0], "string"), Operands.Int(a[1], 2), Operands.Int(a[2], 3))));
        builder.Add(new FuncBuiltin("sprintf", (_, a) => Sprintf(Operands.String(a[0], 1), Operands.Array(a[1], 2))));

        builder.Add(TypeCheck("is_string", RegoValueKind.String));
        builder.Add(TypeCheck("is_number", RegoValueKind.Number));
        builder.Add(TypeCheck("is_boolean", RegoValueKind.Boolean));
        builder.Add(TypeCheck("is_array", RegoValueKind.Array));
        builder.Add(TypeCheck("is_set", RegoValueKind.Set));
        builder.Add(TypeCheck("is_object", RegoValueKind.Object));
        builder.Add(TypeCheck("is_null", RegoValueKind.Null));
        builder.Add(new FuncBuiltin("type_name", (_, a) => new RegoString(Operands.TypeName(a[0]))));
    }

    /// <summary>OPA's term <c>String()</c>: strings Go-quoted, sets as <c>{...}</c> or <c>set()</c>.</summary>
    public static string TermString(RegoValue value) => value switch
    {
        RegoString s => GoFmt.Quote(s.Value),
        RegoArray array => "[" + string.Join(", ", array.Items.Select(TermString)) + "]",
        RegoSet set => set.Count == 0 ? "set()" : "{" + string.Join(", ", set.Items.Select(TermString)) + "}",
        RegoObject obj => "{" + string.Join(", ", obj.Select(e => $"{TermString(e.Key)}: {TermString(e.Value)}")) + "}",
        _ => value.ToString()!,
    };

    private static FuncBuiltin Predicate(string name, Func<string, string, bool> test) =>
        new(name, (_, a) => RegoBoolean.Of(test(Operands.String(a[0], 1), Operands.String(a[1], 2))));

    // Go strings.ToLower/ToUpper map each rune through unicode's simple case mapping. For Unicode 15 (go1.24) this
    // equals .NET's invariant rune mapping except U+0130 -> 'i' and U+0131 -> 'I', which .NET leaves unchanged.
    private static string GoCase(string s, bool upper)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var rune in s.EnumerateRunes())
        {
            var mapped = (upper, rune.Value) switch
            {
                (false, 0x130) => new Rune('i'),
                (true, 0x131) => new Rune('I'),
                (false, _) => Rune.ToLowerInvariant(rune),
                (true, _) => Rune.ToUpperInvariant(rune),
            };
            sb.Append(mapped.ToString());
        }

        return sb.ToString();
    }

    private static FuncBuiltin TypeCheck(string name, RegoValueKind kind) =>
        new(name, (_, a) => RegoBoolean.Of(a[0].Kind == kind));

    private static RegoString Concat(string delimiter, RegoValue collection)
    {
        var parts = Operands.SetOrArray(collection, 2)
            .Select(x => (x as RegoString)?.Value ?? throw Operands.ElementError(2, collection, x, "string"));
        return new RegoString(string.Join(delimiter, parts));
    }

    // strings.go builtinSplit: Go strings.Split, where an empty delimiter splits into code points.
    private static RegoArray Split(string text, string delimiter)
    {
        if (!text.Contains(delimiter, StringComparison.Ordinal))
        {
            return new RegoArray([new RegoString(text)]);
        }

        IEnumerable<string> parts = delimiter.Length == 0
            ? text.EnumerateRunes().Select(r => r.ToString())
            : text.Split(delimiter);
        return new RegoArray(parts.Select(p => (RegoValue)new RegoString(p)));
    }

    // Go strings.Replace(s, old, new, -1): an empty old string matches before every code point and at the end.
    private static string Replace(string text, string old, string replacement)
    {
        if (old.Length != 0)
        {
            return text.Replace(old, replacement, StringComparison.Ordinal);
        }

        var sb = new StringBuilder(replacement);
        foreach (var rune in text.EnumerateRunes())
        {
            sb.Append(rune.ToString()).Append(replacement);
        }

        return sb.ToString();
    }

    private static RegoNumber IndexOf(string text, string search)
    {
        if (search.Length == 0)
        {
            throw new BuiltinException("empty search character");
        }

        var index = text.IndexOf(search, StringComparison.Ordinal);
        return RegoNumber.FromInt64(index < 0 ? -1 : text.AsSpan(0, index).ToString().EnumerateRunes().Count());
    }

    // strings.go builtinIndexOfN: every (overlapping) match, as code-point offsets.
    private static RegoArray IndexOfN(string text, string search)
    {
        if (search.Length == 0)
        {
            throw new BuiltinException("empty search character");
        }

        var result = new List<RegoValue>();
        var runes = 0;
        var last = 0;
        for (var i = text.IndexOf(search, StringComparison.Ordinal); i >= 0; i = text.IndexOf(search, i + 1, StringComparison.Ordinal))
        {
            runes += text.AsSpan(last, i - last).ToString().EnumerateRunes().Count();
            last = i;
            result.Add(RegoNumber.FromInt64(runes));
        }

        return new RegoArray(result);
    }

    // Go strings.Trim: drop leading and trailing runes that are in the cutset.
    private static string Trim(string text, string cutset)
    {
        var cut = cutset.EnumerateRunes().ToHashSet();
        var runes = text.EnumerateRunes().ToList();
        var start = 0;
        var end = runes.Count;
        while (start < end && cut.Contains(runes[start]))
        {
            start++;
        }

        while (end > start && cut.Contains(runes[end - 1]))
        {
            end--;
        }

        return string.Concat(runes.Skip(start).Take(end - start));
    }

    private static RegoString Substring(RegoString text, long offset, long length)
    {
        if (offset < 0)
        {
            throw new BuiltinException("negative offset");
        }

        var count = text.Value.EnumerateRunes().Count();
        if (offset >= count)
        {
            return RegoString.Empty;
        }

        return text.Substring((int)offset, length < 0 || length >= count - offset ? -1 : (int)length);
    }

    // strings.go builtinSprintf: numbers become float64, int or *big.Int by their text; other non-strings use the
    // term's String() form.
    private static RegoString Sprintf(string format, RegoArray values)
    {
        var args = new List<object>(values.Count);
        foreach (var value in values.Items)
        {
            args.Add(value switch
            {
                RegoString s => s.Value,
                RegoNumber n => NumberArg(n),
                _ => TermString(value),
            });
        }

        return new RegoString(GoFmt.Sprintf(format, args));
    }

    // OPA arithmetic (builtins.FloatToNumber) prints an integral result as integer text, so a computed number with no
    // literal text is classed by its exact value; BigDecimal.ToString would print large ones in exponent form.
    private static object NumberArg(RegoNumber number)
    {
        if (number.RawText is null && Operands.TryGetInteger(number, out var integer))
        {
            // Separate returns: a conditional would unify both arms to BigInteger and box small values as big.Int.
            if (integer >= long.MinValue && integer <= long.MaxValue)
            {
                return (long)integer;
            }

            return integer;
        }

        var text = number.ToString()!;
        if (text.AsSpan().IndexOfAny(".eE") >= 0)
        {
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d : text;
        }

        return long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var l) ? l
            : BigInteger.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var b) ? b
            : text;
    }
}
