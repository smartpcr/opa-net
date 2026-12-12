// -----------------------------------------------------------------------
// <copyright file="SkeletonBuiltinsTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Runtime.Tests;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NodaTime;
using NodaTime.Testing;
using OpaNet.Rego;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Pipeline;
using OpaNet.Rego.Runtime;
using OpaNet.Rego.Syntax;

/// <summary>Stage 4.3 skeleton builtins evaluated through <see cref="DefaultBuiltins.Registry"/>.</summary>
[TestClass]
public sealed class SkeletonBuiltinsTests
{
    private static readonly BuiltinServices Services = new(new FakeClock(Instant.FromUtc(2026, 1, 1, 0, 0)), new SeededRandom(1));

    [TestMethod]
    [DataRow("1 == 1.0", "true")]
    [DataRow("[1 != 2, 1 < 2, 2 <= 2, \"b\" > \"a\", null >= false]", "[true,true,true,true,false]")]
    [DataRow("[2 in {1, 2}, 3 in [1, 2], 1 in {\"k\": 1}]", "[true,false,true]")]
    [DataRow("[(\"k\", 1 in {\"k\": 1}), (1, \"b\" in [\"a\", \"b\"]), (5, 1 in [1])]", "[true,true,false]")]
    public void Operators(string query, string expected) => Json(query).Should().Be(RegoJson.ToJsonString(RegoJson.Parse(expected)));

    [TestMethod]
    [DataRow("1.5 + 2.5", "4")]
    [DataRow("1 + 2.5", "3.5")]
    [DataRow("1e30 + 1", "1000000000000000000000000000001")]
    [DataRow("9223372036854775807 * 10", "92233720368547758070")]
    [DataRow("[1 / 4, 6 / 3, 7 % 3, -7 % 3, 4.0 % 3]", "[0.25,2,1,-1,1]")]
    [DataRow("[abs(-2.5), round(2.5), round(-2.5), ceil(1.2), floor(-1.2), ceil(1e30 + 0.5)]",
             "[2.5,3,-3,2,-2,1000000000000000000024696061952]")]
    [DataRow("[1 / 3, 2 / 3, 0.1 + 0.2, 1234567.5 * 1, 1e-7 * 1.5, 0.0001 * 1.5]",
             "[0.33333333333333333334,0.6666666666666666667,0.3,1.2345675e+06,1.5e-07,0.00015]")]
    [DataRow("[abs(-123456789012345678901234567890), round(12345678901234567890.5), 123456789012345678901234567890 / 10]",
             "[123456789012345678900000000000,12345678901234567890,12345678901234567890000000000]")]
    [DataRow("[product([1.1, 1.1, 1.1]), sum([0.1, 0.2, 0.3]), sum([123456789012345678901234567890, 1, 0.5]), sum([123456789012345678901234567890, 1])]",
             "[1.3310000000000002,0.6,123456789012345678900000000000,123456789012345678901234567891]")]
    [DataRow("[numbers.range(1, 3), numbers.range(2, 0)]", "[[1,2,3],[2,1,0]]")]
    [DataRow("[to_number(null), to_number(true), to_number(\"-42.0\"), to_number(\"1e2\"), to_number(\".5\")]", "[0,1,-42,100,0.5]")]
    [DataRow("[to_number(\"123456789012345678901234567890\"), to_number(\"-007\")]", "[123456789012345678901234567890,-7]")]
    [DataRow("[format_int(255, 16), format_int(-10.9, 2), format_int(8, 8), format_int(12345678901234567890, 10)]",
             "[\"ff\",\"-1010\",\"10\",\"12345678901234567890\"]")]
    [DataRow("{1, 2, 3} - {2}", "[1,3]")]
    [DataRow("[-9223372036854775808 / -1, -9223372036854775808 / 2]", "[9223372036854775808,-4611686018427387904]")]
    [DataRow("[1e-700000000 * 1, 1e-700000000 / 3, 1e-700000000 + 0.5]", "[0,0,0.5]")]
    public void Numbers(string query, string expected) => Json(query).Should().Be(RegoJson.ToJsonString(RegoJson.Parse(expected)));

    [TestMethod]
    [DataRow("[concat(\", \", [\"a\", \"b\"]), concat(\"\", {\"b\", \"a\"}), concat(\"-\", [])]", "[\"a, b\",\"ab\",\"\"]")]
    [DataRow("[contains(\"h\u00e9llo\", \"\u00e9l\"), startswith(\"\u65e5\u672c\", \"\u65e5\"), endswith(\"abc\", \"bc\"), contains(\"abc\", \"\")]",
             "[true,true,true,true]")]
    [DataRow("[lower(\"\u00c9A\"), upper(\"\u00e9a\"), trim_space(\"\\u00a0\\t x \\n\\u2003\")]", "[\"\u00e9a\",\"\u00c9A\",\"x\"]")]
    [DataRow("[lower(\"A\u0130B\"), upper(\"a\u0131b\"), lower(\"\u0131\"), upper(\"\u0130\"), upper(\"\U00010428\")]",
             "[\"aib\",\"AIB\",\"\u0131\",\"\u0130\",\"\U00010400\"]")]
    [DataRow("[split(\"a.b\", \".\"), split(\"\u65e5\u672c\", \"\"), split(\"\", \"\"), split(\"\", \".\"), split(\"abc\", \"x\")]",
             "[[\"a\",\"b\"],[\"\u65e5\",\"\u672c\"],[],[\"\"],[\"abc\"]]")]
    [DataRow("[replace(\"aaaa\", \"aa\", \"b\"), replace(\"abc\", \"\", \"-\"), replace(\"\", \"\", \"-\"), replace(\"\u65e5\u672c\", \"\u672c\", \"x\")]",
             "[\"bb\",\"-a-b-c-\",\"-\",\"\u65e5x\"]")]
    [DataRow("[indexof(\"h\u00e9llo\", \"l\"), indexof(\"\u65e5\u672c\u8a9e\", \"\u8a9e\"), indexof(\"abc\", \"z\"), indexof(\"\U0001F600a\", \"a\")]",
             "[2,2,-1,1]")]
    [DataRow("[substring(\"\u00e5\u00e4\u00f6\", 1, 1), substring(\"\U0001F600ab\", 1, -1), substring(\"abc\", 5, 1), substring(\"\", 0, 1), substring(\"abc\", 1, 100)]",
             "[\"\u00e4\",\"ab\",\"\",\"\",\"bc\"]")]
    [DataRow("[is_string(\"a\"), is_number(\"a\"), is_boolean(false), is_array([]), is_set(set()), is_object({}), is_null(null), is_null(1)]",
             "[true,false,true,true,true,true,true,false]")]
    [DataRow("[type_name(1), type_name(\"a\"), type_name(set()), type_name({}), type_name([]), type_name(null), type_name(true)]",
             "[\"number\",\"string\",\"set\",\"object\",\"array\",\"null\",\"boolean\"]")]
    public void Strings_AndTypes(string query, string expected) => Json(query).Should().Be(RegoJson.ToJsonString(RegoJson.Parse(expected)));

    // Expected outputs are what Go 1.24's fmt.Sprintf prints for the same operands.
    [TestMethod]
    [DataRow("`%v|%d|%.2f|%q`, [[1,\"a\"], 42, 3.14159, \"x\"]", "[1, \"a\"]|42|3.14|\"x\"")]
    [DataRow("`%x|%.1x|%.2X|%.3s|%5.1s|%-4s|%+q`, [\"\u65e5\", \"\u65e5\", \"\u00e9a\", \"\u65e5\u672c\u8a9e\u65e5\", \"\u65e5\u672c\", \"ab\", \"\u65e5\"]",
             "e697a5|e6|C3A9|\u65e5\u672c\u8a9e|    \u65e5|ab  |\"\\u65e5\"")]
    [DataRow("`%f, %3.1f, %.3f, %e, %g, %v, %v`, [0.0, 100.0, 0.0, 123456.789, 1e21, 2e308, 1.5e-7]",
             "0.000000, 100.0, 0.000, 1.234568e+05, 1e+21, 2e308, 1.5e-07")]
    [DataRow("`%.1e|%G|%.3g|%+.1f|%08.2f|%-8.2f|`, [0.15, 1e-7, 1234.5678, 2.25, -3.14159, 2.5]",
             "1.5e-01|1E-07|1.23e+03|+2.2|-0003.14|2.50    |")]
    [DataRow("`%02d|%+d|%5d|%-5d|%x|%#X|%o|%b|%c|%q|%U|%08.3d`, [5, 3, -42, 7, 255, 255, 8, 5, 26085, 65, 9731, -7]",
             "05|+3|  -42|7    |ff|0XFF|10|101|\u65e5|'A'|U+2603|    -007")]
    [DataRow("`%d|%s|%x|%+d|%c`, [123456789123456789123, 123456789123456789123, 18446744073709551616, 18446744073709551616, 1e400]",
             "123456789123456789123|123456789123456789123|10000000000000000|+18446744073709551616|%!c(string=1e400)")]
    [DataRow("`%v|%s|%#v|%06s`, [{\"b\": [true, null], \"a\": {1}}, set(), \"q\\\"\\n\", \"ab\"]",
             "{\"a\": {1}, \"b\": [true, null]}|set()|\"q\\\"\\n\"|0000ab")]
    [DataRow("`%t|%d|%d|100%%|%[1]s|%`, [\"x\", 1]", "%!t(string=x)|1|%!d(MISSING)|100%|x|%!(NOVERB)")]
    [DataRow("`%d`, [1, \"a\", 2.5, 12345678901234567890]", "1%!(EXTRA string=a, float64=2.5, *big.Int=12345678901234567890)")]
    [DataRow("`%c`, [18446744073709551616]", "%!c(big.Int=18446744073709551616)")]
    [DataRow("`%#.0f|%#g|%#g|%#.3g|%#e|%#.0e`, [1.0, 1.0, 123456.0, 100.0, 0.0, 5.0]", "1.|1.00000|123456.|100.|0.000000e+00|5.e+00")]
    [DataRow("`%x|%X|%.1x|%x|%#x|%#.0x|%x`, [1.5, -1.5, 1.96875, 0.0, 1.0, 1.0, 5e-324]",
             "0x1.8p+00|-0X1.8P+00|0x1.0p+01|0x0p+00|0x1.0000p+00|0x1.p+00|0x1p-1074")]
    [DataRow("`%10.2x|%-12X|%+x`, [3.0, 0.1, 1e300]", "0x1.80p+01|0X1.999999999999AP-04|+0x1.7e43c8800759cp+996")]
    [DataRow("`%v|%d|%v|%v|%d`, [1e30 + 1, 1e30 + 1, 2.5 * 2, 1e30, 1.0]",
             "1000000000000000000000000000001|1000000000000000000000000000001|5|1e+30|%!d(float64=1)")]
    [DataRow("`%c|%*s|%.*f|%d`, [60 + 5, 1 + 2, \"x\", 1 + 1, 3.14159, 2 * 21]", "A|  x|3.14|42")]
    public void Sprintf_MatchesGoFmt(string operands, string expected)
    {
        var set = Evaluate($"x := sprintf({operands})");
        set.IsUndefined.Should().BeFalse(operands);
        set.Results.Single().Bindings["x"].Should().Be(new RegoString(expected));
    }

    [TestMethod]
    [DataRow("1 / 0", "eval_builtin_error", "div: divide by zero")]
    [DataRow("1 % 0", "eval_builtin_error", "rem: modulo by zero")]
    [DataRow("1.5 % 1", "eval_builtin_error", "rem: modulo on floating-point number")]
    [DataRow("1e700000000 / 1", "eval_builtin_error", "div: number too big")]
    [DataRow("1e700000000 + 1", "eval_builtin_error", "plus: number too big")]
    [DataRow("-1e700000000 * 0.5", "eval_builtin_error", "mul: number too big")]
    [DataRow("1e600000000 - 0.5", "eval_builtin_error", "minus: number too big")]
    [DataRow("round(1e700000000)", "eval_builtin_error", "round: number too big")]
    [DataRow("abs(-1e700000000)", "eval_builtin_error", "abs: number too big")]
    [DataRow("sum([1e700000000, 1])", "eval_builtin_error", "sum: number too big")]
    [DataRow("1e700000000 % 1", "eval_builtin_error", "rem: modulo on floating-point number")]
    [DataRow("{1} - input.n", "eval_type_error", "minus: operand 2 must be set but got number")]
    [DataRow("input.s - 1", "eval_type_error", "minus: operand 1 must be one of {number, set} but got string")]
    [DataRow("numbers.range(1.5, 2)", "eval_type_error", "numbers.range: operand 1 must be integer number but got floating-point number")]
    [DataRow("to_number(\"broken\")", "eval_builtin_error", "to_number: strconv.ParseFloat: parsing \"broken\": invalid syntax")]
    [DataRow("to_number(\"-Inf\")", "eval_type_error", null)]
    [DataRow("format_int(1, 3)", "eval_type_error", "format_int: operand 2 must be one of {2, 8, 10, 16}")]
    [DataRow("count(input.z)", "eval_type_error", "count: operand 1 must be one of {array, object, set, string} but got null")]
    [DataRow("sum([1, input.s])", "eval_type_error", "sum: operand 1 must be array of numbers but got array containing string")]
    [DataRow("max(input.n)", "eval_type_error", "max: operand 1 must be one of {set, array} but got number")]
    [DataRow("union({input.n})", "eval_type_error", "union: operand 1 must be set of sets but got set containing number")]
    [DataRow("indexof(\"abc\", \"\")", "eval_builtin_error", "indexof: empty search character")]
    [DataRow("substring(\"abc\", -1, 1)", "eval_builtin_error", "substring: negative offset")]
    [DataRow("substring(\"abc\", 1.5, 1)", "eval_type_error", "substring: operand 2 must be integer number but got floating-point number")]
    [DataRow("concat(\",\", [input.n])", "eval_type_error", "concat: operand 2 must be array of strings but got array containing number")]
    [DataRow("concat(\",\", input.s)", "eval_type_error", "concat: operand 2 must be one of {set, array} but got string")]
    [DataRow("upper(input.n)", "eval_type_error", "upper: operand 1 must be string but got number")]
    [DataRow("sprintf(\"%d\", input.n)", "eval_type_error", "sprintf: operand 2 must be array but got number")]
    [DataRow("array.concat(input.n, [])", "eval_type_error", "array.concat: operand 1 must be array but got number")]
    [DataRow("array.slice([1], 0, 1.5)", "eval_type_error", "array.slice: operand 3 must be integer number but got floating-point number")]
    [DataRow("object.get(input.n, \"a\", 0)", "eval_type_error", "object.get: operand 1 must be object but got number")]
    [DataRow("object.remove({}, input.s)", "eval_type_error", "object.remove: operand 2 must be one of {object, set, array} but got string")]
    [DataRow("object.union({}, input.n)", "eval_type_error", "object.union: operand 2 must be object but got number")]
    [DataRow("json.unmarshal(input.n)", "eval_type_error", "json.unmarshal: operand 1 must be string but got number")]
    [DataRow("json.unmarshal(\"[1,\")", "eval_builtin_error", "json.unmarshal: unexpected EOF")]
    [DataRow("json.unmarshal(\"x\")", "eval_builtin_error", "json.unmarshal: invalid character 'x' looking for beginning of value")]
    [DataRow("json.unmarshal(\" \")", "eval_builtin_error", "json.unmarshal: EOF")]
    [DataRow("json.unmarshal(\"{\\\"a\\\" 1}\")", "eval_builtin_error", "json.unmarshal: invalid character '1' after object key")]
    [DataRow("json.unmarshal(\"{\\\"a\\\":1,}\")", "eval_builtin_error", "json.unmarshal: invalid character '}' looking for beginning of object key string")]
    [DataRow("json.unmarshal(\"[1 2]\")", "eval_builtin_error", "json.unmarshal: invalid character '2' after array element")]
    [DataRow("json.unmarshal(\"trux\")", "eval_builtin_error", "json.unmarshal: invalid character 'x' in literal true (expecting 'e')")]
    [DataRow("json.unmarshal(\"1.e\")", "eval_builtin_error", "json.unmarshal: invalid character 'e' after decimal point in numeric literal")]
    [DataRow("json.unmarshal(\"01\")", "eval_builtin_error", "json.unmarshal: error: invalid character '1' after top-level value")]
    [DataRow("json.unmarshal(\"[1]]\")", "eval_builtin_error", "json.unmarshal: invalid character ']' looking for beginning of value")]
    [DataRow("json.unmarshal(\"\\\"\\\\x\\\"\")", "eval_builtin_error", "json.unmarshal: invalid character 'x' in string escape code")]
    [DataRow("json.unmarshal(\"\\\"\\\\u12g4\\\"\")", "eval_builtin_error", "json.unmarshal: invalid character 'g' in \\u hexadecimal character escape")]
    [DataRow("json.unmarshal(\"\\\"a\\tb\\\"\")", "eval_builtin_error", "json.unmarshal: invalid character '\\t' in string literal")]
    [DataRow("json.unmarshal(\"\u00e9\")", "eval_builtin_error", "json.unmarshal: invalid character '\u00c3' looking for beginning of value")]
    [DataRow("base64.decode(\"aGVsbG8\")", "eval_builtin_error", "base64.decode: illegal base64 data at input byte 4")]
    [DataRow("base64.decode(\"aGVsbA=\")", "eval_builtin_error", "base64.decode: illegal base64 data at input byte 7")]
    [DataRow("base64.decode(\"aGVsbG8=x\")", "eval_builtin_error", "base64.decode: illegal base64 data at input byte 8")]
    [DataRow("base64.decode(\"a===\")", "eval_builtin_error", "base64.decode: illegal base64 data at input byte 1")]
    [DataRow("internal.template_string([[input.n]])", "eval_internal_error", "illegal argument type: array")]
    [DataRow("internal.template_string([{input.n, 2}])", "eval_conflict_error", "template-strings must not produce multiple outputs")]
    public void Errors_UseOpaCodesAndMessages(string query, string code, string? message)
    {
        // Operands come from input so the static type checker cannot reject the query first.
        var input = RegoJson.Parse("""{"n":1,"s":"a","z":null}""");
        var act = () => Evaluate($"x := {query}", new EvalOptions { StrictBuiltinErrors = true }, input);

        var error = act.Should().Throw<RegoEvalException>().Which;
        error.Code.Should().Be(code);
        if (message is not null)
        {
            error.Message.Should().Be(message);
        }
    }

    [TestMethod]
    public void Errors_AreUndefinedWhenNotStrict() => Evaluate("x := 1 / 0").IsUndefined.Should().BeTrue();

    [TestMethod]
    [DataRow("[count(\"h\u00e9\u4e16\"), count({\"a\": 1}), count({1, 2}), count([])]", "[3,1,2,0]")]
    [DataRow("[sum([1, 2.5]), sum(set()), product({2, 3}), product([])]", "[3.5,0,6,1]")]
    [DataRow("[max([1, \"a\", null]), min({3, 1})]", "[\"a\",1]")]
    [DataRow("sort([{1}, {\"a\": 1}, 2, \"x\", null])", "[null,2,\"x\",{\"a\":1},[1]]")]
    [DataRow("[{1, 2} & {2, 3}, {1} | {2}, intersection({{1, 2}, {2, 3}}), union({{1}, {2}}), intersection(set())]",
             "[[2],[1,2],[2],[1,2],[]]")]
    public void Aggregates_AndSets(string query, string expected) => Json(query).Should().Be(RegoJson.ToJsonString(RegoJson.Parse(expected)));

    [TestMethod]
    [DataRow("[array.concat([1], [2, 3]), array.concat([], []), array.slice([1, 2, 3, 4], 1, 3), array.slice([1, 2, 3], -5, 2), array.slice([1, 2, 3], 2, 1), array.slice([1, 2, 3], 1, 99)]",
             "[[1,2,3],[],[2,3],[1,2],[],[2,3]]")]
    [DataRow("[object.get({\"a\": {\"b\": [10, 20]}}, [\"a\", \"b\", 1], 0), object.get({\"a\": 1}, \"z\", \"d\"), object.get({\"a\": 1}, [], 0), object.get({\"a\": {1}}, [\"a\", 1], 0), object.get({\"a\": [1]}, [\"a\", 5], \"d\"), object.get({\"a\": \"s\"}, [\"a\", 0], \"d\"), object.get({[\"a\"]: 1}, [\"a\"], 0)]",
             "[20,\"d\",{\"a\":1},1,\"d\",\"d\",0]")]
    [DataRow("[object.keys({\"a\": 1, 2: 3}), object.keys({})]", "[[2,\"a\"],[]]")]
    [DataRow("[object.remove({\"a\": 1, \"b\": 2, \"c\": 3}, [\"a\"]), object.remove({\"a\": 1, \"b\": 2}, {\"b\"}), object.remove({\"a\": 1, \"b\": 2}, {\"a\": 0}), object.remove({1: 1, \"1\": 2}, [1])]",
             "[{\"b\":2,\"c\":3},{\"a\":1},{\"b\":2},{\"1\":2}]")]
    [DataRow("[object.filter({\"a\": 1, \"b\": 2}, [\"a\", \"z\"]), object.filter({\"a\": {\"x\": 1}}, {\"a\"}), object.filter({\"a\": 1}, {})]",
             "[{\"a\":1},{\"a\":{\"x\":1}},{}]")]
    [DataRow("object.union({\"a\": {\"x\": 1, \"y\": 2}, \"b\": 1}, {\"a\": {\"y\": 3}, \"b\": {\"z\": 1}, \"c\": 2})",
             "{\"a\":{\"x\":1,\"y\":3},\"b\":{\"z\":1},\"c\":2}")]
    public void ArraysAndObjects(string query, string expected) => Json(query).Should().Be(RegoJson.ToJsonString(RegoJson.Parse(expected)));

    [TestMethod]
    public void ArraySlice_StartPastEnd_IgnoresStop()
    {
        // OPA returns [] before reading the stop operand, so a wrongly typed stop is not an error.
        var set = Evaluate("x := array.slice([1, 2], 2, input.s)", new EvalOptions { StrictBuiltinErrors = true }, RegoJson.Parse("""{"s":"a"}"""));
        set.Results.Single().Bindings["x"].Should().Be(RegoArray.Empty);
    }

    [TestMethod]
    [DataRow("json.unmarshal(\"12345678901234567890\") + 1", "12345678901234567891")]
    [DataRow("json.unmarshal(\"[{\\\"foo\\\":[1,2,3]}, 1e400]\")", "[{\"foo\":[1,2,3]},1e400]")]
    [DataRow("[json.unmarshal(\"\\\"\\\\ud800\\\"\"), json.unmarshal(\"\\\"\\\\ud83d\\\\ude00\\\\u00e9\\\"\"), json.unmarshal(\"1 null\"), json.unmarshal(\"{\\\"a\\\":1,\\\"a\\\":2}\")]",
             "[\"\uFFFD\",\"\U0001F600\u00e9\",1,{\"a\":2}]")]
    [DataRow("[base64.encode(\"subjects?_d\"), base64.encode(\"\u65e5\u672c\"), base64.encode(\"\"), base64.decode(\"aGVs\\nbG8=\"), base64.decode(\"aGVsbA==\"), base64.decode(\"5pel5pys\")]",
             "[\"c3ViamVjdHM/X2Q=\",\"5pel5pys\",\"\",\"hello\",\"hell\",\"\u65e5\u672c\"]")]
    public void Encoding(string query, string expected) => Json(query).Should().Be(RegoJson.ToJsonString(RegoJson.Parse(expected)));

    // term.go NumberChecked limits, with each verdict taken from Go's big.Float SetString + MantExp: 2^100000 is
    // 9.99002093014384507944...e30102 and 2^-100001 is 5.00499451899347...e-30104, after rounding to 64 bits.
    [TestMethod]
    [DataRow("9.990020930143845079e30102", true)]
    [DataRow("0.0000999002093014384507800000e30107", true)]
    [DataRow("9.990020930143845080e30102", false)]
    [DataRow("9.99002093014384507944e30102", false)]
    [DataRow("9.999e30102", false)]
    [DataRow("-9.999e30102", false)]
    [DataRow("999002093014384507800000e30080", false)]
    [DataRow("5.0050e-30104", true)]
    [DataRow("5.0049e-30104", false)]
    [DataRow("5.00495e-30104", false)]
    [DataRow("1e25000", true)]
    [DataRow("0e99999999", true)]
    [DataRow("1e700000000", false)]
    [DataRow("1e-700000000", true)]
    public void JsonUnmarshal_ExponentFormsBeyondTheBinaryExponentLimit_AreRejected(string number, bool accepted)
    {
        var act = () => Evaluate("x := json.unmarshal(input.s)", new EvalOptions { StrictBuiltinErrors = true }, RegoJson.Parse($"{{\"s\":\"{number}\"}}"));

        if (accepted)
        {
            act().Results.Single().Bindings["x"].Should().Be(RegoNumber.Parse(number));
        }
        else
        {
            act.Should().Throw<RegoEvalException>().Which.Message.Should().Be("json.unmarshal: invalid number: number too big");
        }
    }

    [TestMethod]
    [DataRow("1e99999999999999999999")]
    [DataRow("1e99999999999999")]
    public void JsonUnmarshal_UnparsableExponent_IsAnInvalidFloat(string number)
    {
        var act = () => Evaluate("x := json.unmarshal(input.s)", new EvalOptions { StrictBuiltinErrors = true }, RegoJson.Parse($"{{\"s\":\"{number}\"}}"));

        act.Should().Throw<RegoEvalException>().Which.Message.Should().Be("json.unmarshal: invalid number: invalid float");
    }

    // Upstream checks only exponent forms, so a plain literal far beyond 2^100000 is accepted (term.go NumberChecked).
    [TestMethod]
    public void JsonUnmarshal_PlainLiteralBeyondTheLimit_IsAccepted()
    {
        var plain = "1" + new string('0', 30200);
        var input = RegoJson.Parse($"{{\"s\":\"{plain}\"}}");

        Evaluate("x := json.unmarshal(input.s)", null, input).Results.Single().Bindings["x"].Should().Be(RegoNumber.Parse(plain));
    }

    // Expected outputs are what Go 1.24's json.Marshal prints for OPA's ast.JSON of the same value.
    [TestMethod]
    [DataRow("[{\"foo\": {1, 2, 3}}]", """[{"foo":[1,2,3]}]""")]
    [DataRow("[1234500000 + 67890, 1e6 * 2, 1e109 / 1e100]", "[1234567890,2000000,1000000000]")]
    [DataRow("{\"<a&b>\": [\"\\u2028\\u0001\\t\\\"\\\\\", \"\U0001F600\u00e9\"], 1: 12345678901234567890, \"z\": null, \"y\": false}",
             "{\"1\":12345678901234567890,\"\\u003ca\\u0026b\\u003e\":[\"\\u2028\\u0001\\t\\\"\\\\\",\"\U0001F600\u00e9\"],\"y\":false,\"z\":null}")]
    public void JsonMarshal_MatchesGo(string operand, string expected) =>
        Evaluate($"x := json.marshal({operand})").Results.Single().Bindings["x"].Should().Be(new RegoString(expected));

    [TestMethod]
    [DataRow("$\"{42}, {13.37}, {true}, {\"foo\"}, {null}, {[1, \"a\"]}, {set()}, {{\"a\": \"b\"}}, {input.missing}\"",
             "42, 13.37, true, foo, null, [1, \"a\"], set(), {\"a\": \"b\"}, <undefined>")]
    [DataRow("$\"\\{1} {$\"{\"in\"}\"}\"", "{1} in")]
    [DataRow("internal.template_string([\"a\", 1, {2}, {\"s\"}, set()])", "a12s<undefined>")]
    public void TemplateString(string query, string expected) =>
        Evaluate($"x := {query}").Results.Single().Bindings["x"].Should().Be(new RegoString(expected));

    [TestMethod]
    public void MaxOfEmpty_IsUndefined() => Evaluate("x := max([])").IsUndefined.Should().BeTrue();

    [TestMethod]
    public void SupportedProfile_HasEverySkeletonBuiltin()
    {
        // architecture.md 2.3.1 "Skeleton builtin set registered by OpaNet.Runtime", enumerated here independently.
        string[] skeleton =
        [
            "assign", "eq", "equal", "neq", "lt", "lte", "gt", "gte", "internal.member_2", "internal.member_3",
            "plus", "minus", "mul", "div", "rem", "abs", "round", "ceil", "floor", "numbers.range", "to_number", "format_int",
            "count", "sum", "product", "max", "min", "sort",
            "and", "or", "intersection", "union",
            "concat", "contains", "startswith", "endswith", "lower", "upper", "split", "trim_space", "replace", "indexof", "substring", "sprintf",
            "is_string", "is_number", "is_boolean", "is_array", "is_set", "is_object", "is_null", "type_name",
            "array.concat", "array.slice", "object.get", "object.keys", "object.remove", "object.union", "object.filter",
            "json.marshal", "json.unmarshal", "base64.encode", "base64.decode",
            "walk", "print", "internal.print", "trace", "internal.template_string",
        ];
        var registry = DefaultBuiltins.Registry;
        var supported = Capabilities.CreateSupported(registry.Names);

        skeleton.Should().HaveCount(68).And.OnlyHaveUniqueItems();
        skeleton.Where(name => !registry.Contains(name)).Should().BeEmpty();
        skeleton.Where(name => !supported.ContainsBuiltin(name)).Should().BeEmpty();
        registry.Invoking(r => r.ValidateAgainst(supported)).Should().NotThrow();
        supported.ContainsBuiltin("crypto.sha256").Should().BeFalse();
        registry.Names.Should().OnlyContain(name => Capabilities.Opa_1_23_0.ContainsBuiltin(name));
    }

    [TestMethod]
    [DataRow("[x | walk({\"a\": [1, {2}]}, x)]",
             "[[[],{\"a\":[1,[2]]}],[[\"a\"],[1,[2]]],[[\"a\",0],1],[[\"a\",1],[2]],[[\"a\",1,2],2]]")]
    [DataRow("[p | walk({\"b\": 1, \"a\": {\"c\": 2}}, [p, _])]", "[[],[\"a\"],[\"a\",\"c\"],[\"b\"]]")]
    [DataRow("{v | walk({\"a\": {\"b\": 1}, \"c\": {\"b\": 2}}, [[_, \"b\"], v])}", "[1,2]")]
    [DataRow("[v | walk({\"a\": {\"b\": 1}}, [[\"a\", \"b\"], v])]", "[1]")]
    [DataRow("[x | walk(\"s\", x)]", "[[[],\"s\"]]")]
    public void Walk_EnumeratesPathsAndValues(string query, string expected) => Json(query).Should().Be(RegoJson.ToJsonString(RegoJson.Parse(expected)));

    [TestMethod]
    public void Walk_AsAFunctionReplacement_EnumeratesEveryResult()
    {
        // OPA evalCall resolves the `with` replacement first, then evaluates it as the relation it is.
        const string Policy = """
            package x

            f(_) := 1

            p := [r | f({"a": 1}, r) with f as walk]

            q := [r | r := count({"a": 1}) with count as walk]
            """;

        var set = Evaluate("x := [data.x.p, data.x.q]", policy: Policy);

        RegoJson.ToJsonString(set.Results.Single().Bindings["x"])
            .Should().Be("""[[[[],{"a":1}],[["a"],1]],[[[],{"a":1}],[["a"],1]]]""");
    }

    [TestMethod]
    public void Print_WritesToTheInjectedSink()
    {
        var sink = new CapturingSink();
        var services = Services with { PrintSink = sink };

        var set = Evaluate("xs := [1, 2]; print(\"a\", 1.5, input.missing, {1, 2}, null); y := xs[_]; print(y); x := 1", services: services, printStatements: true);

        set.IsUndefined.Should().BeFalse();
        sink.Lines.Should().Equal("a 1.5 <undefined> {1, 2} null", "1", "2");
    }

    [TestMethod]
    public void Print_WithoutASink_IsDefinedAndSilent()
    {
        Evaluate("print(\"a\"); x := 1", printStatements: true).Results.Single().Bindings["x"].Should().Be(RegoNumber.FromInt64(1));
        Evaluate("print(\"a\"); x := 1").Results.Single().Bindings["x"].Should().Be(RegoNumber.FromInt64(1));
    }

    [TestMethod]
    public void PrintBuiltins_InvokedDirectly_FormatOperands()
    {
        var sink = new CapturingSink();
        var context = new BuiltinContext(Services with { PrintSink = sink });
        DefaultBuiltins.Registry.TryGet("print", out var print).Should().BeTrue();
        DefaultBuiltins.Registry.TryGet("internal.print", out var internalPrint).Should().BeTrue();

        print!.Invoke(context, [new RegoString("a"), RegoNumber.FromInt64(2), new RegoSet([RegoNull.Instance])]).Should().Be(RegoBoolean.True);
        internalPrint!.Invoke(context, [new RegoArray([new RegoSet([new RegoString("x"), new RegoString("y")]), RegoSet.Empty])]);

        sink.Lines.Should().Equal("a 2 {null}", "x <undefined>", "y <undefined>");
    }

    [TestMethod]
    public void Trace_RecordsNoteEvents()
    {
        var notes = Evaluate("x := trace(\"hello\"); trace(\"world\")", new EvalOptions { Trace = TraceLevel.Notes });
        notes.Results.Single().Bindings["x"].Should().Be(RegoBoolean.True);
        notes.Trace!.Select(e => (e.Op, e.Message)).Should().Equal((TraceOp.Note, "hello"), (TraceOp.Note, "world"));
        notes.Trace!.Should().OnlyContain(e => e.Location != null);

        var off = Evaluate("x := trace(\"hello\")");
        off.Results.Single().Bindings["x"].Should().Be(RegoBoolean.True);
        off.Trace.Should().BeNull();

        var capped = Evaluate("trace(\"a\"); trace(\"b\"); x := 1", new EvalOptions { Trace = TraceLevel.Notes, MaxTraceEvents = 1 });
        capped.Trace!.Select(e => e.Message).Should().Equal("a");
        capped.TraceTruncated.Should().BeTrue();
    }

    // Expectations go through the same serializer: it prints sets as arrays and 21+ digit numbers in exponent form.
    private static string Json(string query)
    {
        var set = Evaluate($"x := {query}");
        set.IsUndefined.Should().BeFalse(query);
        return RegoJson.ToJsonString(set.Results.Single().Bindings["x"]);
    }

    private static ResultSet Evaluate(string query, EvalOptions? options = null, RegoValue? input = null,
                                      BuiltinServices? services = null, bool printStatements = false, string? policy = null)
    {
        var modules = new Dictionary<string, Module>();
        if (policy is not null)
        {
            var (module, errors) = AstLowerer.Lower(Parser.ParseText(policy));
            errors.Should().BeEmpty();
            modules["x.rego"] = module!;
        }

        var compiled = CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0).WithPrintStatements(printStatements).Compile(modules);
        compiled.Errors.Should().BeEmpty();
        var (wrapper, diagnostics) = AstLowerer.Lower(Parser.ParseText($"package __q\n\n__r if {{ {query} }}\n"));
        diagnostics.Should().BeEmpty();
        var compiledQuery = new QueryCompiler(compiled).Compile(wrapper!.Rules.Single().Body);
        compiledQuery.Errors.Should().BeEmpty();
        return new Evaluator(compiled, DefaultBuiltins.Registry, new InMemoryStore(), services ?? Services).Evaluate(compiledQuery, input, options);
    }

    private sealed class CapturingSink : IPrintSink
    {
        public List<string> Lines { get; } = [];

        public void Print(Location? location, string message) => this.Lines.Add(message);
    }
}
