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
    [DataRow("1e30 + 1", "1.000000000000000000000000000001e+30")]
    [DataRow("9223372036854775807 * 10", "92233720368547758070")]
    [DataRow("[1 / 4, 6 / 3, 7 % 3, -7 % 3, 4.0 % 3]", "[0.25,2,1,-1,1]")]
    [DataRow("[abs(-2.5), round(2.5), round(-2.5), ceil(1.2), floor(-1.2), ceil(1e30 + 0.5)]",
             "[2.5,3,-3,2,-2,1.000000000000000000000000000001e+30]")]
    [DataRow("[numbers.range(1, 3), numbers.range(2, 0)]", "[[1,2,3],[2,1,0]]")]
    [DataRow("[to_number(null), to_number(true), to_number(\"-42.0\"), to_number(\"1e2\"), to_number(\".5\")]", "[0,1,-42,100,0.5]")]
    [DataRow("[format_int(255, 16), format_int(-10.9, 2), format_int(8, 8), format_int(12345678901234567890, 10)]",
             "[\"ff\",\"-1010\",\"10\",\"12345678901234567890\"]")]
    [DataRow("{1, 2, 3} - {2}", "[1,3]")]
    [DataRow("[-9223372036854775808 / -1, -9223372036854775808 / 2]", "[9223372036854775808,-4611686018427387904]")]
    public void Numbers(string query, string expected) => Json(query).Should().Be(RegoJson.ToJsonString(RegoJson.Parse(expected)));

    [TestMethod]
    [DataRow("[concat(\", \", [\"a\", \"b\"]), concat(\"\", {\"b\", \"a\"}), concat(\"-\", [])]", "[\"a, b\",\"ab\",\"\"]")]
    [DataRow("[contains(\"h\u00e9llo\", \"\u00e9l\"), startswith(\"\u65e5\u672c\", \"\u65e5\"), endswith(\"abc\", \"bc\"), contains(\"abc\", \"\")]",
             "[true,true,true,true]")]
    [DataRow("[lower(\"\u00c9A\"), upper(\"\u00e9a\"), trim_space(\"\\u00a0\\t x \\n\\u2003\")]", "[\"\u00e9a\",\"\u00c9A\",\"x\"]")]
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
    public void MaxOfEmpty_IsUndefined() => Evaluate("x := max([])").IsUndefined.Should().BeTrue();

    [TestMethod]
    public void SupportedProfile_MatchesRegistry()
    {
        var registry = DefaultBuiltins.Registry;
        var supported = Capabilities.CreateSupported(registry.Names);

        registry.Invoking(r => r.ValidateAgainst(supported)).Should().NotThrow();
        supported.ContainsBuiltin("numbers.range").Should().BeTrue();
        supported.ContainsBuiltin("internal.member_3").Should().BeTrue();
        supported.ContainsBuiltin("crypto.sha256").Should().BeFalse();
        registry.Names.Should().OnlyContain(name => Capabilities.Opa_1_23_0.ContainsBuiltin(name));
    }

    // Expectations go through the same serializer: it prints sets as arrays and 21+ digit numbers in exponent form.
    private static string Json(string query)
    {
        var set = Evaluate($"x := {query}");
        set.IsUndefined.Should().BeFalse(query);
        return RegoJson.ToJsonString(set.Results.Single().Bindings["x"]);
    }

    private static ResultSet Evaluate(string query, EvalOptions? options = null, RegoValue? input = null)
    {
        var compiled = CompilerPipeline.CreateDefault(Capabilities.Opa_1_23_0).Compile(new Dictionary<string, Module>());
        var (wrapper, diagnostics) = AstLowerer.Lower(Parser.ParseText($"package __q\n\n__r if {{ {query} }}\n"));
        diagnostics.Should().BeEmpty();
        var compiledQuery = new QueryCompiler(compiled).Compile(wrapper!.Rules.Single().Body);
        compiledQuery.Errors.Should().BeEmpty();
        return new Evaluator(compiled, DefaultBuiltins.Registry, new InMemoryStore(), Services).Evaluate(compiledQuery, input, options);
    }
}
