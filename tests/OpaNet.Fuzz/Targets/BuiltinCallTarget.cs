// -----------------------------------------------------------------------
// <copyright file="BuiltinCallTarget.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Fuzz.Targets;

using System.Collections.Concurrent;
using System.Text.Json;
using OpaNet.Rego;
using OpaNet.Rego.Runtime;

/// <summary>
/// A family of builtins fuzzed through the public engine (<see cref="RegoEngineBuilder"/>, <see cref="PreparedQuery"/>).
/// An input is <c>{"builtin": "&lt;name&gt;", "args": [...]}</c>; the module <c>result := &lt;name&gt;(input.args[0], ...)</c>
/// is compiled once per builtin and evaluated against the input. The outcome is <c>ok</c>, a compile error of the
/// builtin's module (for example <c>rego_type_error</c> while the builtin is not registered), a documented
/// <see cref="RegoEvalException"/> code, or <see cref="JsonTarget.RejectedCode"/> / <see cref="UnknownBuiltin"/> for an
/// input that is not a call spec of this family; any other exception is a finding.
/// </summary>
public abstract class BuiltinCallTarget : IFuzzTarget
{
    /// <summary>The expected-error code of a spec naming a builtin outside the target's family.</summary>
    public const string UnknownBuiltin = "unknown_builtin";

    private static readonly HashSet<string> EvalCodes =
    [
        RegoEvalException.ConflictErrorCode, RegoEvalException.TypeErrorCode,
        RegoEvalException.BuiltinErrorCode, RegoEvalException.CancelErrorCode,
    ];

    private static readonly EvalOptions Options = new()
    {
        Seed = 42,
        Now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
        Timeout = TimeSpan.FromSeconds(2),
    };

    // A compiled query or the code of the compile error, per builtin; shared with a worker the runner abandoned.
    private readonly ConcurrentDictionary<string, Lazy<(PreparedQuery? Query, string? Code)>> queries = new(StringComparer.Ordinal);

    /// <inheritdoc/>
    public abstract string Name { get; }

    /// <summary>Gets the builtins of the family and their arity.</summary>
    public abstract IReadOnlyDictionary<string, int> Builtins { get; }

    /// <summary>Returns the call spec of <paramref name="builtin"/> with <paramref name="args"/>, each a JSON value text.</summary>
    public static string Spec(string builtin, params string[] args) =>
        $"{{\"builtin\": {JsonSerializer.Serialize(builtin)}, \"args\": [{string.Join(", ", args)}]}}";

    /// <inheritdoc/>
    public string Generate(Random random, int iteration)
    {
        var names = this.Builtins.Keys.Order(StringComparer.Ordinal).ToArray();
        var builtin = names[random.Next(names.Length)];
        var spec = Spec(builtin, [.. this.GenerateArgs(random, builtin)]);
        return random.Next(4) == 0 ? FuzzMutator.Mutate(random, spec) : spec;
    }

    /// <inheritdoc/>
    public FuzzResult Execute(string input, CancellationToken cancellationToken)
    {
        RegoValue spec;
        try
        {
            spec = RegoJson.Parse(input);
        }
        catch (JsonException)
        {
            return FuzzResult.Error(JsonTarget.RejectedCode);
        }

        if (spec is not RegoObject call || call.Get("builtin") is not RegoString { Value: var builtin } || !this.Builtins.ContainsKey(builtin))
        {
            return FuzzResult.Error(UnknownBuiltin);
        }

        var (query, code) = this.queries.GetOrAdd(builtin, name => new(() => this.Compile(name))).Value;
        if (query is null)
        {
            return FuzzResult.Error(code!);
        }

        try
        {
            query.EvaluateAsync(spec, Options, cancellationToken).GetAwaiter().GetResult();
            return FuzzResult.Ok;
        }
        catch (RegoEvalException ex) when (EvalCodes.Contains(ex.Code))
        {
            return FuzzResult.Error(ex.Code);
        }
    }

    /// <summary>Generates the JSON value texts of the arguments of one call to <paramref name="builtin"/>.</summary>
    protected abstract IEnumerable<string> GenerateArgs(Random random, string builtin);

    /// <summary>Adds the family's plug-in package to the engine's builtin registry; none by default.</summary>
    protected virtual void Configure(IBuiltinRegistryBuilder builtins)
    {
    }

    /// <summary>A JSON string literal of seeded text drawn from <paramref name="pieces"/> and random printable characters.</summary>
    protected static string Text(Random random, params string[] pieces)
    {
        var text = new System.Text.StringBuilder();
        for (var i = random.Next(4); i >= 0; i--)
        {
            text.Append(random.Next(3) == 0 ? (char)random.Next(0x20, 0x7F) : pieces[random.Next(pieces.Length)]);
        }

        return JsonSerializer.Serialize(text.ToString());
    }

    private (PreparedQuery? Query, string? Code) Compile(string builtin)
    {
        var args = string.Join(", ", Enumerable.Range(0, this.Builtins[builtin]).Select(i => $"input.args[{i}]"));
        try
        {
            var engine = new RegoEngineBuilder()
                .ConfigureBuiltins(this.Configure)
                .AddModule("fuzz.rego", $"package {RegoProgramGenerator.Package}\n\nresult := {builtin}({args})\n")
                .Build();
            return (engine.Prepare($"data.{RegoProgramGenerator.Package}.result"), null);
        }
        catch (RegoCompileException ex)
        {
            return (null, ex.Code);
        }
    }
}
