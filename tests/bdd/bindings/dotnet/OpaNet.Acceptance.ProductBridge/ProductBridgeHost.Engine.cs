// -----------------------------------------------------------------------
// <copyright file="ProductBridgeHost.Engine.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.ProductBridge;

using System.Text.Json;
using System.Text.RegularExpressions;
using OpaNet.Acceptance.Product;
using OpaNet.Acceptance.Support;
using OpaNet.Rego;
using OpaNet.Rego.Bundles;
using OpaNet.Rego.Compiler;

/// <summary><c>engine.build</c> over <see cref="RegoEngineBuilder"/>.</summary>
public sealed partial class ProductBridgeHost
{
    /// <inheritdoc/>
    public EngineBuildOutcome BuildEngine(EngineSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        IReadOnlyList<string> profile = [];
        var counters = new BuiltinCallCounters();
        try
        {
            var capabilities = ResolveCapabilities(spec.Capabilities);
            var testBuiltins = spec.TestBuiltins ?? [];
            if (testBuiltins.Count > 0)
            {
                // Auto-declares even without capabilities, overriding a capabilities file's declaration. This differs
                // from PLG-015 ("capabilities declare them"); stage-pg-17 owns the gap (README, D-17 (b)).
                capabilities = TestBuiltins.Declare(spec.Capabilities, capabilities, testBuiltins);
            }

            profile = Names(capabilities);
            var services = SeamsAdapter.ToBuiltinServices(spec.Seams);
            var builder = new RegoEngineBuilder()
                .WithBuiltinServices(services)
                .WithCapabilities(capabilities);
            if (testBuiltins.Count > 0)
            {
                // Before counters.Wrap, so builtinCalls counts the test builtins too.
                var probe = spec.Probe ?? throw new ArgumentException("an engine with test builtins needs a probe", nameof(spec));
                builder.ConfigureBuiltins(TestBuiltins.Register(testBuiltins, probe));
            }

            builder.ConfigureBuiltins(counters.Wrap);
            if (spec.RegoVersion != 2)
            {
                // The product, not the harness, rejects v0 (opanet_invalid_rego_version).
                builder.WithRegoVersion((RegoVersion)spec.RegoVersion);
            }

            foreach (var module in spec.Modules)
            {
                builder.AddModule(module.Path, module.Text);
            }

            foreach (var mount in spec.Data)
            {
                using var document = JsonDocument.Parse(mount.Json);
                builder.AddData(document, mount.Path);
            }

            foreach (var (reference, json) in spec.Schemas)
            {
                using var document = JsonDocument.Parse(json);
                builder.AddSchema(reference, document);
            }

            foreach (var path in spec.Bundles)
            {
                builder.AddBundle(ReadBundle(path, spec.RegoVersion == 1 ? RegoVersion.V1 : RegoVersion.V2));
            }

            var engine = builder.Build();
            return new EngineBuildOutcome(new BridgeEngine(engine, counters, services.Clock, services.HttpHandler), [], Names(engine.Capabilities), []);
        }
        catch (RegoCompileException e)
        {
            return new EngineBuildOutcome(null, ToProductErrors(e.Errors), profile, []);
        }
        catch (RegoConfigurationException e)
        {
            return new EngineBuildOutcome(null, [new ProductError(e.Code, e.Message)], profile, e.MissingBuiltins);
        }
        catch (RegoException e)
        {
            return new EngineBuildOutcome(null, [new ProductError(e.Code, e.Message)], profile, []);
        }
        catch (Exception e) when (e is ArgumentException or JsonException or IOException)
        {
            return new EngineBuildOutcome(null, [ArgumentError(e)], profile, []);
        }
    }

    private static Bundle ReadBundle(string path, RegoVersion version)
    {
        if (Directory.Exists(path))
        {
            return BundleReader.Read(new DirectoryBundleSource(path), version);
        }

        return BundleReader.Read(new TarGzBundleSource(File.OpenRead(path)), version);
    }

    private static IReadOnlyList<string> Names(Capabilities capabilities) =>
        [.. capabilities.Builtins.Select(b => b.Name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    // An option the builder rejects: "opanet_<code>: message" keeps its code; the "(Parameter 'x')" and
    // "Actual value was" suffixes .NET appends are not part of the product's message.
    private static ProductError ArgumentError(Exception exception)
    {
        var message = exception.Message;
        if (exception is ArgumentException { ParamName: { } name })
        {
            message = message.Replace($" (Parameter '{name}')", string.Empty, StringComparison.Ordinal);
        }

        message = message.Split(["\r\nActual value was", "\nActual value was"], StringSplitOptions.None)[0].Trim();
        var coded = Regex.Match(message, "^(opanet_[a-z_]+):\\s*(.*)$", RegexOptions.Singleline);
        return coded.Success
            ? new ProductError(coded.Groups[1].Value, coded.Groups[2].Value)
            : new ProductError(exception is JsonException ? "opanet_invalid_json" : "opanet_invalid_argument", message);
    }
}
