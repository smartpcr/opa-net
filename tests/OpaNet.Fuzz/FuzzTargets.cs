// -----------------------------------------------------------------------
// <copyright file="FuzzTargets.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Fuzz;

using OpaNet.Fuzz.Targets;

/// <summary>The registered <see cref="IFuzzTarget"/>s, by the name <c>fuzz.run</c> selects.</summary>
public static class FuzzTargets
{
    /// <summary>The name of the target that needs a started designer host.</summary>
    public const string HostApi = "hostApi";

    /// <summary>Gets every registered target name, in the order of the catalog's <c>fuzz.run</c> <c>target</c> enum.</summary>
    public static IReadOnlyList<string> Names { get; } =
    [
        "parser", "compiler", "evaluator", "json", "yaml", "bundle", "regex", "jwt", "crypto", "jsonPatch", "schema", "dataPath",
        "capabilities", "designerOptions", HostApi,
    ];

    /// <summary>Whether <paramref name="name"/> names a registered target.</summary>
    public static bool IsRegistered(string name) => Names.Contains(name, StringComparer.Ordinal);

    /// <summary>Creates the target named <paramref name="name"/>.</summary>
    /// <param name="name">A name from <see cref="Names"/>.</param>
    /// <param name="host">The started host's client; required by <see cref="HostApi"/> only.</param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not registered.</exception>
    /// <exception cref="InvalidOperationException"><see cref="HostApi"/> was asked for with no <paramref name="host"/>.</exception>
    public static IFuzzTarget Create(string name, HttpClient? host = null) => name switch
    {
        "parser" => new ParserTarget(),
        "compiler" => new CompilerTarget(),
        "evaluator" => new EvaluatorTarget(),
        "json" => new JsonTarget(),
        "yaml" => new YamlTarget(),
        "bundle" => new BundleTarget(),
        "regex" => new RegexTarget(),
        "jwt" => new JwtTarget(),
        "crypto" => new CryptoTarget(),
        "jsonPatch" => new JsonPatchTarget(),
        "schema" => new SchemaTarget(),
        "dataPath" => new DataPathTarget(),
        "capabilities" => new CapabilitiesTarget(),
        "designerOptions" => new DesignerOptionsTarget(),
        HostApi => new HostApiTarget(host ?? throw new InvalidOperationException("the hostApi target needs a started host (host.start)")),
        _ => throw new ArgumentException($"no fuzz target is registered as '{name}'", nameof(name)),
    };
}
