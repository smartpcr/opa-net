// -----------------------------------------------------------------------
// <copyright file="RegoProgramGenerator.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Fuzz;

using System.Globalization;
using System.Text;

/// <summary>
/// Seeded generator of small Rego modules in package <see cref="Package"/> (rules <c>r0</c>..<c>rN</c>) and of JSON
/// input documents. Most modules compile; a share carry undefined references, recursion, unsafe variables and type
/// errors so the compiler's error paths are fuzzed too (FUZ-002). Public: the differential target (Stage 6.5) reuses it.
/// </summary>
public static class RegoProgramGenerator
{
    /// <summary>The package every generated module declares.</summary>
    public const string Package = "fuzz";

    private static readonly string[] Fields = ["a", "b", "name", "items", "user", "n"];

    /// <summary>Generates one module; the same <paramref name="random"/> state gives the same text.</summary>
    public static string Generate(Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var rules = random.Next(1, 7);
        var text = new StringBuilder($"package {Package}\n\n");
        for (var k = 0; k < rules; k++)
        {
            text.Append(Rule(random, k, rules)).Append('\n');
        }

        return text.ToString();
    }

    /// <summary>Generates a JSON input document, mostly an object over the fields the modules read.</summary>
    public static string GenerateInput(Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var fields = Fields.Where(_ => random.Next(3) > 0).Select(f => $"\"{f}\": {Json(random, 2)}");
        return random.Next(10) == 0 ? Json(random, 3) : "{" + string.Join(", ", fields) + "}";
    }

    private static string Rule(Random random, int k, int rules)
    {
        var name = $"r{k}";
        return random.Next(7) switch
        {
            0 => $"{name} := {Term(random, rules, 2)}\n",
            1 => $"default {name} := false\n\n{name} if {{\n{Body(random, k, rules)}}}\n",
            2 => $"{name} contains x if {{\n\tsome x in {Collection(random)}\n{Body(random, k, rules)}}}\n",
            3 => $"{name}(a) := a + 1 if {{\n\tis_number(a)\n{Body(random, k, rules)}}}\n",
            4 => $"{name}[key] := v if {{\n\tsome key, v in {{\"x\": 1, \"y\": {Scalar(random)}}}\n}}\n",
            _ => $"{name} if {{\n{Body(random, k, rules)}}}\n",
        };
    }

    private static string Body(Random random, int k, int rules)
    {
        var text = new StringBuilder();
        for (var i = random.Next(1, 4); i > 0; i--)
        {
            text.Append('\t').Append(Expr(random, k, rules)).Append('\n');
        }

        return text.ToString();
    }

    private static string Expr(Random random, int k, int rules) => random.Next(16) switch
    {
        0 => $"input.{Field(random)} == {Scalar(random)}",
        1 => $"count({Collection(random)}) > {random.Next(4)}",
        2 => $"v{k} := {Term(random, rules, 2)}",
        3 => $"startswith(sprintf(\"%v\", [input.{Field(random)}]), \"a\")",
        4 => $"some i, v in input.items\n\tv > i",
        5 => $"not r{random.Next(rules)}",
        6 => $"every x in {Collection(random)} {{ x != null }}",
        7 => $"input.n + {random.Next(10)} >= {random.Next(10)}",
        8 => $"{{\"a\": 1, \"b\": [input.{Field(random)}]}}[_]",
        9 => "w > 1", // unsafe variable: rego_unsafe_var_error
        10 => "undefined_fn(1)", // rego_type_error: undefined function
        11 => $"r{k}", // self reference: rego_recursion_error
        12 => "count(1) > 0", // rego_type_error
        13 => $"x{k} := [y | some y in {Collection(random)}; y != 0]",
        14 => $"data.{Package}.r{random.Next(rules)}",
        _ => "true",
    };

    private static string Term(Random random, int rules, int depth) => random.Next(depth <= 0 ? 4 : 9) switch
    {
        0 or 1 or 2 => Scalar(random),
        3 => $"input.{Field(random)}",
        4 => $"[{Join(random, rules, depth)}]",
        5 => $"{{{Join(random, rules, depth)}}}",
        6 => $"{{\"k\": {Term(random, rules, depth - 1)}}}",
        7 => $"data.{Package}.r{random.Next(rules)}",
        _ => $"object.get(input, \"{Field(random)}\", {Scalar(random)})",
    };

    private static string Join(Random random, int rules, int depth) =>
        string.Join(", ", Enumerable.Range(0, random.Next(1, 4)).Select(_ => Term(random, rules, depth - 1)));

    private static string Collection(Random random) => random.Next(3) switch
    {
        0 => "input.items",
        1 => $"[{Scalar(random)}, {Scalar(random)}]",
        _ => "{1, 2, 3}",
    };

    private static string Scalar(Random random) => random.Next(8) switch
    {
        0 => random.Next(-100, 100).ToString(CultureInfo.InvariantCulture),
        1 => (random.NextDouble() * 10).ToString("0.###", CultureInfo.InvariantCulture),
        2 => "\"a\\tb\"",
        3 => "\"\\u00e9\"",
        4 => "true",
        5 => "null",
        6 => "`raw`",
        _ => $"\"{Field(random)}\"",
    };

    private static string Field(Random random) => Fields[random.Next(Fields.Length)];

    private static string Json(Random random, int depth) => random.Next(depth <= 0 ? 5 : 8) switch
    {
        0 => random.Next(-1000, 1000).ToString(CultureInfo.InvariantCulture),
        1 => "\"abc\"",
        2 => "true",
        3 => "null",
        4 => "1.5e3",
        5 => "[" + string.Join(", ", Enumerable.Range(0, random.Next(4)).Select(_ => Json(random, depth - 1))) + "]",
        6 => "{\"admin\": " + Json(random, depth - 1) + "}",
        _ => "\"\\u00e9\\n\"",
    };
}
