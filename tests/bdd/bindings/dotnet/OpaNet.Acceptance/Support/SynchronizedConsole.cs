// -----------------------------------------------------------------------
// <copyright file="SynchronizedConsole.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Support;

using System.Text;

/// <summary>
/// A thread-safe console a background <c>cli.start</c> run writes to while <c>cli.output</c> reads it (architecture
/// 4.4). It has the member shape of the product's <c>IConsole</c> (<see cref="Out"/>, <see cref="Error"/>, <c>\n</c>
/// line endings, as <c>StringConsole</c>); the product load context adapts it one to one, because this assembly cannot
/// reference <c>OpaNet.Cli</c>. A reader waits for output on <see cref="Changed"/>, never on a sleep.
/// </summary>
public sealed class SynchronizedConsole
{
    private readonly object gate = new();
    private readonly StringBuilder stdout = new();
    private readonly StringBuilder stderr = new();
    private TaskCompletionSource changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Initializes a new instance of the <see cref="SynchronizedConsole"/> class.</summary>
    public SynchronizedConsole()
    {
        this.Out = new Writer(this, this.stdout) { NewLine = "\n" };
        this.Error = new Writer(this, this.stderr) { NewLine = "\n" };
    }

    /// <summary>Gets standard output; every write is visible to <see cref="Stdout"/> at once.</summary>
    public TextWriter Out { get; }

    /// <summary>Gets standard error; every write is visible to <see cref="Stderr"/> at once.</summary>
    public TextWriter Error { get; }

    /// <summary>Gets everything written to standard output so far.</summary>
    public string Stdout
    {
        get
        {
            lock (this.gate)
            {
                return this.stdout.ToString();
            }
        }
    }

    /// <summary>Gets everything written to standard error so far.</summary>
    public string Stderr
    {
        get
        {
            lock (this.gate)
            {
                return this.stderr.ToString();
            }
        }
    }

    /// <summary>
    /// Gets a task that completes at the next write. Take it before reading the output, so a write between the read
    /// and the wait is never missed.
    /// </summary>
    public Task Changed
    {
        get
        {
            lock (this.gate)
            {
                return this.changed.Task;
            }
        }
    }

    /// <summary>Returns standard output and error as one consistent snapshot.</summary>
    public (string Stdout, string Stderr) Snapshot()
    {
        lock (this.gate)
        {
            return (this.stdout.ToString(), this.stderr.ToString());
        }
    }

    private void Append(StringBuilder target, ReadOnlySpan<char> text)
    {
        if (text.IsEmpty)
        {
            return;
        }

        TaskCompletionSource signal;
        lock (this.gate)
        {
            target.Append(text);
            signal = this.changed;
            this.changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        signal.TrySetResult();
    }

    private sealed class Writer(SynchronizedConsole owner, StringBuilder target) : TextWriter
    {
        public override Encoding Encoding { get; } = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public override void Write(char value) => owner.Append(target, [value]);

        public override void Write(string? value) => owner.Append(target, value);

        public override void Write(char[] buffer, int index, int count) => owner.Append(target, buffer.AsSpan(index, count));

        public override void Write(ReadOnlySpan<char> buffer) => owner.Append(target, buffer);

        public override void WriteLine(string? value) => owner.Append(target, value + "\n");

        public override void WriteLine() => owner.Append(target, "\n");
    }
}
