// -----------------------------------------------------------------------
// <copyright file="Program.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Cli;

/// <summary>The <c>opanet</c> entry point: the real console and file system.</summary>
internal static class Program
{
    private static int Main(string[] args) => CliApp.Run(args, new SystemConsole(), new PhysicalFileSystemView());
}
