// -----------------------------------------------------------------------
// <copyright file="EngineAssemblies.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Syntax.Tests;

using System.Reflection;

/// <summary>
/// Loads the built engine assemblies (architecture.md 1.2) from the test output directory.
/// </summary>
internal static class EngineAssemblies
{
    public const string Syntax = "OpaNet.Syntax";
    public const string Compiler = "OpaNet.Compiler";
    public const string Runtime = "OpaNet.Runtime";
    public const string Bundles = "OpaNet.Bundles";
    public const string LanguageServer = "OpaNet.LanguageServer";
    public const string Facade = "OpaNet";

    public static readonly IReadOnlyList<string> All =
        [Syntax, Compiler, Runtime, Bundles, LanguageServer, Facade];

    public static Assembly Load(string name) => Assembly.Load(new AssemblyName(name));
}
