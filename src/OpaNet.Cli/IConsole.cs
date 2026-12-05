// -----------------------------------------------------------------------
// <copyright file="IConsole.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Rego.Cli;

using System.Text;

/// <summary>The standard output and error streams the CLI writes to.</summary>
public interface IConsole
{
    /// <summary>Gets standard output.</summary>
    TextWriter Out { get; }

    /// <summary>Gets standard error.</summary>
    TextWriter Error { get; }
}

/// <summary>The process console. Output is UTF-8 without a byte order mark and uses <c>\n</c> line endings, as <c>opa</c> does.</summary>
public sealed class SystemConsole : IConsole
{
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Initializes a new instance of the <see cref="SystemConsole"/> class.</summary>
    public SystemConsole()
    {
        this.Out = new StreamWriter(Console.OpenStandardOutput(), Utf8) { AutoFlush = true, NewLine = "\n" };
        this.Error = new StreamWriter(Console.OpenStandardError(), Utf8) { AutoFlush = true, NewLine = "\n" };
    }

    /// <inheritdoc/>
    public TextWriter Out { get; }

    /// <inheritdoc/>
    public TextWriter Error { get; }
}

/// <summary>A console that captures output in memory (tests and embedders).</summary>
public sealed class StringConsole : IConsole
{
    private readonly StringWriter output = new() { NewLine = "\n" };
    private readonly StringWriter error = new() { NewLine = "\n" };

    /// <inheritdoc/>
    public TextWriter Out => this.output;

    /// <inheritdoc/>
    public TextWriter Error => this.error;

    /// <summary>Gets everything written to standard output.</summary>
    public string StdOut => this.output.ToString();

    /// <summary>Gets everything written to standard error.</summary>
    public string StdErr => this.error.ToString();
}
