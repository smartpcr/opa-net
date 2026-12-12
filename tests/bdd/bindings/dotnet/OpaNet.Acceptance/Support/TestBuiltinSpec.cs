// -----------------------------------------------------------------------
// <copyright file="TestBuiltinSpec.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Support;

using System.Collections;
using System.Text.RegularExpressions;
using Bdd.Suite.Model;

/// <summary>
/// One test builtin of <c>engine.build</c> <c>customBuiltins</c> (D-17 (b)): <c>{ name, decl, behavior, returns,
/// message, sleepMs }</c>. The vocabulary is closed; any other key, behavior or <c>returns</c> form fails the step
/// naming it (HC-17).
/// </summary>
/// <param name="Name">The builtin name, such as <c>test.block</c>.</param>
/// <param name="DeclJson">The declaration in the long (<c>capabilities.json</c>) form, as JSON.</param>
/// <param name="ResultType">The <c>type</c> of the declared result, such as <c>boolean</c>; its zero value is returned when <paramref name="ReturnsJson"/> is absent.</param>
/// <param name="Behavior">One of <see cref="Return"/>, <see cref="Throw"/>, <see cref="Block"/>, <see cref="Sleep"/>.</param>
/// <param name="ReturnsJson">The <c>returns</c> JSON literal, or <see langword="null"/> for the zero value of <paramref name="ResultType"/>.</param>
/// <param name="Message">The builtin error message of <see cref="Throw"/>.</param>
/// <param name="SleepMs">How long <see cref="Sleep"/> waits on the evaluation's cancellation token.</param>
public sealed partial record TestBuiltinSpec(string Name, string DeclJson, string ResultType, string Behavior, string? ReturnsJson, string Message, int SleepMs)
{
    /// <summary>Returns <c>returns</c>, or the zero value of the result type.</summary>
    public const string Return = "return";

    /// <summary>Raises a builtin error carrying <c>message</c>.</summary>
    public const string Throw = "throw";

    /// <summary>Signals entry, then waits only on <c>BuiltinContext.CancellationToken</c>.</summary>
    public const string Block = "block";

    /// <summary>Waits <c>sleepMs</c> on the cancellation token's wait handle, then returns as <see cref="Return"/> does.</summary>
    public const string Sleep = "sleepMs";

    private static readonly string[] Keys = ["name", "decl", "behavior", "returns", "message", "sleepMs"];
    private static readonly string[] Behaviors = [Return, Throw, Block, Sleep];
    private static readonly string[] TypeNames = ["null", "boolean", "number", "string", "any", "array", "set", "object"];

    /// <summary>Reads the list parameter <paramref name="parameter"/> of <paramref name="step"/>.</summary>
    /// <param name="step">The step.</param>
    /// <param name="parameter">The parameter, <c>customBuiltins</c>.</param>
    /// <returns>The specs in step order, or an empty list when the step omits the parameter.</returns>
    /// <exception cref="Bdd.Suite.Actions.ActionException">A spec uses a key, form or behavior outside the vocabulary.</exception>
    public static IReadOnlyList<TestBuiltinSpec> Read(StepReader step, string parameter)
    {
        ArgumentNullException.ThrowIfNull(step);
        return Read(step, parameter, step.List(parameter));
    }

    /// <summary>Reads <paramref name="list"/>, the value at <paramref name="parameter"/>, such as <c>services.customBuiltins</c> of <c>host.start</c>.</summary>
    /// <param name="step">The step, for its failures.</param>
    /// <param name="parameter">Names the list in messages.</param>
    /// <param name="list">The list, or <see langword="null"/> when absent.</param>
    /// <returns>The specs in list order, or an empty list when <paramref name="list"/> is <see langword="null"/>.</returns>
    /// <exception cref="Bdd.Suite.Actions.ActionException">A spec uses a key, form or behavior outside the vocabulary.</exception>
    public static IReadOnlyList<TestBuiltinSpec> Read(StepReader step, string parameter, IReadOnlyList<object?>? list)
    {
        ArgumentNullException.ThrowIfNull(step);
        if (list is null)
        {
            return [];
        }

        var specs = new List<TestBuiltinSpec>();
        for (var i = 0; i < list.Count; i++)
        {
            var spec = ReadOne(step, $"{parameter}[{i}]", list[i]);
            if (specs.Any(s => s.Name == spec.Name))
            {
                throw step.Fail($"parameter '{parameter}[{i}].name': '{spec.Name}' is registered twice");
            }

            specs.Add(spec);
        }

        return specs;
    }

    private static TestBuiltinSpec ReadOne(StepReader step, string where, object? raw)
    {
        var map = raw as OrderedMap ?? throw step.Fail($"parameter '{where}' must be a map {{ name, decl, behavior }}");
        if (map.Keys.FirstOrDefault(k => !Keys.Contains(k, StringComparer.Ordinal)) is { } unknown)
        {
            throw NotImplemented(step, $"{where}.{unknown}", $"a test builtin takes {string.Join(", ", Keys)}");
        }

        var name = map.Value("name") as string;
        if (string.IsNullOrEmpty(name))
        {
            throw step.Fail($"parameter '{where}.name' must be a non-empty string");
        }

        var behavior = map.Value("behavior") switch
        {
            string b when Behaviors.Contains(b, StringComparer.Ordinal) => b,
            null => throw step.Fail($"parameter '{where}.behavior' is required; expected one of {string.Join(", ", Behaviors)}"),
            var other => throw NotImplemented(step, $"{where}.behavior", $"'{other}' is not one of {string.Join(", ", Behaviors)}"),
        };

        var (decl, resultType) = ReadDecl(step, $"{where}.decl", map.Value("decl"));

        string? returns = null;
        if (map.Has("returns"))
        {
            if (behavior is not (Return or Sleep))
            {
                throw step.Fail($"parameter '{where}.returns' applies to behavior {Return} or {Sleep}, not {behavior}");
            }

            var value = map.Value("returns");
            if (value is string text && ExpressionForm().IsMatch(text))
            {
                throw NotImplemented(step, $"{where}.returns", $"'{text}' is an expression over the arguments; only a JSON literal is supported");
            }

            // A literal of another kind is a form the binding does not implement, such as a map meaning "look up the
            // argument" under a string result (PLG-015); returning it whole would be wrong, so it is refused (HC-17).
            var kind = LiteralKind(value);
            if (resultType == "set")
            {
                throw NotImplemented(step, $"{where}.returns", "a JSON literal has no set form; omit returns for the empty set");
            }

            if (resultType != "any" && kind != resultType)
            {
                throw NotImplemented(step, $"{where}.returns", $"a {kind} literal does not match the declared result type {resultType}");
            }

            returns = JsonText.Write(value, $"{step.Action}.{where}.returns");
        }

        var message = $"test builtin {name} failed";
        if (map.Has("message"))
        {
            if (behavior != Throw)
            {
                throw step.Fail($"parameter '{where}.message' applies to behavior {Throw}, not {behavior}");
            }

            message = map.Value("message") as string ?? throw step.Fail($"parameter '{where}.message' must be a string");
        }

        var sleepMs = 0;
        if (map.Has("sleepMs") || behavior == Sleep)
        {
            if (behavior != Sleep)
            {
                throw step.Fail($"parameter '{where}.sleepMs' applies to behavior {Sleep}, not {behavior}");
            }

            sleepMs = map.Value("sleepMs") switch
            {
                long ms and >= 0 and <= int.MaxValue => (int)ms,
                int ms and >= 0 => ms,
                null => throw step.Fail($"parameter '{where}.sleepMs' is required by behavior {Sleep}"),
                var other => throw step.Fail($"parameter '{where}.sleepMs' is '{other}'; expected a non-negative integer of milliseconds"),
            };
        }

        return new TestBuiltinSpec(name, decl, resultType, behavior, returns, message, sleepMs);
    }

    // The short form { args: [number], result: number } or the long form { type: function, args: [{ type }], result: { type } }.
    private static (string Json, string ResultType) ReadDecl(StepReader step, string where, object? raw)
    {
        var decl = raw as OrderedMap ?? throw step.Fail($"parameter '{where}' must be a map {{ args, result }} or {{ type: function, args, result }}");
        var longForm = decl.Has("type");
        string[] allowed = longForm ? ["type", "args", "result"] : ["args", "result"];
        if (decl.Keys.FirstOrDefault(k => !allowed.Contains(k, StringComparer.Ordinal)) is { } unknown)
        {
            throw NotImplemented(step, $"{where}.{unknown}", $"a decl takes {string.Join(", ", allowed)}");
        }

        if (longForm && decl.Value("type") as string != "function")
        {
            throw step.Fail($"parameter '{where}.type' is '{decl.Value("type")}'; expected function");
        }

        var args = decl.Value("args") switch
        {
            null => [],
            IList list => list.Cast<object?>().ToList(),
            var other => throw step.Fail($"parameter '{where}.args' is {other.GetType().Name}; expected a list"),
        };
        if (!decl.Has("result"))
        {
            throw step.Fail($"parameter '{where}.result' is required");
        }

        var result = decl.Value("result");
        var json = new OrderedMap();
        json.Set("type", "function");
        json.Set("args", args.Select((a, i) => longForm ? LongType(step, $"{where}.args[{i}]", a) : ShortType(step, $"{where}.args[{i}]", a)).ToList());
        var resultType = longForm ? LongType(step, $"{where}.result", result) : ShortType(step, $"{where}.result", result);
        json.Set("result", resultType);
        return (JsonText.Write(json, $"{step.Action}.{where}"), (string)((OrderedMap)resultType!).Value("type")!);
    }

    // The long form, checked recursively against the keys the capabilities.json reader knows for each kind: the
    // product reader ignores any other key, so the binding refuses it (HC-17).
    private static OrderedMap LongType(StepReader step, string where, object? raw)
    {
        if (raw is not OrderedMap node || node.Value("type") is not string kind || !TypeNames.Contains(kind, StringComparer.Ordinal))
        {
            throw step.Fail($"parameter '{where}' must be a type map {{ type: {string.Join("|", TypeNames)} }}");
        }

        string[] allowed = kind switch
        {
            "any" or "set" => ["type", "of"],
            "array" or "object" => ["type", "static", "dynamic"],
            _ => ["type"],
        };
        RefuseUnknown(step, where, node, allowed, $"a {kind} type takes {string.Join(", ", allowed)}");

        switch (kind)
        {
            case "any":
                LongTypes(step, $"{where}.of", node.Value("of"));
                break;
            case "set":
                LongTypeOrNull(step, $"{where}.of", node.Value("of"));
                break;
            case "array":
                LongTypes(step, $"{where}.static", node.Value("static"));
                LongTypeOrNull(step, $"{where}.dynamic", node.Value("dynamic"));
                break;
            case "object":
                var statics = ListOf(step, $"{where}.static", node.Value("static"));
                for (var i = 0; i < statics.Count; i++)
                {
                    var path = $"{where}.static[{i}]";
                    var property = Property(step, path, statics[i]);
                    if (property.Value("key") is not string)
                    {
                        throw step.Fail($"parameter '{path}.key' must be a string");
                    }

                    LongType(step, $"{path}.value", property.Value("value"));
                }

                if (node.Value("dynamic") is { } dynamic)
                {
                    var property = Property(step, $"{where}.dynamic", dynamic);
                    LongType(step, $"{where}.dynamic.key", property.Value("key"));
                    LongType(step, $"{where}.dynamic.value", property.Value("value"));
                }

                break;
        }

        return node;
    }

    private static void LongTypeOrNull(StepReader step, string where, object? raw)
    {
        if (raw is not null)
        {
            LongType(step, where, raw);
        }
    }

    private static void LongTypes(StepReader step, string where, object? raw)
    {
        var list = ListOf(step, where, raw);
        for (var i = 0; i < list.Count; i++)
        {
            LongType(step, $"{where}[{i}]", list[i]);
        }
    }

    private static List<object?> ListOf(StepReader step, string where, object? raw) => raw switch
    {
        null => [],
        IList list => list.Cast<object?>().ToList(),
        var other => throw step.Fail($"parameter '{where}' is {other.GetType().Name}; expected a list"),
    };

    private static OrderedMap Property(StepReader step, string where, object? raw)
    {
        var property = raw as OrderedMap ?? throw step.Fail($"parameter '{where}' must be a map {{ key, value }}");
        RefuseUnknown(step, where, property, ["key", "value"], "an object property takes key, value");
        return property;
    }

    private static void RefuseUnknown(StepReader step, string where, OrderedMap map, string[] allowed, string why)
    {
        if (map.Keys.FirstOrDefault(k => !allowed.Contains(k, StringComparer.Ordinal)) is { } unknown)
        {
            throw NotImplemented(step, $"{where}.{unknown}", why);
        }
    }

    // A short-form name; array, set and object hold any (the capabilities.json dynamic forms).
    private static object? ShortType(StepReader step, string where, object? raw)
    {
        static OrderedMap Of(string kind, string? key = null, object? value = null)
        {
            var map = new OrderedMap();
            map.Set("type", kind);
            if (key is not null)
            {
                map.Set(key, value);
            }

            return map;
        }

        var property = new OrderedMap();
        property.Set("key", Of("any"));
        property.Set("value", Of("any"));
        return raw switch
        {
            "null" or "boolean" or "number" or "string" or "any" => Of((string)raw),
            "array" => Of("array", "dynamic", Of("any")),
            "set" => Of("set", "of", Of("any")),
            "object" => Of("object", "dynamic", property),
            _ => throw step.Fail($"parameter '{where}' is {(raw is null ? "a YAML null (write 'null' for the null type)" : $"'{raw}'")}; expected one of {string.Join(", ", TypeNames)}"),
        };
    }

    private static string LiteralKind(object? value) => value switch
    {
        null => "null",
        string => "string",
        bool => "boolean",
        long or int or short or byte or sbyte or ushort or uint or ulong or double or float or decimal => "number",
        OrderedMap => "object",
        IList => "array",
        var other => other.GetType().Name,
    };

    private static Bdd.Suite.Actions.ActionException NotImplemented(StepReader step, string parameter, string why) =>
        step.Fail($"parameter '{parameter}' is not implemented in the C# binding (D-17 (b)): {why}");

    // returns: argument, returns: args[0], returns: 2 * x (or x+1): forms that compute from the call, which only a
    // product stage implements (HC-17). Only these closed forms match, so a literal such as 'a - b' or '10 / 20' is
    // still returned as written.
    [GeneratedRegex(
        @"^\s*(?:argument|args?\s*\[[^\]]*\]|\d+(?:\.\d+)?\s*[-+*/%]\s*[A-Za-z_]\w*|[A-Za-z_]\w*\s*[-+*/%]\s*\d+(?:\.\d+)?)\s*$",
        RegexOptions.CultureInvariant)]
    private static partial Regex ExpressionForm();
}
