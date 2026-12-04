// -----------------------------------------------------------------------
// <copyright file="LayeringTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Syntax.Tests;

using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// Assembly-level layering rules from architecture.md 1.1 and C-26, checked on the built outputs.
/// </summary>
[TestClass]
public sealed class LayeringTests
{
    private static readonly string[] ForbiddenEnginePrefixes =
    [
        "OpenTelemetry",
        "Microsoft.AspNetCore",
        "Microsoft.Extensions.Logging",
        "Serilog",
        "NLog",
        "log4net",
    ];

    public static IEnumerable<object[]> CoreEngineAssemblyNames =>
        new[] { EngineAssemblies.Syntax, EngineAssemblies.Compiler, EngineAssemblies.Runtime, EngineAssemblies.Facade }
            .Select(n => new object[] { n });

    [TestMethod]
    public void LanguageServer_DoesNotReferenceRuntime()
    {
        var references = EngineAssemblies.Load(EngineAssemblies.LanguageServer)
            .GetReferencedAssemblies()
            .Select(r => r.Name);

        references.Should().NotContain(EngineAssemblies.Runtime);
    }

    [TestMethod]
    public void Syntax_ReferencesNoOtherOpaNetAssembly()
    {
        var references = EngineAssemblies.Load(EngineAssemblies.Syntax)
            .GetReferencedAssemblies()
            .Select(r => r.Name ?? string.Empty);

        references.Should().NotContain(n => n.StartsWith("OpaNet", StringComparison.Ordinal));
    }

    [TestMethod]
    [DynamicData(nameof(CoreEngineAssemblyNames))]
    public void EngineAssembly_ReferencesNoTelemetryWebOrLoggingAssembly(string assemblyName)
    {
        var offending = EngineAssemblies.Load(assemblyName)
            .GetReferencedAssemblies()
            .Select(r => r.Name ?? string.Empty)
            .Where(n => ForbiddenEnginePrefixes.Any(p => n.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        offending.Should().BeEmpty($"{assemblyName} must emit through System.Diagnostics only (C-26)");
    }
}
