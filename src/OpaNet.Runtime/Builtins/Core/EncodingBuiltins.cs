// -----------------------------------------------------------------------
// <copyright file="EncodingBuiltins.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------
// Ported from open-policy-agent/opa v1/topdown/encoding.go at commit 7c0ba9d (v1.23.0), Apache-2.0, with the string
// escaping of golang/go src/encoding/json/encode.go and the decoder of src/encoding/base64/base64.go (go1.24),
// BSD-3-Clause.

namespace OpaNet.Rego.Runtime;

using System.Globalization;
using System.Text;
using System.Text.Json;

/// <summary><c>json.marshal</c>, <c>json.unmarshal</c>, <c>base64.encode</c> and <c>base64.decode</c>.</summary>
internal static class EncodingBuiltins
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";

    public static void Register(IBuiltinRegistryBuilder builder)
    {
        builder.Add(new FuncBuiltin("json.marshal", (_, a) => new RegoString(Marshal(a[0]))));
        builder.Add(new FuncBuiltin("json.unmarshal", (_, a) => Unmarshal(Operands.String(a[0], 1))));
        builder.Add(new FuncBuiltin("base64.encode", (_, a) =>
            new RegoString(Convert.ToBase64String(Encoding.UTF8.GetBytes(Operands.String(a[0], 1))))));
        builder.Add(new FuncBuiltin("base64.decode", (_, a) =>
            new RegoString(Encoding.UTF8.GetString(Base64Decode(Encoding.UTF8.GetBytes(Operands.String(a[0], 1)))))));
    }

    /// <summary>Go <c>json.Marshal</c> of OPA's <c>ast.JSON</c> value: sorted keys, sets as arrays, HTML-safe escaping.</summary>
    public static string Marshal(RegoValue value)
    {
        var sb = new StringBuilder();
        Write(sb, value);
        return sb.ToString();
    }

    private static void Write(StringBuilder sb, RegoValue value)
    {
        switch (value)
        {
            case RegoString s:
                WriteString(sb, s.Value);
                break;
            case RegoArray or RegoSet:
                sb.Append('[');
                var first = true;
                foreach (var item in (IEnumerable<RegoValue>)value)
                {
                    sb.Append(first ? string.Empty : ",");
                    Write(sb, item);
                    first = false;
                }

                sb.Append(']');
                break;
            case RegoObject obj:
                // Non-string keys become their JSON text; a later key rendering to the same text wins (Go map); keys sort by bytes.
                var rendered = new SortedDictionary<string, RegoValue>(Comparer<string>.Create(RegoString.CompareCodePoints));
                foreach (var (key, item) in obj)
                {
                    rendered[key is RegoString k ? k.Value : Marshal(key)] = item;
                }

                sb.Append('{');
                first = true;
                foreach (var (name, item) in rendered)
                {
                    sb.Append(first ? string.Empty : ",");
                    WriteString(sb, name);
                    sb.Append(':');
                    Write(sb, item);
                    first = false;
                }

                sb.Append('}');
                break;
            default:
                sb.Append(RegoJson.ToJsonString(value));
                break;
        }
    }

    // encode.go appendString with escapeHTML: control characters, quote, backslash, <, >, &, U+2028 and U+2029.
    private static void WriteString(StringBuilder sb, string s)
    {
        sb.Append('"');
        foreach (var c in s)
        {
            switch (c)
            {
                case '"' or '\\':
                    sb.Append('\\').Append(c);
                    break;
                case '\b':
                    sb.Append("\\b");
                    break;
                case '\f':
                    sb.Append("\\f");
                    break;
                case '\n':
                    sb.Append("\\n");
                    break;
                case '\r':
                    sb.Append("\\r");
                    break;
                case '\t':
                    sb.Append("\\t");
                    break;
                case < ' ' or '<' or '>' or '&' or '\u2028' or '\u2029':
                    sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    break;
                default:
                    sb.Append(c);
                    break;
            }
        }

        sb.Append('"');
    }

    private static RegoValue Unmarshal(string text)
    {
        try
        {
            return RegoJson.Parse(text);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new BuiltinException(ex.Message);
        }
    }

    // base64.go StdEncoding.DecodeString: quanta of four symbols, '\r' and '\n' skipped, strict '=' padding.
    private static byte[] Base64Decode(byte[] src)
    {
        var dst = new List<byte>(src.Length / 4 * 3);
        var si = 0;
        Span<int> dbuf = stackalloc int[4];
        while (si < src.Length)
        {
            dbuf.Clear();
            var dlen = 4;
            for (var j = 0; j < 4; j++)
            {
                if (si == src.Length)
                {
                    if (j == 0)
                    {
                        return dst.ToArray();
                    }

                    throw Corrupt(si - j);
                }

                var input = src[si++];
                var symbol = Alphabet.IndexOf((char)input, StringComparison.Ordinal);
                if (symbol >= 0 && input < 0x80)
                {
                    dbuf[j] = symbol;
                    continue;
                }

                if (input is (byte)'\n' or (byte)'\r')
                {
                    j--;
                    continue;
                }

                if (input != '=' || j < 2)
                {
                    throw Corrupt(si - 1);
                }

                if (j == 2)
                {
                    si = SkipNewlines(src, si);
                    if (si == src.Length)
                    {
                        throw Corrupt(src.Length);
                    }

                    if (src[si] != '=')
                    {
                        throw Corrupt(si - 1);
                    }

                    si++;
                }

                si = SkipNewlines(src, si);
                if (si < src.Length)
                {
                    throw Corrupt(si);
                }

                dlen = j;
                break;
            }

            var val = (dbuf[0] << 18) | (dbuf[1] << 12) | (dbuf[2] << 6) | dbuf[3];
            for (var k = 0; k < dlen - 1; k++)
            {
                dst.Add((byte)(val >> (16 - (8 * k))));
            }
        }

        return dst.ToArray();

        static int SkipNewlines(byte[] src, int si)
        {
            while (si < src.Length && src[si] is (byte)'\n' or (byte)'\r')
            {
                si++;
            }

            return si;
        }

        static BuiltinException Corrupt(int offset) =>
            new($"illegal base64 data at input byte {offset.ToString(CultureInfo.InvariantCulture)}");
    }
}
