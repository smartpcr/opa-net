// -----------------------------------------------------------------------
// <copyright file="builtin-plugin-packagesSteps.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

// The story id "harness:PORT-OPA-TO-.NET" is not a legal C# identifier (':' and '.'), so it is sanitized here.
namespace Forge.Tests.Stories.harness_PORT_OPA_TO_NET.runtime_and_facade;

using System.Net;
using System.Reflection;
using FluentAssertions;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Runtime;
using Reqnroll;

/// <summary>
/// Step definitions for <c>builtin-plugin-packages.feature</c> (Stage 4.4). Registries are built in-process with and
/// without the four plug-in <c>AddXxxBuiltins</c> extensions; the Net plug-in receives a handler and resolver that
/// record any use, so the scenarios prove no network or DNS is touched. Assembly references are read by reflection
/// from the built outputs.
/// </summary>
[Binding]
public sealed class BuiltinPluginPackagesSteps
{
    private readonly IReqnrollOutputHelper output;
    private readonly TrippingHandler handler = new();
    private readonly TrippingDnsResolver resolver = new();

    private BuiltinRegistry? baseline;
    private BuiltinRegistry? withPlugins;
    private Capabilities? baselineProfile;
    private Capabilities? pluginProfile;
    private Assembly? runtimeAssembly;
    private List<string>? runtimeReferences;
    private List<string>? pluginNames;

    public BuiltinPluginPackagesSteps(IReqnrollOutputHelper output)
    {
        this.output = output;
    }

    private BuiltinRegistry Baseline => this.baseline ?? throw new InvalidOperationException("No baseline registry was given.");

    private BuiltinRegistry WithPlugins => this.withPlugins ?? throw new InvalidOperationException("No plug-in registry was given.");

    // ---------------- scenario: plug-ins add nothing yet ----------------
    [Given(@"^a builtin registry built from the default builtins only$")]
    public void GivenDefaultOnly()
    {
        this.baseline = BuiltinRegistry.CreateBuilder().AddDefaultBuiltins().Build();
    }

    [Given(@"^a builtin registry built from the default builtins plus all four AddXxxBuiltins calls$")]
    public void GivenDefaultPlusPlugins()
    {
        this.withPlugins = BuiltinRegistry.CreateBuilder()
            .AddDefaultBuiltins()
            .AddCryptoBuiltins()
            .AddNetBuiltins(this.handler, this.resolver)
            .AddGraphQLBuiltins()
            .AddJsonSchemaBuiltins()
            .Build();
    }

    [When(@"^Capabilities\.CreateSupported is computed for both registries$")]
    public void WhenCreateSupportedForBoth()
    {
        this.baselineProfile = Capabilities.CreateSupported(this.Baseline.Names);
        this.pluginProfile = Capabilities.CreateSupported(this.WithPlugins.Names);
        this.output.WriteLine($"baseline: {this.Baseline.Count} builtins, {this.baselineProfile.Builtins.Count} advertised");
        this.output.WriteLine($"with plug-ins: {this.WithPlugins.Count} builtins, {this.pluginProfile.Builtins.Count} advertised");
    }

    [Then(@"^both registries expose the same builtin names$")]
    public void ThenSameNames()
    {
        this.WithPlugins.Names.Should().Equal(this.Baseline.Names);
    }

    [Then(@"^the two supported profiles are equal$")]
    public void ThenProfilesEqual()
    {
        var expected = this.baselineProfile ?? throw new InvalidOperationException("CreateSupported did not run.");
        var actual = this.pluginProfile ?? throw new InvalidOperationException("CreateSupported did not run.");

        actual.Should().Be(expected);
        actual.Builtins.Select(b => b.Name).Should().Equal(expected.Builtins.Select(b => b.Name));
        actual.Features.Should().BeEquivalentTo(expected.Features);
    }

    [Then(@"^the supported profile is not empty$")]
    public void ThenProfileNotEmpty()
    {
        // Guards against a vacuous equality: two empty profiles would also compare equal.
        var profile = this.baselineProfile ?? throw new InvalidOperationException("CreateSupported did not run.");
        profile.Builtins.Select(b => b.Name).Should().Contain(["count", "sprintf", "eq"]);
    }

    [Then(@"^the injected network seams were never touched$")]
    public void ThenSeamsUntouched()
    {
        this.handler.Calls.Should().Be(0, "registering the Net plug-in must not send any HTTP request");
        this.resolver.Calls.Should().Be(0, "registering the Net plug-in must not resolve any host");
    }

    // ---------------- scenario: plug-ins on an empty builder ----------------
    [Given(@"^a builtin registry built from an empty builder plus all four AddXxxBuiltins calls$")]
    public void GivenEmptyPlusPlugins()
    {
        this.withPlugins = BuiltinRegistry.CreateBuilder()
            .AddCryptoBuiltins()
            .AddNetBuiltins()
            .AddGraphQLBuiltins()
            .AddJsonSchemaBuiltins()
            .Build();
    }

    [Then(@"^the plug-in registry has no builtins$")]
    public void ThenNoBuiltins()
    {
        this.WithPlugins.Count.Should().Be(0);
        this.WithPlugins.Names.Should().BeEmpty();
    }

    [Then(@"^its supported profile equals the profile of the empty registry$")]
    public void ThenEqualsEmptyProfile()
    {
        Capabilities.CreateSupported(this.WithPlugins.Names)
            .Should().Be(Capabilities.CreateSupported(BuiltinRegistry.Empty.Names));
    }

    // ---------------- scenario: runtime does not depend on plug-ins ----------------
    [Given(@"^the built OpaNet\.Runtime assembly$")]
    public void GivenRuntimeAssembly()
    {
        this.runtimeAssembly = typeof(BuiltinRegistry).Assembly;
        this.runtimeAssembly.GetName().Name.Should().Be("OpaNet.Runtime");
    }

    [When(@"^its referenced assemblies are listed$")]
    public void WhenReferencesListed()
    {
        var assembly = this.runtimeAssembly ?? throw new InvalidOperationException("No runtime assembly was given.");
        this.runtimeReferences = assembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty).ToList();
        this.output.WriteLine($"OpaNet.Runtime references: {string.Join(", ", this.runtimeReferences)}");

        // A non-empty list proves the reflection read real metadata rather than vacuously passing.
        this.runtimeReferences.Should().NotBeEmpty();
    }

    [Then(@"^none of these plug-in assemblies appears:$")]
    public void ThenNoPluginReferenced(Table table)
    {
        var references = this.runtimeReferences ?? throw new InvalidOperationException("References were not listed.");
        this.pluginNames = table.Rows.Select(r => r["assembly"]).ToList();
        this.pluginNames.Should().HaveCount(4);

        references.Should().NotIntersectWith(this.pluginNames);
    }

    [Then(@"^each of those plug-in assemblies references OpaNet\.Runtime as its only engine assembly$")]
    public void ThenPluginsReferenceRuntimeOnly()
    {
        var expected = this.pluginNames ?? throw new InvalidOperationException("No plug-in assemblies were named.");
        Type[] anchors = [typeof(CryptoBuiltins), typeof(NetBuiltins), typeof(GraphQLBuiltins), typeof(JsonSchemaBuiltins)];

        // The named assemblies are the real, loaded plug-in outputs, so the negative check above is not a typo pass.
        anchors.Select(t => t.Assembly.GetName().Name).Should().BeEquivalentTo(expected);
        foreach (var anchor in anchors)
        {
            var name = anchor.Assembly.GetName().Name;
            anchor.Assembly.GetReferencedAssemblies()
                .Select(a => a.Name)
                .Where(n => n is not null && n.StartsWith("OpaNet.", StringComparison.Ordinal))
                .Should().Equal(["OpaNet.Runtime"], because: $"{name} must depend on OpaNet.Runtime only");
        }
    }

    private sealed class TrippingHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Calls++;
            throw new InvalidOperationException($"Unexpected HTTP request to {request.RequestUri}.");
        }
    }

    private sealed class TrippingDnsResolver : IDnsResolver
    {
        public int Calls { get; private set; }

        public IReadOnlyList<IPAddress> Resolve(string host, CancellationToken cancellationToken)
        {
            this.Calls++;
            throw new InvalidOperationException($"Unexpected DNS lookup of {host}.");
        }
    }
}
