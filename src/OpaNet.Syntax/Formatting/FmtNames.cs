// -----------------------------------------------------------------------
// <copyright file="FmtNames.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Syntax;

using System.Globalization;
using System.Text;

/// <summary>Operator tables and upstream <c>String()</c> renderings used by the formatter.</summary>
internal static class FmtNames
{
    public const string Member2 = "internal.member_2";
    public const string Member3 = "internal.member_3";

    private static readonly Dictionary<string, string> InfixByName = new(StringComparer.Ordinal)
    {
        ["eq"] = "=",
        ["assign"] = ":=",
        ["equal"] = "==",
        ["neq"] = "!=",
        ["lt"] = "<",
        ["lte"] = "<=",
        ["gt"] = ">",
        ["gte"] = ">=",
        ["plus"] = "+",
        ["minus"] = "-",
        ["mul"] = "*",
        ["div"] = "/",
        ["rem"] = "%",
        ["and"] = "&",
        ["or"] = "|",
        [Member2] = "in",
        [Member3] = "in",
    };

    // The keywords of upstream IsKeyword (v1 keywords plus the future keywords and, or, not).
    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "as", "default", "else", "false", "import", "not", "null", "package", "some", "true", "with",
        "contains", "every", "if", "in", "and", "or",
    };

    /// <summary>Returns the operator name of an operator term: <c>plus</c>, <c>internal.member_2</c>, <c>f</c>, <c>a.b</c>.</summary>
    public static string RefName(FTerm term)
    {
        if (term.Kind == FTermKind.Var)
        {
            return term.Value;
        }

        if (term.Kind != FTermKind.Ref || term.Items.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(term.Items[0].Kind is FTermKind.Var or FTermKind.String ? term.Items[0].Value : "?");
        for (var i = 1; i < term.Items.Count; i++)
        {
            var seg = term.Items[i];
            if (seg.Kind != FTermKind.String)
            {
                return sb.Append("[?]").ToString();
            }

            sb.Append('.').Append(seg.Value);
        }

        return sb.ToString();
    }

    /// <summary>Returns the infix symbol and arity of a builtin infix operator, or null.</summary>
    public static (string Infix, int Arity)? Infix(string name) =>
        InfixByName.TryGetValue(name, out var infix) ? (infix, name == Member3 ? 3 : 2) : null;

    public static bool IsKeyword(string s) => Keywords.Contains(s);

    public static bool IsVarCompatible(string s)
    {
        if (s.Length == 0 || !(char.IsAsciiLetter(s[0]) || s[0] == '_'))
        {
            return false;
        }

        foreach (var c in s)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c == '_'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Go's <c>strconv.Quote</c>.</summary>
    public static string Quote(string s) => "\"" + QuoteInner(s) + "\"";

    public static string QuoteInner(string s)
    {
        var sb = new StringBuilder(s.Length + 2);
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            int cp = c;
            if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
            {
                cp = char.ConvertToUtf32(c, s[i + 1]);
            }

            switch (cp)
            {
                case '"': sb.Append("\\\""); continue;
                case '\\': sb.Append("\\\\"); continue;
                case '\a': sb.Append("\\a"); continue;
                case '\b': sb.Append("\\b"); continue;
                case '\f': sb.Append("\\f"); continue;
                case '\n': sb.Append("\\n"); continue;
                case '\r': sb.Append("\\r"); continue;
                case '\t': sb.Append("\\t"); continue;
                case '\v': sb.Append("\\v"); continue;
            }

            if (cp > 0xFFFF)
            {
                if (IsPrintable(cp))
                {
                    sb.Append(c).Append(s[i + 1]);
                }
                else
                {
                    sb.Append("\\U").Append(cp.ToString("x8", CultureInfo.InvariantCulture));
                }

                i++;
                continue;
            }

            if (char.IsSurrogate(c))
            {
                sb.Append("\\ufffd");
            }
            else if (cp < 0x20 || cp == 0x7f)
            {
                sb.Append("\\x").Append(cp.ToString("x2", CultureInfo.InvariantCulture));
            }
            else if (!IsPrintable(cp))
            {
                sb.Append("\\u").Append(cp.ToString("x4", CultureInfo.InvariantCulture));
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    /// <summary>Upstream <c>Term.String()</c>.</summary>
    public static string TermString(FTerm t)
    {
        var sb = new StringBuilder();
        AppendTerm(sb, t);
        return sb.ToString();
    }

    private static void AppendTerm(StringBuilder sb, FTerm t)
    {
        switch (t.Kind)
        {
            case FTermKind.Var:
                sb.Append(t.IsWildcard ? "_" : t.Value);
                break;
            case FTermKind.String:
                sb.Append(Quote(t.Value));
                break;
            case FTermKind.Null:
                sb.Append("null");
                break;
            case FTermKind.Bool:
            case FTermKind.Number:
                sb.Append(t.Value);
                break;
            case FTermKind.Ref:
                AppendRef(sb, t.Items);
                break;
            case FTermKind.Array:
                sb.Append('[');
                AppendList(sb, t.Items);
                sb.Append(']');
                break;
            case FTermKind.Set:
                if (t.Items.Count == 0)
                {
                    sb.Append("set()");
                    break;
                }

                sb.Append('{');
                AppendList(sb, t.Items);
                sb.Append('}');
                break;
            case FTermKind.Object:
                sb.Append('{');
                for (var i = 0; i < t.Pairs.Count; i++)
                {
                    if (i > 0)
                    {
                        sb.Append(", ");
                    }

                    AppendTerm(sb, t.Pairs[i].Key);
                    sb.Append(": ");
                    AppendTerm(sb, t.Pairs[i].Value);
                }

                sb.Append('}');
                break;
            case FTermKind.Call:
                AppendTerm(sb, t.Items[0]);
                sb.Append('(');
                AppendList(sb, t.Items.Skip(1).ToList());
                sb.Append(')');
                break;
            default:
                sb.Append(t.Loc.Text);
                break;
        }
    }

    private static void AppendList(StringBuilder sb, List<FTerm> items)
    {
        for (var i = 0; i < items.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            AppendTerm(sb, items[i]);
        }
    }

    private static void AppendRef(StringBuilder sb, List<FTerm> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        if (items[0].Kind == FTermKind.String)
        {
            sb.Append(items[0].Value);
        }
        else
        {
            AppendTerm(sb, items[0]);
        }

        for (var i = 1; i < items.Count; i++)
        {
            var p = items[i];
            if (p.Kind == FTermKind.String)
            {
                if (IsVarCompatible(p.Value) && !IsKeyword(p.Value))
                {
                    sb.Append('.').Append(p.Value);
                }
                else
                {
                    sb.Append('[').Append(Quote(p.Value)).Append(']');
                }
            }
            else
            {
                sb.Append('[');
                AppendTerm(sb, p);
                sb.Append(']');
            }
        }
    }

    // Approximates Go's unicode.IsPrint: letters, marks, numbers, punctuation, symbols and the ASCII space.
    private static bool IsPrintable(int cp)
    {
        if (cp == ' ')
        {
            return true;
        }

        var cat = cp > 0xFFFF
            ? CharUnicodeInfo.GetUnicodeCategory(cp)
            : CharUnicodeInfo.GetUnicodeCategory((char)cp);
        return cat switch
        {
            UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse
                or UnicodeCategory.OtherNotAssigned or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
                or UnicodeCategory.SpaceSeparator => false,
            _ => true,
        };
    }
}
