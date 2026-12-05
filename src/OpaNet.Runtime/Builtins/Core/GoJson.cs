// -----------------------------------------------------------------------
// <copyright file="GoJson.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/util/json.go (unmarshalJSON) at commit 7c0ba9d (v1.23.0), Apache-2.0, and the
// scanner, Decoder.Token and string unquoting of golang/go src/encoding/json (go1.26, OPA's toolchain), BSD-3-Clause.

namespace OpaNet.Rego.Runtime;

using System.Text;

/// <summary>
/// OPA's <c>util.UnmarshalJSON</c>: a <c>json.Decoder</c> (with <c>UseNumber</c>) decodes the first value, then one
/// <c>Token()</c> call rejects trailing content. Errors carry Go's exact text.
/// </summary>
internal sealed class GoJson
{
    private const int MaxNestingDepth = 10000;
    private const string UnexpectedEof = "unexpected EOF";

    private readonly byte[] data;
    private int pos;
    private int depth;

    private GoJson(string text) => this.data = Encoding.UTF8.GetBytes(text);

    /// <summary>Decodes <paramref name="text"/> as OPA's <c>json.unmarshal</c> does.</summary>
    /// <exception cref="BuiltinException">The text is not accepted; the message is Go's.</exception>
    public static RegoValue Unmarshal(string text)
    {
        var json = new GoJson(text);
        if (!json.SkipSpace())
        {
            throw new BuiltinException("EOF");
        }

        var value = json.Value();

        // util.unmarshalJSON: decoder.Token() after the value; a token is an error, io.EOF and a null token are not.
        if (!json.SkipSpace())
        {
            return value;
        }

        var c = json.data[json.pos];
        string token;
        switch (c)
        {
            case (byte)']' or (byte)'}' or (byte)',' or (byte)':':
                throw Error(c, "looking for beginning of value");
            case (byte)'[' or (byte)'{':
                token = ((char)c).ToString();
                break;
            default:
                token = json.Value() switch
                {
                    RegoNull => string.Empty,
                    RegoString s => s.Value,
                    RegoBoolean b => b.Value ? "%!s(bool=true)" : "%!s(bool=false)",
                    var other => other.ToString()!,
                };
                if (c == (byte)'n')
                {
                    return value;
                }

                break;
        }

        throw new BuiltinException($"error: invalid character '{token}' after top-level value");
    }

    // scanner.go quoteChar: a byte printed as strconv.Quote of the rune with that (Latin-1) value.
    private static BuiltinException Error(byte c, string context)
    {
        var quoted = c switch
        {
            (byte)'\'' => @"'\''",
            (byte)'"' => "'\"'",
            _ => "'" + GoFmt.Quote(((char)c).ToString())[1..^1] + "'",
        };
        return new BuiltinException($"invalid character {quoted} {context}");
    }

    private static bool IsDigit(byte c) => c is >= (byte)'0' and <= (byte)'9';

    // Skips JSON whitespace; false at end of input.
    private bool SkipSpace()
    {
        while (this.pos < this.data.Length && this.data[this.pos] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
        {
            this.pos++;
        }

        return this.pos < this.data.Length;
    }

    private byte Next() => this.pos < this.data.Length ? this.data[this.pos] : throw new BuiltinException(UnexpectedEof);

    // stateBeginValue.
    private RegoValue Value()
    {
        if (!this.SkipSpace())
        {
            throw new BuiltinException(UnexpectedEof);
        }

        var c = this.data[this.pos];
        switch (c)
        {
            case (byte)'{':
                return this.Object();
            case (byte)'[':
                return this.Array();
            case (byte)'"':
                return new RegoString(this.String());
            case (byte)'t':
                this.Literal("true");
                return RegoBoolean.True;
            case (byte)'f':
                this.Literal("false");
                return RegoBoolean.False;
            case (byte)'n':
                this.Literal("null");
                return RegoNull.Instance;
            case (byte)'-' or (>= (byte)'0' and <= (byte)'9'):
                return this.Number();
            default:
                throw Error(c, "looking for beginning of value");
        }
    }

    private void Push(byte c)
    {
        if (++this.depth > MaxNestingDepth)
        {
            throw Error(c, "exceeded max depth");
        }

        this.pos++;
    }

    private RegoObject Object()
    {
        this.Push((byte)'{');
        var entries = new Dictionary<RegoValue, RegoValue>();
        if (!this.SkipSpace())
        {
            throw new BuiltinException(UnexpectedEof);
        }

        if (this.data[this.pos] == (byte)'}')
        {
            this.pos++;
            this.depth--;
            return new RegoObject(entries);
        }

        while (true)
        {
            // stateBeginString.
            if (!this.SkipSpace())
            {
                throw new BuiltinException(UnexpectedEof);
            }

            if (this.data[this.pos] != (byte)'"')
            {
                throw Error(this.data[this.pos], "looking for beginning of object key string");
            }

            var key = new RegoString(this.String());
            if (!this.SkipSpace())
            {
                throw new BuiltinException(UnexpectedEof);
            }

            if (this.data[this.pos] != (byte)':')
            {
                throw Error(this.data[this.pos], "after object key");
            }

            this.pos++;
            entries[key] = this.Value(); // a repeated key keeps its last value, as a Go map does
            if (!this.SkipSpace())
            {
                throw new BuiltinException(UnexpectedEof);
            }

            var c = this.data[this.pos++];
            if (c == (byte)'}')
            {
                this.depth--;
                return new RegoObject(entries);
            }

            if (c != (byte)',')
            {
                throw Error(c, "after object key:value pair");
            }
        }
    }

    private RegoArray Array()
    {
        this.Push((byte)'[');
        var items = new List<RegoValue>();
        if (!this.SkipSpace())
        {
            throw new BuiltinException(UnexpectedEof);
        }

        if (this.data[this.pos] == (byte)']')
        {
            this.pos++;
            this.depth--;
            return new RegoArray(items);
        }

        while (true)
        {
            items.Add(this.Value());
            if (!this.SkipSpace())
            {
                throw new BuiltinException(UnexpectedEof);
            }

            var c = this.data[this.pos++];
            if (c == (byte)']')
            {
                this.depth--;
                return new RegoArray(items);
            }

            if (c != (byte)',')
            {
                throw Error(c, "after array element");
            }
        }
    }

    private void Literal(string word)
    {
        this.pos++;
        for (var i = 1; i < word.Length; i++)
        {
            var c = this.Next();
            if (c != (byte)word[i])
            {
                throw Error(c, $"in literal {word} (expecting '{word[i]}')");
            }

            this.pos++;
        }
    }

    // stateNeg .. stateE0; the literal text is kept exactly (json.Number).
    private RegoNumber Number()
    {
        var start = this.pos;
        if (this.data[this.pos] == (byte)'-')
        {
            this.pos++;
            if (!IsDigit(this.Next()))
            {
                throw Error(this.data[this.pos], "in numeric literal");
            }
        }

        if (this.data[this.pos++] != (byte)'0')
        {
            this.Digits();
        }

        if (this.pos < this.data.Length && this.data[this.pos] == (byte)'.')
        {
            this.pos++;
            if (!IsDigit(this.Next()))
            {
                throw Error(this.data[this.pos], "after decimal point in numeric literal");
            }

            this.Digits();
        }

        if (this.pos < this.data.Length && this.data[this.pos] is (byte)'e' or (byte)'E')
        {
            this.pos++;
            if (this.Next() is (byte)'+' or (byte)'-')
            {
                this.pos++;
            }

            if (!IsDigit(this.Next()))
            {
                throw Error(this.data[this.pos], "in exponent of numeric literal");
            }

            this.Digits();
        }

        return RegoNumber.Parse(CheckExponent(Encoding.ASCII.GetString(this.data, start, this.pos - start)));
    }

    // ast.InterfaceToValue -> NumberChecked: a number whose big.Float binary exponent exceeds maxNumberExp (1e5) in
    // magnitude is rejected. The exponent is taken from the decimal position of the leading significant digit.
    private static string CheckExponent(string s)
    {
        const int MaxNumberExp = 100_000;
        var e = s.IndexOfAny(['e', 'E']);
        if (e < 0)
        {
            return s;
        }

        var mantissa = s[..e].TrimStart('-');
        var point = mantissa.IndexOf('.');
        var digits = point < 0 ? mantissa : mantissa.Remove(point, 1);
        var first = digits.AsSpan().IndexOfAnyExcept('0');
        if (first < 0)
        {
            return s;
        }

        var tooBig = !long.TryParse(s.AsSpan(e + 1), System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var exp10);
        if (!tooBig)
        {
            // |x| = 0.d... * 10^(intDigits - first + exp10), so the binary exponent is about that times log2(10).
            var decimalExp = (point < 0 ? mantissa.Length : point) - first + (double)exp10;
            var binaryExp = Math.Floor(((decimalExp - 1) * Math.Log2(10)) + Math.Log2(digits[first] - '0')) + 1;
            tooBig = binaryExp > MaxNumberExp || binaryExp < -MaxNumberExp;
        }

        return tooBig ? throw new BuiltinException("invalid number: number too big") : s;
    }

    private void Digits()
    {
        while (this.pos < this.data.Length && IsDigit(this.data[this.pos]))
        {
            this.pos++;
        }
    }

    // stateInString with decode.go unquote: a surrogate escape not followed by its pair becomes U+FFFD.
    private string String()
    {
        this.pos++;
        var sb = new StringBuilder();
        var runStart = this.pos;
        while (true)
        {
            var c = this.Next();
            if (c == (byte)'"')
            {
                sb.Append(Encoding.UTF8.GetString(this.data, runStart, this.pos - runStart));
                this.pos++;
                return sb.ToString();
            }

            if (c < 0x20)
            {
                throw Error(c, "in string literal");
            }

            if (c != (byte)'\\')
            {
                this.pos++;
                continue;
            }

            sb.Append(Encoding.UTF8.GetString(this.data, runStart, this.pos - runStart));
            this.pos++;
            var e = this.Next();
            this.pos++;
            switch (e)
            {
                case (byte)'"' or (byte)'\\' or (byte)'/':
                    sb.Append((char)e);
                    break;
                case (byte)'b': sb.Append('\b'); break;
                case (byte)'f': sb.Append('\f'); break;
                case (byte)'n': sb.Append('\n'); break;
                case (byte)'r': sb.Append('\r'); break;
                case (byte)'t': sb.Append('\t'); break;
                case (byte)'u':
                    var r = this.Hex4();
                    if (char.IsHighSurrogate((char)r) && this.pos + 1 < this.data.Length
                        && this.data[this.pos] == (byte)'\\' && this.data[this.pos + 1] == (byte)'u')
                    {
                        var save = this.pos;
                        this.pos += 2;
                        var low = this.Hex4();
                        if (char.IsLowSurrogate((char)low))
                        {
                            sb.Append((char)r).Append((char)low);
                            break;
                        }

                        this.pos = save;
                    }

                    sb.Append(char.IsSurrogate((char)r) ? '\uFFFD' : (char)r);
                    break;
                default:
                    throw Error(e, "in string escape code");
            }

            runStart = this.pos;
        }
    }

    private int Hex4()
    {
        var r = 0;
        for (var i = 0; i < 4; i++)
        {
            var c = this.Next();
            var digit = c switch
            {
                >= (byte)'0' and <= (byte)'9' => c - '0',
                >= (byte)'a' and <= (byte)'f' => c - 'a' + 10,
                >= (byte)'A' and <= (byte)'F' => c - 'A' + 10,
                _ => throw Error(c, @"in \u hexadecimal character escape"),
            };
            r = (r * 16) + digit;
            this.pos++;
        }

        return r;
    }
}
