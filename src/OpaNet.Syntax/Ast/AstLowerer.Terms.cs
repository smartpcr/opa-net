// -----------------------------------------------------------------------
// <copyright file="AstLowerer.Terms.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Ast;

using System.Text;
using System.Text.Json;
using OpaNet.Rego.Syntax;

/// <content>Term lowering (parser.go parseTerm .. parseTermIn).</content>
public static partial class AstLowerer
{
    private sealed partial class Session
    {
        private static string OperatorName(SyntaxKind kind) => kind switch
        {
            SyntaxKind.PlusToken => "plus",
            SyntaxKind.MinusToken => "minus",
            SyntaxKind.AsteriskToken => "mul",
            SyntaxKind.SlashToken => "div",
            SyntaxKind.PercentToken => "rem",
            SyntaxKind.AmpersandToken => "and",
            SyntaxKind.BarToken => "or",
            SyntaxKind.EqualsEqualsToken => "equal",
            SyntaxKind.ExclamationEqualsToken => "neq",
            SyntaxKind.LessThanToken => "lt",
            SyntaxKind.LessThanEqualsToken => "lte",
            SyntaxKind.GreaterThanToken => "gt",
            SyntaxKind.GreaterThanEqualsToken => "gte",
            SyntaxKind.ColonEqualsToken => "assign",
            SyntaxKind.EqualsToken => "eq",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not an infix operator."),
        };

        // Go's json.Unmarshal decodes an unpaired surrogate escape to U+FFFD.
        private static string ReplaceLoneSurrogates(string value)
        {
            StringBuilder? fixedUp = null;
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
                {
                    fixedUp?.Append(c).Append(value[i + 1]);
                    i++;
                    continue;
                }

                if (char.IsSurrogate(c))
                {
                    fixedUp ??= new StringBuilder(value, 0, i, value.Length);
                    fixedUp.Append('\uFFFD');
                    continue;
                }

                fixedUp?.Append(c);
            }

            return fixedUp?.ToString() ?? value;
        }

        private static string DecodeString(SyntaxToken token) => token.Kind == SyntaxKind.RawStringToken
            ? token.Text[1..^1]
            : ReplaceLoneSurrogates(Lexer.DecodeStringLiteral(token.Text)
                ?? throw new LoweringException(token, $"illegal string literal: {token.Text}"));

        private static SyntaxNode Unparenthesize(SyntaxNode node)
        {
            while (node.Kind == SyntaxKind.ParenthesizedExpression && !IsGroup(node))
            {
                node = (SyntaxNode)node.ChildNodesAndTokens[1];
            }

            return node;
        }

        // A parenthesized logical group (`(a or b)`, `(not x)`, `(a with x)`) rather than a parenthesized term.
        private static bool IsGroup(SyntaxNode paren) =>
            paren.ChildNodesAndTokens[1] is SyntaxNode inner && (inner.Kind is SyntaxKind.LogicalOrExpression
                or SyntaxKind.LogicalAndExpression or SyntaxKind.NotExpression or SyntaxKind.Literal
                || (inner.Kind == SyntaxKind.ParenthesizedExpression && IsGroup(inner)));

        private static int FindEqual(Dictionary<int, List<int>> buckets, int hash, Term term, Func<int, Term> at)
        {
            if (buckets.TryGetValue(hash, out var bucket))
            {
                foreach (var index in bucket)
                {
                    if (AstComparer.Compare(at(index), term) == 0)
                    {
                        return index;
                    }
                }
            }

            return -1;
        }

        private static void AddToBucket(Dictionary<int, List<int>> buckets, int hash, int index)
        {
            if (!buckets.TryGetValue(hash, out var bucket))
            {
                buckets[hash] = bucket = [];
            }

            bucket.Add(index);
        }

        // A hash consistent with AstComparer: terms that compare equal hash equally (numbers by exact value, sets and
        // objects independent of order). Rare kinds hash by kind only and fall back to AstComparer within the bucket.
        private static int StructuralHash(Term? term) => term is null ? 0 : StructuralHash(term.Value);

        private static int StructuralHash(AstValue? value) => value switch
        {
            null => 0,
            NullValue => 1,
            BooleanValue b => HashCode.Combine(2, b.Value),
            NumberValue n => HashCode.Combine(3, NumberHash(n.Text)),
            StringValue s => HashCode.Combine(4, StringComparer.Ordinal.GetHashCode(s.Value)),
            Var v => HashCode.Combine(5, StringComparer.Ordinal.GetHashCode(v.Name)),
            Ref r => OrderedHash(6, r.Terms),
            ArrayValue a => OrderedHash(7, a.Elements),
            ObjectValue o => UnorderedHash(8, o.Items.Select(i => HashCode.Combine(StructuralHash(i.Key), StructuralHash(i.Value)))),
            SetValue s => UnorderedHash(9, s.Elements.Select(e => StructuralHash(e))),
            Call c => OrderedHash(10, c.Terms),
            _ => value.GetType().GetHashCode(),
        };

        private static int OrderedHash(int seed, IReadOnlyList<Term> terms)
        {
            var hash = new HashCode();
            hash.Add(seed);
            foreach (var term in terms)
            {
                hash.Add(StructuralHash(term));
            }

            return hash.ToHashCode();
        }

        private static int UnorderedHash(int seed, IEnumerable<int> hashes)
        {
            var count = 0;
            var sum = 0;
            foreach (var hash in hashes)
            {
                count++;
                sum = unchecked(sum + hash);
            }

            return HashCode.Combine(seed, count, sum);
        }

        // Hashes a JSON number by value: strips sign of zero, leading/trailing zeros and folds the exponent, so 1, 1.0,
        // 10e-1 and 0.1e1 hash equally.
        private static int NumberHash(string text)
        {
            var span = text.AsSpan();
            var negative = span.Length > 0 && span[0] == '-';
            if (negative || (span.Length > 0 && span[0] == '+'))
            {
                span = span[1..];
            }

            var exponent = System.Numerics.BigInteger.Zero;
            var e = span.IndexOfAny('e', 'E');
            if (e >= 0)
            {
                if (!System.Numerics.BigInteger.TryParse(span[(e + 1)..], System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out exponent))
                {
                    return StringComparer.Ordinal.GetHashCode(text);
                }

                span = span[..e];
            }

            var dot = span.IndexOf('.');
            var integer = dot >= 0 ? span[..dot] : span;
            var fraction = dot >= 0 ? span[(dot + 1)..] : [];
            exponent -= fraction.Length;

            var digits = new StringBuilder(integer.Length + fraction.Length).Append(integer).Append(fraction).ToString().TrimStart('0');
            var trimmed = digits.TrimEnd('0');
            if (trimmed.Length == 0)
            {
                return 0;
            }

            exponent += digits.Length - trimmed.Length;
            return HashCode.Combine(negative, StringComparer.Ordinal.GetHashCode(trimmed), exponent);
        }

        private Term LowerVar(SyntaxNode variable)
        {
            var token = variable.ChildTokens().Single();
            return token.Text == "_"
                ? this.Wildcard(variable.Location)
                : new Term(new Var(token.Text)) { Location = variable.Location };
        }

        private Term LowerTerm(SyntaxNode node)
        {
            var location = node.Location;
            switch (node.Kind)
            {
                case SyntaxKind.Variable:
                    var variable = this.LowerVar(node);
                    return variable.Value is Var { Name: "data" or "input" } ? new Term(new Ref([variable])) { Location = location } : variable;
                case SyntaxKind.ScalarLiteral:
                    return new Term(LowerScalar(node)) { Location = location };
                case SyntaxKind.UnaryExpression:
                    var operand = (SyntaxNode)node.ChildNodesAndTokens[1];
                    if (operand.Kind == SyntaxKind.ScalarLiteral && LowerScalar(operand) is NumberValue number)
                    {
                        return new Term(new NumberValue("-" + number.Text)) { Location = location };
                    }

                    // parser.go parseTerm: `minus` is the interned ref (no location); `0` sits at the `-` token.
                    var minus = Op("minus");
                    var zero = new Term(new NumberValue("0")) { Location = node.ChildNodesAndTokens[0].Location };
                    return new Term(new Call([minus, zero, this.LowerTerm(operand)])) { Location = location };
                case SyntaxKind.ParenthesizedExpression:
                    // parser.go parseTerm: the inner term keeps its row/col, its text grows to the parentheses.
                    var inner = this.LowerTerm((SyntaxNode)node.ChildNodesAndTokens[1]);
                    return inner.Location is null ? inner : new Term(inner.Value) { Location = inner.Location with { Text = location.Text } };
                case SyntaxKind.BinaryExpression:
                    // parser.go parseTermInfixCall: the call takes its left operand's row/col (a parenthesized operand
                    // keeps its inner row/col) with its own text.
                    var operands = this.LowerBinary(node);
                    var left = operands.Count > 1 ? operands[1].Location : null;
                    return new Term(new Call(operands)) { Location = left is null ? location : location with { Row = left.Row, Col = left.Col } };
                case SyntaxKind.Ref:
                    var reference = this.LowerRef(node);
                    return new Term(reference) { Location = this.RefLocation(node, reference) ?? location };
                case SyntaxKind.Call:
                    return this.LowerCall(node);
                case SyntaxKind.ArrayLiteral:
                    return new Term(new ArrayValue(this.LowerTermList(node))) { Location = location };
                case SyntaxKind.SetLiteral:
                    // ast.Set and ast.Object keep one of equal elements/keys (3.5 and 3.50 are equal).
                    // Bucketed by a structural hash consistent with AstComparer, so de-duplication stays near-linear.
                    var elements = new List<Term>();
                    var elementBuckets = new Dictionary<int, List<int>>();
                    foreach (var element in this.LowerTermList(node))
                    {
                        var elementHash = StructuralHash(element);
                        if (FindEqual(elementBuckets, elementHash, element, i => elements[i]) < 0)
                        {
                            elements.Add(element);
                            AddToBucket(elementBuckets, elementHash, elements.Count - 1);
                        }
                    }

                    return new Term(new SetValue(elements)) { Location = location };
                case SyntaxKind.ObjectLiteral:
                    var items = new List<ObjectItem>();
                    var keyBuckets = new Dictionary<int, List<int>>();
                    foreach (var entry in Terms(node.ChildNodes().FirstOrDefault()))
                    {
                        var parts = entry.ChildNodes().ToList();
                        var key = this.LowerTerm(parts[0]);
                        var item = new ObjectItem(key, this.LowerTerm(parts[1]));
                        var keyHash = StructuralHash(key);
                        var existing = FindEqual(keyBuckets, keyHash, key, i => items[i].Key);
                        if (existing >= 0)
                        {
                            items[existing] = items[existing] with { Value = item.Value };
                        }
                        else
                        {
                            items.Add(item);
                            AddToBucket(keyBuckets, keyHash, items.Count - 1);
                        }
                    }

                    return new Term(new ObjectValue(items)) { Location = location };
                case SyntaxKind.ArrayComprehension or SyntaxKind.SetComprehension:
                    var head = this.LowerTerm((SyntaxNode)node.ChildNodesAndTokens[1]);
                    var body = this.LowerQuery((SyntaxNode)node.ChildNodesAndTokens[3]);
                    return new Term(node.Kind == SyntaxKind.ArrayComprehension
                        ? new ArrayComprehension(head, body)
                        : new SetComprehension(head, body)) { Location = location };
                case SyntaxKind.ObjectComprehension:
                    var k = this.LowerTerm((SyntaxNode)node.ChildNodesAndTokens[1]);
                    var v = this.LowerTerm((SyntaxNode)node.ChildNodesAndTokens[3]);
                    return new Term(new ObjectComprehension(k, v, this.LowerQuery((SyntaxNode)node.ChildNodesAndTokens[5]))) { Location = location };
                case SyntaxKind.TemplateString:
                    return this.LowerTemplate(node);
                default:
                    throw new LoweringException(node, $"unexpected {node.Kind} in term position");
            }
        }

        private static AstValue LowerScalar(SyntaxNode node)
        {
            var tokens = node.ChildTokens().ToList();
            var token = tokens[^1];
            return token.Kind switch
            {
                SyntaxKind.NumberToken => new NumberValue(tokens.Count == 2 ? "." + token.Text : token.Text),
                SyntaxKind.StringToken or SyntaxKind.RawStringToken => new StringValue(DecodeString(token)),
                SyntaxKind.TrueKeyword => new BooleanValue(true),
                SyntaxKind.FalseKeyword => new BooleanValue(false),
                SyntaxKind.NullKeyword => NullValue.Instance,
                _ => throw new LoweringException(node, $"unexpected {token.Kind} literal"),
            };
        }

        private List<Term> LowerBinary(SyntaxNode node)
        {
            var children = node.ChildNodesAndTokens;
            if (children.Count == 5)
            {
                // `k, v in xs`
                var key = this.LowerTerm((SyntaxNode)children[0]);
                var value = this.LowerTerm((SyntaxNode)children[2]);
                return [MemberAt(true, children[3].Location), key, value, this.LowerTerm((SyntaxNode)children[4])];
            }

            var lhs = this.LowerTerm((SyntaxNode)children[0]);
            var opLocation = children[1].Location;
            var op = children[1].Kind == SyntaxKind.InKeyword
                ? MemberAt(false, opLocation)
                : OpAt(opLocation, new Var(OperatorName(children[1].Kind)));
            return [op, lhs, this.LowerTerm((SyntaxNode)children[2])];
        }

        private Ref LowerRef(SyntaxNode node)
        {
            var children = node.ChildNodes().ToList();
            var baseNode = Unparenthesize(children[0]);
            var terms = new List<Term>();
            if (baseNode.Kind == SyntaxKind.Variable)
            {
                terms.Add(this.LowerVar(baseNode));
            }
            else
            {
                var head = this.LowerTerm(baseNode);
                if (head.Value is Ref inner)
                {
                    terms.AddRange(inner.Terms);
                }
                else
                {
                    terms.Add(head);
                }
            }

            foreach (var segment in children.Skip(1))
            {
                if (segment.Kind == SyntaxKind.DotRefSegment)
                {
                    var name = segment.ChildTokens().Last();
                    terms.Add(new Term(new StringValue(name.Text)) { Location = name.Location });
                }
                else
                {
                    terms.Add(this.LowerTerm((SyntaxNode)segment.ChildNodesAndTokens[1]));
                }
            }

            return new Ref(terms);
        }

        // parser.go parseTermFinish: a ref on a composite head copies the head's location, but its text starts at
        // the head's last token (`[1, 2][0]` reads "][0]").
        private Location? RefLocation(SyntaxNode node, Ref reference)
        {
            var headNode = node.ChildNodes().First();
            if (headNode.Kind is SyntaxKind.Variable or SyntaxKind.Call || reference.Terms[0].Location is not { } head)
            {
                return null;
            }

            var start = headNode.DescendantTokens().Last().Span.Start;
            return head with { Text = tree.Source.GetLocation(TextSpan.FromBounds(start, node.Span.End)).Text };
        }

        private Term LowerCall(SyntaxNode node)
        {
            var callee = (SyntaxNode)node.ChildNodesAndTokens[0];
            if (callee.Kind is not (SyntaxKind.Variable or SyntaxKind.Ref))
            {
                // Only a var or a ref names a function; `1(a)` or `[x](a)` is a parse error, never a crash (FUZ-001).
                throw new LoweringException(callee, $"illegal call: {callee} cannot name a function");
            }

            var op = callee.Kind == SyntaxKind.Variable
                ? new Term(new Ref([this.LowerVar(callee)])) { Location = callee.Location }
                : new Term(this.LowerRef(callee)) { Location = callee.Location };
            var args = this.LowerTermList((SyntaxNode)node.ChildNodesAndTokens[1]);
            if (args.Count == 0 && op.Value is Ref { Terms: [{ Value: Var { Name: "set" } }] })
            {
                return new Term(new SetValue([])) { Location = node.Location };
            }

            return new Term(new Call([op, .. args])) { Location = node.Location };
        }

        // The terms of the TermList child of an array, set, argument or rule argument list.
        private List<Term> LowerTermList(SyntaxNode node) =>
            [.. Terms(node.ChildNodes().FirstOrDefault(n => n.Kind == SyntaxKind.TermList)).Select(this.LowerTerm)];
    }
}
