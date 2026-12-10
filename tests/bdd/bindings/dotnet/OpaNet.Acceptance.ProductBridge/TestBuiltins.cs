// -----------------------------------------------------------------------
// <copyright file="TestBuiltins.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.ProductBridge;

using System.Text.Json;
using System.Text.Json.Nodes;
using OpaNet.Acceptance.Drivers;
using OpaNet.Acceptance.Support;
using OpaNet.Rego;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Runtime;

/// <summary>
/// The <c>engine.build</c> <c>customBuiltins</c> (D-17 (b)): each <see cref="TestBuiltinSpec"/> is registered through
/// <see cref="RegoEngineBuilder.ConfigureBuiltins"/> and declared in the engine's capabilities, since the product
/// reads a builtin's signature from the capabilities profile only.
/// </summary>
internal static class TestBuiltins
{
    private const string Opa1230Resource = "OpaNet.Rego.Compiler.opa-1.23.0.capabilities.json";

    /// <summary>Returns the <c>ConfigureBuiltins</c> callback that registers <paramref name="specs"/>, replacing a product builtin of the same name.</summary>
    /// <param name="specs">The test builtins.</param>
    /// <param name="probe">Records every entry.</param>
    public static Action<IBuiltinRegistryBuilder> Register(IReadOnlyList<TestBuiltinSpec> specs, TestBuiltinProbe probe) => builder =>
    {
        foreach (var spec in specs)
        {
            builder.Remove(spec.Name).Add(new TestBuiltin(spec, probe));
        }
    };

    /// <summary>
    /// Returns <paramref name="resolved"/> with each test builtin declared by its spec's signature: a declaration the
    /// profile already has for that name (a product builtin such as <c>count</c>, or a capabilities file entry) is
    /// replaced, any other is appended. The profile's other builtins, features, future keywords and <c>allow_net</c>
    /// are kept.
    /// </summary>
    /// <param name="requested"><c>supported</c> (or <see langword="null"/>), <c>v1.23.0</c>, or capabilities JSON.</param>
    /// <param name="resolved">The profile <paramref name="requested"/> resolves to.</param>
    /// <param name="specs">The test builtins.</param>
    public static Capabilities Declare(string? requested, Capabilities resolved, IReadOnlyList<TestBuiltinSpec> specs)
    {
        if (specs.Count == 0)
        {
            return resolved;
        }

        using var merged = new MemoryStream(DeclareJson(requested, resolved, specs));
        return Capabilities.Load(merged);
    }

    /// <summary>Returns the capabilities JSON of <see cref="Declare"/>, for a consumer that loads a file (<c>opanet --capabilities</c>).</summary>
    /// <param name="requested"><c>supported</c> (or <see langword="null"/>), <c>v1.23.0</c>, or capabilities JSON.</param>
    /// <param name="resolved">The profile <paramref name="requested"/> resolves to.</param>
    /// <param name="specs">The test builtins.</param>
    public static byte[] DeclareJson(string? requested, Capabilities resolved, IReadOnlyList<TestBuiltinSpec> specs)
    {
        JsonObject document;
        if (requested is null or "supported" or "v1.23.0" or "1.23.0")
        {
            // The product has no capabilities writer: start from the vendored file and keep the builtins the profile has.
            using var stream = typeof(Capabilities).Assembly.GetManifestResourceStream(Opa1230Resource)
                ?? throw new InvalidOperationException($"the product assembly embeds no '{Opa1230Resource}'");
            document = JsonNode.Parse(stream)!.AsObject();
            var builtins = document["builtins"]!.AsArray();
            foreach (var builtin in builtins.Where(b => !resolved.ContainsBuiltin((string)b!["name"]!)).ToList())
            {
                builtins.Remove(builtin);
            }

            document["features"] = new JsonArray([.. resolved.Features.Select(f => (JsonNode)JsonValue.Create(f))]);
            document["future_keywords"] = new JsonArray([.. resolved.FutureKeywords.Select(k => (JsonNode)JsonValue.Create(k))]);
            document.Remove("allow_net");
            if (resolved.AllowNet is { } hosts)
            {
                document["allow_net"] = new JsonArray([.. hosts.Select(h => (JsonNode)JsonValue.Create(h))]);
            }
        }
        else
        {
            document = JsonNode.Parse(requested)!.AsObject();
        }

        if (document["builtins"] is not JsonArray declared)
        {
            declared = new JsonArray();
            document["builtins"] = declared;
        }

        foreach (var spec in specs)
        {
            var existing = declared.OfType<JsonObject>().Where(b => b["name"]?.GetValue<string>() == spec.Name).ToList();
            if (existing.Count == 0)
            {
                declared.Add(new JsonObject { ["name"] = spec.Name, ["decl"] = JsonNode.Parse(spec.DeclJson) });
            }

            foreach (var builtin in existing)
            {
                builtin["decl"] = JsonNode.Parse(spec.DeclJson);
            }
        }

        return JsonSerializer.SerializeToUtf8Bytes(document);
    }

    private sealed class TestBuiltin(TestBuiltinSpec spec, TestBuiltinProbe probe) : IBuiltinImplementation
    {
        private readonly RegoValue result = spec.ReturnsJson is { } json ? FromJson(json) : Zero(spec.ResultType);

        public string Name => spec.Name;

        public RegoValue? Invoke(BuiltinContext context, ReadOnlySpan<RegoValue> args)
        {
            probe.Enter(spec.Name);
            var token = context.CancellationToken;
            switch (spec.Behavior)
            {
                case TestBuiltinSpec.Throw:
                    throw new BuiltinException(spec.Message);
                case TestBuiltinSpec.Block:
                    // Waits only on the evaluation's token: a step that never cancels is bounded by its timeoutSec.
                    token.WaitHandle.WaitOne();
                    token.ThrowIfCancellationRequested();
                    throw new OperationCanceledException(token);
                case TestBuiltinSpec.Sleep:
                    // A wait on the token's handle, never a thread sleep (HC-8): cancellation ends it early.
                    if (spec.SleepMs > 0 && token.WaitHandle.WaitOne(spec.SleepMs))
                    {
                        token.ThrowIfCancellationRequested();
                    }

                    return this.result;
                default:
                    return this.result;
            }
        }

        private static RegoValue FromJson(string json)
        {
            using var document = JsonDocument.Parse(json);
            return RegoValue.FromJson(document.RootElement);
        }

        private static RegoValue Zero(string type) => type switch
        {
            "boolean" => RegoBoolean.False,
            "number" => RegoNumber.FromInt64(0),
            "string" => RegoString.Empty,
            "array" => RegoArray.Empty,
            "object" => RegoObject.Empty,
            "set" => RegoSet.Empty,
            _ => RegoNull.Instance,
        };
    }
}
