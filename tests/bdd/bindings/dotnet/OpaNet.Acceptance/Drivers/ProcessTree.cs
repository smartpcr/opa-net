// -----------------------------------------------------------------------
// <copyright file="ProcessTree.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

/// <summary>
/// A started process and everything it spawns, owned so that <see cref="Kill"/> reaches descendants that outlive the
/// process itself, which <see cref="Process.Kill(bool)"/> cannot do: once the parent has exited there is no tree left to
/// walk. Ownership is in place before the process runs any of its own code, so nothing it spawns escapes it. On Windows
/// the process is created suspended, assigned to a kill-on-close job object and only then resumed; its descendants join
/// the job as they are created. On Linux it is started through <c>setsid</c>, which makes it lead a new process group
/// before it execs the tool; its descendants inherit the group, which outlives it. Elsewhere, or without
/// <c>setsid</c>, only the live tree is reached.
/// </summary>
internal sealed partial class ProcessTree : IDisposable
{
    private const int SigKill = 9;

    private static readonly string? Setsid = OperatingSystem.IsLinux()
        ? new[] { "/usr/bin/setsid", "/bin/setsid" }.FirstOrDefault(File.Exists)
        : null;

    private readonly JobHandle? job;
    private readonly bool ownGroup;

    private ProcessTree(Process process, JobHandle? job, bool ownGroup, Stream input, StreamReader output, StreamReader error)
    {
        this.Process = process;
        this.job = job;
        this.ownGroup = ownGroup;
        this.Input = input;
        this.Output = output;
        this.Error = error;
    }

    /// <summary>Gets the started process.</summary>
    public Process Process { get; }

    /// <summary>Gets its standard input.</summary>
    public Stream Input { get; }

    /// <summary>Gets its standard output.</summary>
    public StreamReader Output { get; }

    /// <summary>Gets its standard error.</summary>
    public StreamReader Error { get; }

    /// <summary>Starts <paramref name="info"/>, with all three streams redirected, as the root of an owned tree.</summary>
    /// <param name="info">The process; on Linux its file name is moved behind <c>setsid</c>.</param>
    /// <param name="created">
    /// Told the process id once the process exists; on Windows the process has not run yet and is not yet in its job.
    /// </param>
    /// <returns>The tree.</returns>
    public static ProcessTree Start(ProcessStartInfo info, Action<int>? created = null)
    {
        ArgumentNullException.ThrowIfNull(info);
        if (OperatingSystem.IsWindows())
        {
            return StartContained(info, created);
        }

        var original = info.FileName;
        var ownGroup = Setsid is not null;
        if (ownGroup)
        {
            // setsid execs the tool in place (a child .NET starts never leads a process group, so it does not fork):
            // the pid is the tool's and is also the id of its new process group.
            info.ArgumentList.Insert(0, Resolve(original));
            info.FileName = Setsid!;
        }

        var process = Process.Start(info) ?? throw new InvalidOperationException($"{original} did not start");
        created?.Invoke(process.Id);
        return new ProcessTree(process, null, ownGroup, process.StandardInput.BaseStream, process.StandardOutput, process.StandardError);
    }

    /// <summary>Kills the process and every descendant still in its job or process group.</summary>
    /// <returns><see langword="true"/> when anything was still running.</returns>
    public bool Kill()
    {
        var killed = false;
        if (this.job is not null)
        {
            killed = this.job.Terminate();
        }
        else if (this.ownGroup)
        {
            killed = KillGroup(this.Process.Id);
        }

        return KillLiveTree(this.Process) || killed;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        // Closing a kill-on-close job ends anything of the tree still running.
        this.job?.Dispose();
        this.Input.Dispose();
        this.Output.Dispose();
        this.Error.Dispose();
        this.Process.Dispose();
    }

    // Where Process.Start would have found it (this process's directory and PATH), not where setsid would look (the
    // child's working directory and PATH).
    private static string Resolve(string fileName)
    {
        if (Path.IsPathRooted(fileName) || fileName.Contains('/', StringComparison.Ordinal))
        {
            return Path.GetFullPath(fileName);
        }

        var directories = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Prepend(AppContext.BaseDirectory);
        return directories.Select(directory => Path.Combine(directory, fileName)).FirstOrDefault(File.Exists) ?? fileName;
    }

    private static bool KillGroup(int processGroup)
    {
        try
        {
            return NativeMethods.Kill(-processGroup, SigKill) == 0;
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    private static bool KillLiveTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                return true;
            }
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // It exited between the check and the kill.
        }

        return false;
    }

    private static class NativeMethods
    {
        public const int JobObjectBasicAccountingInformation = 1;
        public const int JobObjectExtendedLimitInformation = 9;
        public const uint JobObjectLimitKillOnJobClose = 0x2000;

        [DllImport("libc", EntryPoint = "kill", SetLastError = true)]
        public static extern int Kill(int pid, int signal);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern JobHandle CreateJobObject(IntPtr attributes, string? name);

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetInformationJobObject(JobHandle job, int infoClass, ref ExtendedLimitInformation info, int length);

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool QueryInformationJobObject(JobHandle job, int infoClass, out BasicAccountingInformation info, int length, IntPtr returnLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool AssignProcessToJobObject(JobHandle job, IntPtr process);

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool TerminateJobObject(JobHandle job, uint exitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseHandle(IntPtr handle);
    }

    // JOBOBJECT_EXTENDED_LIMIT_INFORMATION (JOBOBJECT_BASIC_LIMIT_INFORMATION, IO_COUNTERS, four SIZE_T).
    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    // JOBOBJECT_BASIC_ACCOUNTING_INFORMATION.
    [StructLayout(LayoutKind.Sequential)]
    private struct BasicAccountingInformation
    {
        public long TotalUserTime;
        public long TotalKernelTime;
        public long ThisPeriodTotalUserTime;
        public long ThisPeriodTotalKernelTime;
        public uint TotalPageFaultCount;
        public uint TotalProcesses;
        public uint ActiveProcesses;
        public uint TotalTerminatedProcesses;
    }

    private sealed class JobHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public JobHandle()
            : base(ownsHandle: true)
        {
        }

        // An empty kill-on-close job.
        public static JobHandle Create()
        {
            var job = NativeMethods.CreateJobObject(IntPtr.Zero, null);
            var limits = new ExtendedLimitInformation { LimitFlags = NativeMethods.JobObjectLimitKillOnJobClose };
            if (job.IsInvalid
                || !NativeMethods.SetInformationJobObject(job, NativeMethods.JobObjectExtendedLimitInformation, ref limits, Marshal.SizeOf<ExtendedLimitInformation>()))
            {
                var error = new Win32Exception(Marshal.GetLastWin32Error(), "no kill-on-close job object for the tool process");
                job.Dispose();
                throw error;
            }

            return job;
        }

        // True when the job still had a running process.
        public bool Terminate()
        {
            var active = !NativeMethods.QueryInformationJobObject(this, NativeMethods.JobObjectBasicAccountingInformation, out var accounting, Marshal.SizeOf<BasicAccountingInformation>(), IntPtr.Zero)
                || accounting.ActiveProcesses > 0;
            return NativeMethods.TerminateJobObject(this, 1) && active;
        }

        protected override bool ReleaseHandle() => NativeMethods.CloseHandle(this.handle);
    }
}
