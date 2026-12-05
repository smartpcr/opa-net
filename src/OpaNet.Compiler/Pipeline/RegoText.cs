// -----------------------------------------------------------------------
// <copyright file="RegoText.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/ast/term.go and term_appenders.go at commit 7c0ba9d (v1.23.0), Apache-2.0.

namespace OpaNet.Rego.Compiler.Pipeline;

using System.Globalization;
using System.Text;
using OpaNet.Rego.Ast;

/// <summary>
/// Ref and term helpers the compiler stages share: OPA's <c>String()</c> rendering used verbatim in error
/// messages (C-9), structural equality, and the <c>Ref</c> slicing operations of term.go.
/// </summary>
internal static class RegoText
{
    // policy.go KeywordsV1: Ref.String() checks IsKeyword against DefaultRegoVersion (RegoV1).
    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "not", "package", "import", "as", "default", "else", "with", "null", "true", "false", "some", "if",
        "contains", "in", "every",
    };

    /// <summary>Renders <paramref name="value"/> as upstream's <c>Value.String()</c> does.</summary>
    public static string Format(AstValue value)
    {
        var sb = new StringBuilder();
        Append(sb, value);
        return sb.ToString();
    }

    /// <summary>Renders <paramref name="term"/> as upstream's <c>Term.String()</c> does.</summary>
    public static string Format(Term term) => Format(term.Value);

    /// <summary>term.go IsVarCompatibleString.</summary>
    public static bool IsVarCompatible(string s)
    {
        if (s.Length == 0 || !(char.IsAsciiLetter(s[0]) || s[0] == '_'))
        {
            return false;
        }

        foreach (var c in s.AsSpan(1))
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c == '_'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Structural equality (term.go <c>Value.Compare == 0</c>).</summary>
    public static bool Equal(AstValue a, AstValue b) => AstComparer.Compare(a, b) == 0;

    /// <summary>Whether two refs are equal term by term.</summary>
    public static bool Equal(Ref a, Ref b) => AstComparer.Compare(a, b) == 0;

    /// <summary>term.go IsConstant: a value without vars, refs, calls or comprehensions.</summary>
    public static bool IsConstant(AstValue value)
    {
        var constant = true;
        new AstVisitor(x =>
        {
            if (x is Var or Ref or Call or ArrayComprehension or ObjectComprehension or SetComprehension or TemplateString)
            {
                constant = false;
                return true;
            }

            return !constant;
        }).Walk(value);
        return constant;
    }

    /// <summary>term.go IsScalar.</summary>
    public static bool IsScalar(AstValue value) => value is StringValue or NumberValue or BooleanValue or NullValue;

    /// <summary>term.go Ref.GroundPrefix: the head plus the leading run of ground terms.</summary>
    public static Ref GroundPrefix(Ref reference)
    {
        var terms = reference.Terms;
        for (var i = 1; i < terms.Count; i++)
        {
            if (!IsGround(terms[i].Value))
            {
                return new Ref([.. terms.Take(i)]);
            }
        }

        return reference;
    }

    /// <summary>term.go IsGround: a value without vars.</summary>
    public static bool IsGround(AstValue value)
    {
        var ground = true;
        new AstVisitor(x =>
        {
            if (x is Var)
            {
                ground = false;
            }

            return !ground;
        }).Walk(value);
        return ground;
    }

    /// <summary>term.go Ref.HasPrefix.</summary>
    public static bool HasPrefix(Ref reference, Ref prefix)
    {
        if (prefix.Terms.Count > reference.Terms.Count)
        {
            return false;
        }

        for (var i = 0; i < prefix.Terms.Count; i++)
        {
            if (!Equal(reference.Terms[i].Value, prefix.Terms[i].Value))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>term.go Ref.Extend: appends <paramref name="other"/>, turning its var head into a string key.</summary>
    public static Ref Extend(Ref reference, Ref other)
    {
        var terms = new List<Term>(reference.Terms.Count + other.Terms.Count);
        terms.AddRange(reference.Terms);
        var head = other.Terms[0];
        terms.Add(head.Value is Var v ? new Term(new StringValue(v.Name)) { Location = head.Location } : head);
        terms.AddRange(other.Terms.Skip(1));
        return new Ref(terms);
    }

    /// <summary>term.go Ref.Append.</summary>
    public static Ref Append(Ref reference, Term term) => new([.. reference.Terms, term]);

    /// <summary>Whether any term after the head is a var (compile.go refHasVarTerm).</summary>
    public static bool HasVarTerm(Ref reference) => reference.Terms.Skip(1).Any(t => t.Value is Var);

    private static void Append(StringBuilder sb, AstValue value)
    {
        switch (value)
        {
            case StringValue s:
                AppendQuoted(sb, s.Value);
                break;
            case Var v:
                sb.Append(v.Name);
                break;
            case Ref r:
                AppendRef(sb, r);
                break;
            case ArrayValue a:
                sb.Append('[');
                AppendJoined(sb, a.Elements);
                sb.Append(']');
                break;
            case SetValue s when s.Elements.Count == 0:
                sb.Append("set()");
                break;
            case SetValue s:
                sb.Append('{');
                AppendJoined(sb, AstComparer.Sorted(s.Elements));
                sb.Append('}');
                break;
            case ObjectValue o:
                sb.Append('{');
                var first = true;
                foreach (var item in AstComparer.SortedItems(o))
                {
                    sb.Append(first ? string.Empty : ", ");
                    first = false;
                    Append(sb, item.Key.Value);
                    sb.Append(": ");
                    Append(sb, item.Value.Value);
                }

                sb.Append('}');
                break;
            case Call c:
                Append(sb, c.Terms[0].Value);
                sb.Append('(');
                AppendJoined(sb, c.Terms.Skip(1).ToList());
                sb.Append(')');
                break;
            case ArrayComprehension ac:
                sb.Append('[');
                Append(sb, ac.Term.Value);
                sb.Append(" | ").Append(FormatBody(ac.Body)).Append(']');
                break;
            case SetComprehension sc:
                sb.Append('{');
                Append(sb, sc.Term.Value);
                sb.Append(" | ").Append(FormatBody(sc.Body)).Append('}');
                break;
            case ObjectComprehension oc:
                sb.Append('{');
                Append(sb, oc.Key.Value);
                sb.Append(": ");
                Append(sb, oc.Value.Value);
                sb.Append(" | ").Append(FormatBody(oc.Body)).Append('}');
                break;
            default:
                sb.Append(value.ToString());
                break;
        }
    }

    private static string FormatBody(Body body) => string.Join("; ", body.Exprs.Select(FormatExpr));

    // A not over several expressions (the expansion of a composite one) or written with braces prints its body in
    // braces, so the implicit-body wrapper is visible: `not { eq(...); gt(...) }`. A single and/or (or with) operand is
    // parenthesized, as policy.go notBodyNeedsParens does.
    private static string FormatNot(Not n)
    {
        if (n.ExplicitBody || n.Body.Exprs.Count != 1)
        {
            return $"not {{ {FormatBody(n.Body)} }}";
        }

        var e = n.Body.Exprs[0];
        return e.With.Count > 0 || e.Terms is LogicalAnd or LogicalOr ? $"not ({FormatBody(n.Body)})" : "not " + FormatBody(n.Body);
    }

    // policy.go formatBinaryLogical / formatLogicalOperand / logicalOperandNeedsParens.
    private static string FormatLogical(string op, Body lhs, Body rhs, bool explicitLhs, bool explicitRhs) =>
        FormatOperand(lhs, explicitLhs, op, false) + " " + op + " " + FormatOperand(rhs, explicitRhs, op, true);

    private static string FormatOperand(Body body, bool explicitBody, string parentOp, bool rhs)
    {
        if (explicitBody || body.Exprs.Count != 1)
        {
            return $"{{ {FormatBody(body)} }}";
        }

        var e = body.Exprs[0];
        var parens = e.With.Count > 0 || e.Terms switch
        {
            LogicalOr => parentOp == "and" || rhs,
            LogicalAnd => parentOp == "and" && rhs,
            _ => false,
        };
        return parens ? $"({FormatBody(body)})" : FormatBody(body);
    }

    /// <summary>Renders an expression approximately as upstream's <c>Expr.String()</c>.</summary>
    public static string FormatExpr(Expr expr)
    {
        var text = expr.Terms switch
        {
            Term t => Format(t),
            CallTerms c => Format(new Call(c.Terms)),
            Not n => FormatNot(n),
            LogicalAnd a => FormatLogical("and", a.Lhs, a.Rhs, a.ExplicitLhs, a.ExplicitRhs),
            LogicalOr o => FormatLogical("or", o.Lhs, o.Rhs, o.ExplicitLhs, o.ExplicitRhs),
            SomeDecl s => "some " + string.Join(", ", s.Symbols.Select(Format)),
            Every ev => $"every {(ev.Key is null ? string.Empty : Format(ev.Key) + ", ")}{Format(ev.Value)} in {Format(ev.Domain)} {{ {FormatBody(ev.Body)} }}",
            _ => expr.Terms.ToString() ?? string.Empty,
        };
        text = expr.Negated ? "not " + text : text;
        return text + string.Concat(expr.With.Select(w => $" with {Format(w.Target)} as {Format(w.Value)}"));
    }

    private static void AppendRef(StringBuilder sb, Ref r)
    {
        var head = r.Terms[0].Value;
        if (head is StringValue hs)
        {
            sb.Append(hs.Value);
        }
        else
        {
            Append(sb, head);
        }

        foreach (var term in r.Terms.Skip(1))
        {
            if (term.Value is StringValue s && IsVarCompatible(s.Value) && !Keywords.Contains(s.Value))
            {
                sb.Append('.').Append(s.Value);
            }
            else
            {
                sb.Append('[');
                Append(sb, term.Value);
                sb.Append(']');
            }
        }
    }

    private static void AppendJoined(StringBuilder sb, IReadOnlyList<Term> terms)
    {
        for (var i = 0; i < terms.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            Append(sb, terms[i].Value);
        }
    }

    // Go strconv.Quote for the printable/escaped characters Rego strings carry.
    private static void AppendQuoted(StringBuilder sb, string s)
    {
        sb.Append('"');
        foreach (var c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case < ' ' or '\u007f':
                    sb.Append("\\x").Append(((int)c).ToString("x2", CultureInfo.InvariantCulture));
                    break;
                default: sb.Append(c); break;
            }
        }

        sb.Append('"');
    }
}
