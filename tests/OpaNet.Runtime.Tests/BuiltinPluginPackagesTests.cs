// -----------------------------------------------------------------------
// <copyright file="BuiltinPluginPackagesTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Runtime.Tests;

using System.Net;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpaNet.Rego.Compiler;
using OpaNet.Rego.Runtime;

/// <summary>Stage 4.4 builtin plug-in packages (tech-spec S-6, architecture.md 2.4).</summary>
[TestClass]
public sealed class BuiltinPluginPackagesTests
{
    private static readonly string[] PluginAssemblies =
    [
        "OpaNet.Builtins.Crypto",
        "OpaNet.Builtins.Net",
        "OpaNet.Builtins.GraphQL",
        "OpaNet.Builtins.JsonSchema",
    ];

    [TestMethod]
    public void CreateSupported_WithAndWithoutAllPlugins_ProfilesAreEqual()
    {
        using var handler = new HttpClientHandler();
        var without = BuiltinRegistry.CreateBuilder().AddDefaultBuiltins().Build();
        var with = BuiltinRegistry.CreateBuilder()
            .AddDefaultBuiltins()
            .AddCryptoBuiltins()
            .AddNetBuiltins(handler, new NoDnsResolver())
            .AddGraphQLBuiltins()
            .AddJsonSchemaBuiltins()
            .Build();

        with.Names.Should().Equal(without.Names);
        Capabilities.CreateSupported(with.Names).Should().Be(Capabilities.CreateSupported(without.Names));
    }

    [TestMethod]
    public void AddXxxBuiltins_OnEmptyBuilder_RegisterNothing()
    {
        var registry = BuiltinRegistry.CreateBuilder()
            .AddCryptoBuiltins()
            .AddNetBuiltins()
            .AddGraphQLBuiltins()
            .AddJsonSchemaBuiltins()
            .Build();

        registry.Count.Should().Be(0);
        Capabilities.CreateSupported(registry.Names)
            .Should().Be(Capabilities.CreateSupported(BuiltinRegistry.Empty.Names));
    }

    [TestMethod]
    public void RuntimeAssembly_DoesNotReferenceAnyPlugin()
    {
        var referenced = typeof(BuiltinRegistry).Assembly.GetReferencedAssemblies().Select(a => a.Name);

        referenced.Should().NotIntersectWith(PluginAssemblies);
    }

    [TestMethod]
    public void PluginAssemblies_ReferenceOnlyRuntimeAmongEngineAssemblies()
    {
        Type[] anchors = [typeof(CryptoBuiltins), typeof(NetBuiltins), typeof(GraphQLBuiltins), typeof(JsonSchemaBuiltins)];

        anchors.Select(t => t.Assembly.GetName().Name).Should().Equal(PluginAssemblies);
        foreach (var anchor in anchors)
        {
            anchor.Assembly.GetReferencedAssemblies()
                .Select(a => a.Name)
                .Where(n => n is not null && n.StartsWith("OpaNet.", StringComparison.Ordinal))
                .Should().Equal(["OpaNet.Runtime"], because: $"{anchor.Assembly.GetName().Name} references Runtime only");
        }
    }

    private sealed class NoDnsResolver : IDnsResolver
    {
        public IReadOnlyList<IPAddress> Resolve(string host, CancellationToken cancellationToken) => [];
    }
}
