// -----------------------------------------------------------------------
// <copyright file="BlockEditPlanner.Payload.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.LanguageServer.Blocks;

using System.Text.Json;
using System.Text.RegularExpressions;
using OpaNet.Rego.Syntax;

/// <content>The payload schema of tech-spec 7.2: <c>OperandInput</c>, <c>NewCondition</c> and <c>NewRule</c>.</content>
public sealed partial class BlockEditPlanner
{
    private const int MaxDepth = 32;

    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "and", "or", "not", "if", "else", "some", "every", "in", "contains", "with", "as", "default", "package",
        "import", "true", "false", "null",
    };

    private sealed record OperandInput(OperandKind Kind, string? Text);

    private abstract record NewCondition
    {
        public bool Binds => this is NewAssign or NewIterate;
    }

    private sealed record NewCompare(string Op, OperandInput Left, OperandInput Right) : NewCondition;

    private sealed record NewCall(string Name, IReadOnlyList<OperandInput> Args) : NewCondition;

    private sealed record NewAssign(string Name, OperandInput Value) : NewCondition;

    private sealed record NewIterate(IterateForm Form, IReadOnlyList<string> Vars, OperandInput Domain, IReadOnlyList<NewCondition> Body) : NewCondition;

    private sealed record NewGroup(GroupKind Kind, bool ExplicitBody, IReadOnlyList<NewCondition> Children) : NewCondition;

    private sealed record NewRule(RuleKind Kind, string Name, IReadOnlyList<string> Args);

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex Identifier();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*$", RegexOptions.CultureInvariant)]
    private static partial Regex DottedName();

    private static bool IsName(string? name) =>
        name is not null && Identifier().IsMatch(name) && !Keywords.Contains(name) && !name.StartsWith("__slot_", StringComparison.Ordinal);

    /// <content>Reads and validates payload content (tech-spec 7.2.2, 7.2.3).</content>
    private sealed partial class Request
    {
        private NewCondition ReadCondition(JsonElement element, int depth = 0)
        {
            if (depth > MaxDepth)
            {
                throw Invalid("The condition is nested too deeply.");
            }

            if (element.ValueKind != JsonValueKind.Object)
            {
                throw Invalid("A NewCondition must be an object with a 'kind'.");
            }

            switch (String(element, "kind"))
            {
                case ConditionKinds.Compare:
                    var op = String(element, "op") ?? throw Invalid("A compare needs an 'op'.");
                    if (!CompareOperators.All.Contains(op))
                    {
                        throw Invalid($"'{op}' is not a comparison operator.");
                    }

                    return new NewCompare(op, this.ReadOperand(element, "left"), this.ReadOperand(element, "right"));
                case ConditionKinds.Call:
                    return this.ReadCall(element);
                case ConditionKinds.Assign:
                    var name = String(element, "name");
                    return IsName(name) ? new NewAssign(name!, this.ReadOperand(element, "value"))
                        : throw Invalid($"'{name}' is not a valid variable name.");
                case ConditionKinds.Iterate:
                    return this.ReadIterate(element, depth);
                case "group":
                    var kind = ReadGroupKind(String(element, "groupKind"));
                    var children = Property(element, "children") is { } list ? this.ReadConditions(list, depth) : [];
                    return new NewGroup(kind, Bool(element, "explicitBody") ?? false, children);
                case var other:
                    throw Invalid($"'{other}' is not a NewCondition kind.");
            }
        }

        private List<NewCondition> ReadConditions(JsonElement list, int depth) =>
            list.ValueKind == JsonValueKind.Array
                ? [.. list.EnumerateArray().Select(e => this.ReadCondition(e, depth + 1))]
                : throw Invalid("Nested conditions must be an array.");

        private NewCall ReadCall(JsonElement element)
        {
            var name = String(element, "name");
            if (name is null || !DottedName().IsMatch(name))
            {
                throw Invalid($"'{name}' is not a function name.");
            }

            var args = Property(element, "args") is { } list
                ? list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().Select(this.ReadOperandValue).ToList() : throw Invalid("'args' must be an array.")
                : [];
            var (arity, variadic) = this.Arity(name) ?? throw Invalid($"'{name}' is neither a builtin nor a function of this module.");
            if (args.Count > arity && !variadic)
            {
                throw Invalid($"'{name}' takes {arity} argument(s), not {args.Count}.");
            }

            while (args.Count < arity)
            {
                args.Add(new OperandInput(OperandKind.Empty, null));
            }

            return new NewCall(name, args);
        }

        // The declared arity: the module's own function rule shadows a builtin of the same name.
        private (int Arity, bool Variadic)? Arity(string name)
        {
            foreach (var rule in Features.SyntaxQueries.Rules(this.tree).Where(r => r.IsFunction && r.Name == name))
            {
                var list = rule.Head.ChildNodes().First(n => n.Kind == SyntaxKind.RuleArguments);
                return (list.ChildNodes().FirstOrDefault(n => n.Kind == SyntaxKind.TermList)?.ChildNodes().Count() ?? 0, false);
            }

            return this.owner.builtins is not null && this.owner.builtins.TryGet(name, out var builtin)
                ? (builtin.Decl.Args.Count, builtin.Decl.Variadic is not null)
                : null;
        }

        private NewIterate ReadIterate(JsonElement element, int depth)
        {
            var form = String(element, "form") switch
            {
                "some" => IterateForm.Some,
                "every" => IterateForm.Every,
                var other => throw Invalid($"'{other}' is not an iterate form ('some' or 'every')."),
            };
            var vars = Property(element, "vars") is { ValueKind: JsonValueKind.Array } array
                ? array.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.String ? v.GetString() : null).ToList()
                : [];
            if (vars.Count is < 1 or > 2 || vars.Any(v => v != "_" && !IsName(v)))
            {
                throw Invalid("An iterate needs one or two variable names in 'vars'.");
            }

            var body = Property(element, "body");
            if (form == IterateForm.Some && body is { ValueKind: not JsonValueKind.Null })
            {
                throw Invalid("A 'some ... in' declaration has no body.");
            }

            var conditions = body switch
            {
                null or { ValueKind: JsonValueKind.Null } => [],
                { ValueKind: JsonValueKind.Array } list => this.ReadConditions(list, depth),
                _ => throw Invalid("An 'every' body must be an array of conditions."),
            };
            return new NewIterate(form, [.. vars!], this.ReadOperand(element, "domain"), conditions);
        }

        private static GroupKind ReadGroupKind(string? kind) => kind switch
        {
            ConditionKinds.All => GroupKind.All,
            ConditionKinds.Any => GroupKind.Any,
            ConditionKinds.None => GroupKind.None,
            _ => throw Invalid($"'{kind}' is not a group kind ('all', 'any' or 'none')."),
        };

        // A missing operand is an empty slot (tech-spec 7.2.2).
        private OperandInput ReadOperand(JsonElement owner, string name) =>
            Property(owner, name) is { ValueKind: not JsonValueKind.Null } value ? this.ReadOperandValue(value) : new OperandInput(OperandKind.Empty, null);

        private OperandInput ReadOperandValue(JsonElement element)
        {
            var kind = String(element, "kind") switch
            {
                "ref" => OperandKind.Ref,
                "literal" => OperandKind.Literal,
                "call" => OperandKind.Call,
                "template" => OperandKind.Template,
                "empty" => OperandKind.Empty,
                var other => throw Invalid($"'{other}' is not an operand kind."),
            };
            if (kind == OperandKind.Empty)
            {
                return new OperandInput(kind, null);
            }

            var text = String(element, "text")?.Trim();
            if (string.IsNullOrEmpty(text) || !this.IsTerm(text, out var hasComment))
            {
                throw Invalid($"'{text}' is not a single Rego term.");
            }

            // The term parses alone, but the printer splices it inline, so `input.x # ` would comment out the rest of
            // the condition (breaking it, or worse, leaving valid Rego with a different meaning).
            if (hasComment)
            {
                throw Reject(BlockEditRejectionCodes.WouldBreakSyntax, $"'{text}' carries a comment that would break the condition it is spliced into.");
            }

            return new OperandInput(kind, text);
        }

        // A single term at the module's baseline: `__t := <text>` parses cleanly as exactly one rule without a body.
        private bool IsTerm(string term, out bool hasComment)
        {
            var probe = Parser.ParseText($"package __probe\n__t := {term}\n", this.tree.Options);
            var rules = probe.Root.ChildNodes().Where(n => n.Kind == SyntaxKind.Rule).ToList();
            hasComment = probe.Root.DescendantTokens()
                .SelectMany(t => t.LeadingTrivia.Concat(t.TrailingTrivia))
                .Any(t => t.Kind == SyntaxKind.CommentTrivia);
            return !probe.ContainsErrors
                && rules is [var rule]
                && rule.ChildNodes().All(n => n.Kind == SyntaxKind.RuleHead);
        }

        private NewRule ReadRule(JsonElement element)
        {
            var kind = String(element, "kind") switch
            {
                "boolean" => RuleKind.Boolean,
                "value" => RuleKind.Value,
                "set" => RuleKind.Set,
                "object" => RuleKind.Object,
                "function" => RuleKind.Function,
                "default" => RuleKind.Default,
                var other => throw Invalid($"'{other}' is not a NewRule kind."),
            };
            var name = String(element, "name");
            if (!IsName(name))
            {
                throw Invalid($"'{name}' is not a valid rule name.");
            }

            var args = Property(element, "args") is { ValueKind: JsonValueKind.Array } array
                ? array.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.String ? v.GetString() : null).ToList()
                : null;
            if (kind == RuleKind.Function ? args is null || args.Count == 0 || args.Any(a => a != "_" && !IsName(a)) : args is not null)
            {
                throw Invalid(kind == RuleKind.Function ? "A function rule needs at least one argument name." : "Only function rules take 'args'.");
            }

            return new NewRule(kind, name!, args is null ? [] : [.. args.Select(a => a!)]);
        }

        private static string? String(JsonElement element, string name) =>
            Property(element, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

        private static bool? Bool(JsonElement element, string name) =>
            Property(element, name) is { ValueKind: JsonValueKind.True or JsonValueKind.False } value ? value.GetBoolean() : null;
    }
}
