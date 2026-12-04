// -----------------------------------------------------------------------
// <copyright file="TargetFrameworkTests.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Syntax.Tests;

using System.Reflection;
using System.Runtime.Versioning;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// Every OpaNet engine assembly targets net10.0 only (D2, C-20).
/// </summary>
[TestClass]
public sealed class TargetFrameworkTests
{
    private const string Net10 = ".NETCoreApp,Version=v10.0";

    public static IEnumerable<object[]> EngineAssemblyNames => EngineAssemblies.All.Select(n => new object[] { n });

    [TestMethod]
    [DynamicData(nameof(EngineAssemblyNames))]
    public void EngineAssembly_TargetsNet10(string assemblyName)
    {
        var assembly = EngineAssemblies.Load(assemblyName);

        var framework = assembly.GetCustomAttribute<TargetFrameworkAttribute>();

        framework.Should().NotBeNull($"{assemblyName} must carry a TargetFrameworkAttribute");
        framework!.FrameworkName.Should().Be(Net10);
        framework.FrameworkName.Should().NotStartWith(".NETFramework");
    }

    [TestMethod]
    public void EveryOpaNetAssemblyInOutput_TargetsNet10()
    {
        var files = Directory.GetFiles(AppContext.BaseDirectory, "OpaNet*.dll");
        files.Select(Path.GetFileNameWithoutExtension).Should().Contain(EngineAssemblies.All);

        foreach (var file in files)
        {
            var assembly = Assembly.LoadFrom(file);
            var framework = assembly.GetCustomAttribute<TargetFrameworkAttribute>();
            framework.Should().NotBeNull($"{Path.GetFileName(file)} must carry a TargetFrameworkAttribute");
            framework!.FrameworkName.Should().Be(Net10, $"{Path.GetFileName(file)} must target net10.0 only");
        }
    }
}
