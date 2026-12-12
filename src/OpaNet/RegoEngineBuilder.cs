// -----------------------------------------------------------------------
// <copyright file="RegoEngineBuilder.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego;

using System.Diagnostics;
using System.Text.Json;
using OpaNet.Rego.Ast;
using OpaNet.Rego.Bundles;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Compiler.Pipeline;
using OpaNet.Rego.Compiler.Types;
using OpaNet.Rego.Runtime;
using OpaNet.Rego.Syntax;

/// <summary>
/// Configures and compiles a <see cref="RegoEngine"/> (architecture.md 4.1, sequence S1): add modules, base
/// documents and schemas, pick the Rego version and capabilities, then call <see cref="Build"/>. The builder is not
/// thread-safe; the engine it builds is immutable and thread-safe.
/// </summary>
/// <remarks>
/// The registry starts with the runtime's default builtins and all four plug-in packages
/// (<c>OpaNet.Builtins.Crypto</c>, <c>.Net</c>, <c>.GraphQL</c>, <c>.JsonSchema</c>), then applies each
/// <see cref="ConfigureBuiltins"/> callback in order.
/// </remarks>
public sealed class RegoEngineBuilder
{
    private const string InvalidRegoVersionCode = "opanet_invalid_rego_version";

    private readonly Dictionary<string, (string Text, RegoVersion? Version)> modules = new(StringComparer.Ordinal);
    private readonly List<(string Reference, string Json)> schemas = [];
    private readonly List<Action<IBuiltinRegistryBuilder>> builtinConfigurations = [];
    private RegoObject data = RegoObject.Empty;
    private RegoVersion version = RegoVersion.V2;
    private Capabilities capabilities = Capabilities.Supported;
    private BuiltinServices services = BuiltinServices.Default;

    /// <summary>Initializes a new instance of the <see cref="RegoEngineBuilder"/> class with the defaults: Rego v2, <see cref="Capabilities.Supported"/>.</summary>
    public RegoEngineBuilder()
    {
    }

    /// <summary>Sets the baseline Rego version modules and queries are parsed at (default <see cref="RegoVersion.V2"/>, C-2).</summary>
    /// <param name="version">The version; a module's <c>import rego.v2</c> lifts a V1 baseline to V2.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="version"/> is not a defined <see cref="RegoVersion"/> (for example V0); the message contains
    /// <c>opanet_invalid_rego_version</c>.
    /// </exception>
    public RegoEngineBuilder WithRegoVersion(RegoVersion version)
    {
        if (!Enum.IsDefined(version))
        {
            throw new ArgumentOutOfRangeException(
                nameof(version),
                version,
                $"{InvalidRegoVersionCode}: Rego version {(int)version} is not supported; use RegoVersion.V1 or RegoVersion.V2.");
        }

        this.version = version;
        return this;
    }

    /// <summary>
    /// Sets the capabilities profile (default <see cref="Capabilities.Supported"/>, which <see cref="Build"/> resolves
    /// to the OPA 1.23.0 builtins the registry implements). An explicit profile must be fully implemented by the
    /// registry, otherwise <see cref="Build"/> throws <see cref="RegoConfigurationException"/> (C-12).
    /// </summary>
    /// <param name="capabilities">The profile.</param>
    /// <returns>This builder.</returns>
    public RegoEngineBuilder WithCapabilities(Capabilities capabilities)
    {
        this.capabilities = capabilities ?? throw new ArgumentNullException(nameof(capabilities));
        return this;
    }

    /// <summary>Sets the clock, random source, network and print seams builtins use (default <see cref="BuiltinServices.Default"/>, C-43).</summary>
    /// <param name="services">The services.</param>
    /// <returns>This builder.</returns>
    public RegoEngineBuilder WithBuiltinServices(BuiltinServices services)
    {
        this.services = services ?? throw new ArgumentNullException(nameof(services));
        return this;
    }

    /// <summary>Adds a Rego module.</summary>
    /// <param name="path">The module's file name, used in diagnostics and locations (e.g. <c>authz.rego</c>).</param>
    /// <param name="text">The module source.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentException">A module named <paramref name="path"/> was already added.</exception>
    public RegoEngineBuilder AddModule(string path, string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(text);
        this.AddModuleCore(path, text, null);
        return this;
    }

    /// <summary>
    /// Adds a bundle read by <see cref="BundleReader"/>: each module is compiled at its
    /// <see cref="BundleModule.EffectiveVersion"/> (not the builder's version), and the bundle's data is merged into
    /// the base documents.
    /// </summary>
    /// <param name="bundle">The bundle.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentException">A module path was already added, or the bundle's data conflicts with data added earlier.</exception>
    public RegoEngineBuilder AddBundle(Bundle bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        var merged = Merge(this.data, bundle.Data, "data");
        foreach (var module in bundle.Modules)
        {
            if (this.modules.ContainsKey(module.Path))
            {
                throw new ArgumentException($"A module named '{module.Path}' was already added.", nameof(bundle));
            }
        }

        foreach (var module in bundle.Modules)
        {
            this.AddModuleCore(module.Path, module.Text, module.EffectiveVersion);
        }

        this.data = merged;
        return this;
    }

    /// <summary>
    /// Adds base documents. The document is copied, so the caller may dispose it after this call. Objects added at
    /// overlapping paths are merged; any other overlap is a conflict.
    /// </summary>
    /// <param name="data">The JSON document.</param>
    /// <param name="path">Where to mount it: <c>a/b</c> mounts at <c>data.a.b</c>; <see langword="null"/> or empty mounts at <c>data</c>, which requires an object.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentException">The document is not an object at the root, or it conflicts with data added earlier.</exception>
    /// <exception cref="JsonException">A string or property name holds a lone-surrogate escape (<c>\ud800</c>), or a number is out of range.</exception>
    public RegoEngineBuilder AddData(JsonDocument data, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        var segments = (path ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries);
        var value = RegoValue.FromJson(data.RootElement);
        for (var i = segments.Length - 1; i >= 0; i--)
        {
            value = RegoObject.Empty.SetItem(new RegoString(segments[i]), value);
        }

        if (value is not RegoObject mounted)
        {
            throw new ArgumentException("Data mounted at the root of data must be a JSON object.", nameof(data));
        }

        this.data = Merge(this.data, mounted, "data");
        return this;
    }

    /// <summary>
    /// Adds a JSON schema used by the type checker. <paramref name="reference"/> names it as OPA schema annotations do
    /// (<c>input</c> or <c>schema.input</c> is <c>schema.input</c>); the <c>input</c> schema also types <c>input</c>
    /// in every rule and query. The schema is validated by <see cref="Build"/>.
    /// </summary>
    /// <param name="reference">The schema reference, e.g. <c>input</c> or <c>kube.pod</c>.</param>
    /// <param name="schema">The schema document; copied, so the caller may dispose it.</param>
    /// <returns>This builder.</returns>
    public RegoEngineBuilder AddSchema(string reference, JsonDocument schema)
    {
        ArgumentException.ThrowIfNullOrEmpty(reference);
        ArgumentNullException.ThrowIfNull(schema);
        this.schemas.Add((reference, schema.RootElement.GetRawText()));
        return this;
    }

    /// <summary>Adds a callback that edits the builtin registry (add, replace or remove implementations).</summary>
    /// <param name="configure">The callback; run by <see cref="Build"/> after the defaults are registered.</param>
    /// <returns>This builder.</returns>
    public RegoEngineBuilder ConfigureBuiltins(Action<IBuiltinRegistryBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        this.builtinConfigurations.Add(configure);
        return this;
    }

    /// <summary>Parses and compiles the modules and creates the engine. Emits the <c>rego.compile</c> span and <c>opanet.compile.duration</c>.</summary>
    /// <returns>The engine.</returns>
    /// <exception cref="RegoCompileException">A module or schema failed to parse or compile; <see cref="RegoCompileException.Errors"/> carries OPA's codes and messages.</exception>
    /// <exception cref="RegoConfigurationException">Explicit capabilities name builtins the registry does not implement (<c>opanet_missing_builtins</c>).</exception>
    public RegoEngine Build()
    {
        var versionTag = FacadeInstruments.VersionTag(this.version);
        using var activity = FacadeInstruments.Source.StartActivity(RegoTelemetry.CompileActivityName);
        activity?.SetTag(RegoTelemetry.RegoVersionTag, versionTag);
        var start = Stopwatch.GetTimestamp();
        var outcome = "error";
        Exception? failure = null;
        try
        {
            var engine = this.BuildCore();
            outcome = "ok";
            return engine;
        }
        catch (Exception ex)
        {
            failure = ex;
            throw;
        }
        finally
        {
            FacadeInstruments.Complete(activity, outcome, failure);
            FacadeInstruments.CompileDuration.Record(
                Stopwatch.GetElapsedTime(start).TotalMilliseconds,
                new KeyValuePair<string, object?>(RegoTelemetry.OutcomeTag, outcome),
                new KeyValuePair<string, object?>(RegoTelemetry.RegoVersionTag, versionTag));
        }
    }

    private static RegoObject Merge(RegoObject target, RegoObject source, string where)
    {
        foreach (var (key, value) in source)
        {
            if (!target.TryGetValue(key, out var existing))
            {
                target = target.SetItem(key, value);
                continue;
            }

            var at = $"{where}.{(key is RegoString s ? s.Value : key.ToString())}";
            if (existing is not RegoObject existingObject || value is not RegoObject valueObject)
            {
                throw new ArgumentException($"Data conflict: {at} is already defined.", "data");
            }

            target = target.SetItem(key, Merge(existingObject, valueObject, at));
        }

        return target;
    }

    private void AddModuleCore(string path, string text, RegoVersion? moduleVersion)
    {
        if (!this.modules.TryAdd(path, (text, moduleVersion)))
        {
            throw new ArgumentException($"A module named '{path}' was already added.", nameof(path));
        }
    }

    /// <summary>
    /// Computes the default supported profile (C-12): every OPA 1.23.0 builtin implemented by the registry a builder
    /// starts with, before any <see cref="ConfigureBuiltins"/> callback. This is the profile <see cref="Build"/>
    /// resolves <see cref="Capabilities.Supported"/> to, so the language server and the engine agree on which
    /// builtins exist.
    /// </summary>
    /// <returns>The resolved supported profile.</returns>
    public static Capabilities SupportedCapabilities() =>
        Capabilities.CreateSupported(CreateDefaultRegistryBuilder().Build().Names);

    private static BuiltinRegistry.Builder CreateDefaultRegistryBuilder() =>
        BuiltinRegistry.CreateBuilder()
            .AddDefaultBuiltins()
            .AddCryptoBuiltins()
            .AddNetBuiltins()
            .AddGraphQLBuiltins()
            .AddJsonSchemaBuiltins();

    private RegoEngine BuildCore()
    {
        var builder = CreateDefaultRegistryBuilder();
        foreach (var configure in this.builtinConfigurations)
        {
            configure(builder);
        }

        var registry = builder.Build();
        var resolved = ReferenceEquals(this.capabilities, Capabilities.Supported)
            ? Capabilities.CreateSupported(registry.Names)
            : this.capabilities;
        registry.ValidateAgainst(resolved);

        var parsed = new Dictionary<string, Module>(StringComparer.Ordinal);
        var errors = new List<Diagnostic>();
        foreach (var (path, (text, moduleVersion)) in this.modules)
        {
            var tree = Parser.Instance.Parse(SourceText.From(text, path), new ParserOptions(moduleVersion ?? this.version));
            var (module, diagnostics) = AstLowerer.Lower(tree);
            var moduleErrors = diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
            errors.AddRange(moduleErrors);
            if (moduleErrors.Count == 0 && module is not null)
            {
                parsed[path] = module;
            }
        }

        if (errors.Count > 0)
        {
            throw new RegoCompileException(errors);
        }

        var pipeline = CompilerPipeline.CreateDefault(resolved)
            .WithSchemas(this.BuildSchemas())
            .WithTypeCheckAnnotations(true);
        var compiled = pipeline.Compile(parsed);

        // OPA rego.New compiles with WithPathConflictsCheck(storage.NonEmpty(store)), which runs inside
        // CheckRuleConflicts and stops compilation there, so later-stage errors are not reported alongside it.
        var conflicts = compiled.ExecutedStages.Contains(StageNames.CheckRuleConflicts)
            ? this.CheckPathConflicts(compiled.RuleTree)
            : [];
        if (conflicts.Count > 0)
        {
            var stoppedAtConflicts = compiled.ExecutedStages[^1] == StageNames.CheckRuleConflicts;
            throw new RegoCompileException(stoppedAtConflicts ? [.. compiled.Errors, .. conflicts] : conflicts);
        }

        if (!compiled.Success)
        {
            throw new RegoCompileException(compiled.Errors);
        }

        return new RegoEngine(compiled, registry, new InMemoryStore(this.data), this.services, this.version, resolved);
    }

    // conflicts.go CheckPathConflicts / checkDocumentConflicts: a rule may not define a path the base documents
    // already hold.
    private List<Diagnostic> CheckPathConflicts(RuleTreeNode? ruleTree)
    {
        var errors = new List<Diagnostic>();
        if (ruleTree?.Child(new Var("data")) is not { } root)
        {
            return errors;
        }

        foreach (var child in root.Children.Values)
        {
            Check(child, []);
        }

        return errors;

        void Check(RuleTreeNode node, List<string> parent)
        {
            if (node.Key is not StringValue key)
            {
                return;
            }

            List<string> path = [.. parent, key.Value];
            if (node.Values.Count > 0 && this.DataPathNonEmpty(path))
            {
                errors.Add(Diagnostic.Error(
                    DiagnosticCodes.CompileError,
                    $"conflicting rule for data path {string.Join('/', path)} found",
                    node.Values[0].Location));
                return;
            }

            foreach (var next in node.Children.Values)
            {
                Check(next, path);
            }
        }
    }

    // storage.NonEmpty: the path holds a value, or its nearest existing ancestor is not an object.
    private bool DataPathNonEmpty(List<string> path)
    {
        RegoValue current = this.data;
        foreach (var segment in path)
        {
            RegoValue? next = current switch
            {
                RegoObject obj when obj.TryGetValue(new RegoString(segment), out var v) => v,
                RegoObject => null,
                RegoArray array when int.TryParse(segment, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var i) && i < array.Count => array[i],
                _ => null,
            };
            if (next is null)
            {
                return current is not RegoObject;
            }

            current = next;
        }

        return true;
    }

    // OPA rego.New: SchemaRootRef types input; annotations refer to schema.<reference>.
    private SchemaSet? BuildSchemas()
    {
        if (this.schemas.Count == 0)
        {
            return null;
        }

        var set = new SchemaSet();
        foreach (var (reference, json) in this.schemas)
        {
            var path = reference == "schema" || reference.StartsWith("schema.", StringComparison.Ordinal) ? reference : "schema." + reference;
            try
            {
                set.Add(path, json);
                if (path == "schema.input")
                {
                    set.Add("schema", json);
                }
            }
            catch (SchemaException ex)
            {
                throw new RegoCompileException([Diagnostic.Error(DiagnosticCodes.TypeError, ex.Message)]);
            }
        }

        return set;
    }
}