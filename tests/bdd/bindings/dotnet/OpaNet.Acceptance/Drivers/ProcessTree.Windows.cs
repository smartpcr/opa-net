// -----------------------------------------------------------------------
// <copyright file="ProcessTree.Windows.cs" company="Microsoft Corp.">
//     Copyright (c) Microsoft Corp. All rights reserved.
// </copyright>
// -----------------------------------------------------------------------

namespace OpaNet.Acceptance.Drivers;

using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;

/// <summary>
/// The Windows start: <see cref="Process.Start(ProcessStartInfo)"/> cannot create a process suspended, so the process is
/// created here with <c>CreateProcess</c> (<c>CREATE_SUSPENDED</c>), assigned to its job and only then resumed. The
/// command line, the environment block and the file lookup are those <see cref="Process.Start(ProcessStartInfo)"/>
/// would use.
/// </summary>
internal sealed partial class ProcessTree
{
    private const int PipeBuffer = 4096;

    // Process.Start makes the child's pipe ends inheritable and creates the process under this lock, so no other start
    // in this process can inherit them meanwhile; taking the same lock keeps that true for this start too.
    private static readonly object CreateProcessLock =
        typeof(Process).GetField("s_createProcessLock", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) ?? new object();

    [SupportedOSPlatform("windows")]
    private static ProcessTree StartContained(ProcessStartInfo info, Action<int>? created)
    {
        var job = JobHandle.Create();
        SafeFileHandle? stdinRead = null, stdinWrite = null, stdoutRead = null, stdoutWrite = null, stderrRead = null, stderrWrite = null;
        LaunchMethods.ProcessInformation launched;
        try
        {
            Pipe(out stdinRead, out stdinWrite);
            Pipe(out stdoutRead, out stdoutWrite);
            Pipe(out stderrRead, out stderrWrite);
            launched = CreateSuspended(info, stdinRead, stdoutWrite, stderrWrite);
        }
        catch
        {
            job.Dispose();
            stdinWrite?.Dispose();
            stdoutRead?.Dispose();
            stderrRead?.Dispose();
            throw;
        }
        finally
        {
            // The child holds its own copies of these ends.
            stdinRead?.Dispose();
            stdoutWrite?.Dispose();
            stderrWrite?.Dispose();
        }

        Process? process = null;
        try
        {
            process = Process.GetProcessById(launched.ProcessId);
            _ = process.Handle; // Opened now, so its exit code stays readable however soon it exits.
            created?.Invoke(launched.ProcessId);
            if (!NativeMethods.AssignProcessToJobObject(job, launched.Process))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"{info.FileName} could not join its job object");
            }

            if (LaunchMethods.ResumeThread(launched.Thread) == uint.MaxValue)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"{info.FileName} could not be resumed");
            }
        }
        catch
        {
            _ = LaunchMethods.TerminateProcess(launched.Process, 1);
            process?.Dispose();
            job.Dispose();
            stdinWrite.Dispose();
            stdoutRead.Dispose();
            stderrRead.Dispose();
            throw;
        }
        finally
        {
            _ = NativeMethods.CloseHandle(launched.Thread);
            _ = NativeMethods.CloseHandle(launched.Process);
        }

        return new ProcessTree(
            process,
            job,
            ownGroup: false,
            new FileStream(stdinWrite, FileAccess.Write, PipeBuffer, isAsync: false),
            Reader(stdoutRead),
            Reader(stderrRead));
    }

    private static StreamReader Reader(SafeFileHandle handle) =>
        new(new FileStream(handle, FileAccess.Read, PipeBuffer, isAsync: false), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), detectEncodingFromByteOrderMarks: true, PipeBuffer);

    [SupportedOSPlatform("windows")]
    private static void Pipe(out SafeFileHandle read, out SafeFileHandle write)
    {
        // Not inheritable: the child's end is made inheritable only while the process is created.
        if (!LaunchMethods.CreatePipe(out read, out write, IntPtr.Zero, 0))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "no pipe for the tool process");
        }
    }

    [SupportedOSPlatform("windows")]
    private static LaunchMethods.ProcessInformation CreateSuspended(ProcessStartInfo info, SafeFileHandle stdin, SafeFileHandle stdout, SafeFileHandle stderr)
    {
        var commandLine = CommandLine(info);
        var environment = Marshal.StringToHGlobalUni(EnvironmentBlock(info.Environment));
        var inherited = Marshal.AllocHGlobal(3 * IntPtr.Size);
        var attributes = IntPtr.Zero;
        var initialized = false;
        try
        {
            // Only the three pipe ends are inherited, whatever else in this process is inheritable.
            Marshal.WriteIntPtr(inherited, 0, stdin.DangerousGetHandle());
            Marshal.WriteIntPtr(inherited, IntPtr.Size, stdout.DangerousGetHandle());
            Marshal.WriteIntPtr(inherited, 2 * IntPtr.Size, stderr.DangerousGetHandle());
            var size = IntPtr.Zero;
            _ = LaunchMethods.InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
            attributes = Marshal.AllocHGlobal(size);
            initialized = LaunchMethods.InitializeProcThreadAttributeList(attributes, 1, 0, ref size);
            if (!initialized
                || !LaunchMethods.UpdateProcThreadAttribute(attributes, 0, LaunchMethods.ProcThreadAttributeHandleList, inherited, 3 * IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "no attribute list for the tool process");
            }

            var startup = new LaunchMethods.StartupInfoEx
            {
                Size = Marshal.SizeOf<LaunchMethods.StartupInfoEx>(),
                Flags = LaunchMethods.StartfUseStdHandles,
                StdInput = stdin.DangerousGetHandle(),
                StdOutput = stdout.DangerousGetHandle(),
                StdError = stderr.DangerousGetHandle(),
                AttributeList = attributes,
            };
            lock (CreateProcessLock)
            {
                Inheritable(true, stdin, stdout, stderr);
                try
                {
                    if (!LaunchMethods.CreateProcess(
                        null,
                        commandLine,
                        IntPtr.Zero,
                        IntPtr.Zero,
                        inheritHandles: true,
                        LaunchMethods.CreateSuspended | LaunchMethods.CreateUnicodeEnvironment | LaunchMethods.CreateNoWindow | LaunchMethods.ExtendedStartupInfoPresent,
                        environment,
                        string.IsNullOrEmpty(info.WorkingDirectory) ? null : info.WorkingDirectory,
                        ref startup,
                        out var launched))
                    {
                        throw new Win32Exception(Marshal.GetLastWin32Error(), $"{info.FileName} did not start");
                    }

                    return launched;
                }
                finally
                {
                    Inheritable(false, stdin, stdout, stderr);
                }
            }
        }
        finally
        {
            if (initialized)
            {
                LaunchMethods.DeleteProcThreadAttributeList(attributes);
            }

            Marshal.FreeHGlobal(attributes);
            Marshal.FreeHGlobal(inherited);
            Marshal.FreeHGlobal(environment);
            GC.KeepAlive(stdin);
            GC.KeepAlive(stdout);
            GC.KeepAlive(stderr);
        }
    }

    [SupportedOSPlatform("windows")]
    private static void Inheritable(bool inheritable, params SafeFileHandle[] handles)
    {
        foreach (var handle in handles)
        {
            if (!LaunchMethods.SetHandleInformation(handle, LaunchMethods.HandleFlagInherit, inheritable ? LaunchMethods.HandleFlagInherit : 0) && inheritable)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "the tool process's pipe cannot be inherited");
            }
        }
    }

    // As Process.Start builds it: the quoted file name (CreateProcess looks it up), then each argument quoted the way
    // CommandLineToArgvW splits it back.
    private static StringBuilder CommandLine(ProcessStartInfo info)
    {
        var fileName = info.FileName.Trim();
        var quoted = fileName.Length > 1 && fileName[0] == '"' && fileName[^1] == '"';
        var line = new StringBuilder(quoted ? fileName : $"\"{fileName}\"");
        foreach (var argument in info.ArgumentList)
        {
            line.Append(' ');
            AppendArgument(line, argument);
        }

        return line;
    }

    private static void AppendArgument(StringBuilder line, string argument)
    {
        if (argument.Length != 0 && !argument.Any(c => char.IsWhiteSpace(c) || c == '"'))
        {
            line.Append(argument);
            return;
        }

        line.Append('"');
        var index = 0;
        while (index < argument.Length)
        {
            var c = argument[index++];
            if (c == '\\')
            {
                var backslashes = 1;
                while (index < argument.Length && argument[index] == '\\')
                {
                    index++;
                    backslashes++;
                }

                if (index == argument.Length)
                {
                    line.Append('\\', backslashes * 2);
                }
                else if (argument[index] == '"')
                {
                    line.Append('\\', (backslashes * 2) + 1).Append('"');
                    index++;
                }
                else
                {
                    line.Append('\\', backslashes);
                }

                continue;
            }

            if (c == '"')
            {
                line.Append('\\');
            }

            line.Append(c);
        }

        line.Append('"');
    }

    // name=value\0 ... \0, sorted as Windows expects; StringToHGlobalUni adds the final terminator.
    private static string EnvironmentBlock(IDictionary<string, string?> environment)
    {
        var block = new StringBuilder();
        foreach (var name in environment.Keys.Order(StringComparer.OrdinalIgnoreCase))
        {
            block.Append(name).Append('=').Append(environment[name]).Append('\0');
        }

        return block.Append('\0').ToString();
    }

    private static class LaunchMethods
    {
        public const uint CreateSuspended = 0x00000004;
        public const uint CreateUnicodeEnvironment = 0x00000400;
        public const uint CreateNoWindow = 0x08000000;
        public const uint ExtendedStartupInfoPresent = 0x00080000;
        public const int StartfUseStdHandles = 0x00000100;
        public const uint HandleFlagInherit = 0x00000001;
        public static readonly IntPtr ProcThreadAttributeHandleList = 0x00020002;

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, IntPtr attributes, int size);

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetHandleInformation(SafeFileHandle handle, uint mask, uint flags);

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attribute, IntPtr value, IntPtr size, IntPtr previous, IntPtr returnSize);

        [DllImport("kernel32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern void DeleteProcThreadAttributeList(IntPtr list);

        [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", SetLastError = true, CharSet = CharSet.Unicode)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CreateProcess(
            string? applicationName,
            StringBuilder commandLine,
            IntPtr processAttributes,
            IntPtr threadAttributes,
            [MarshalAs(UnmanagedType.Bool)] bool inheritHandles,
            uint creationFlags,
            IntPtr environment,
            string? currentDirectory,
            ref StartupInfoEx startupInfo,
            out ProcessInformation processInformation);

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern uint ResumeThread(IntPtr thread);

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool TerminateProcess(IntPtr process, uint exitCode);

        // STARTUPINFOEXW.
        [StructLayout(LayoutKind.Sequential)]
        public struct StartupInfoEx
        {
            public int Size;
            public IntPtr Reserved;
            public IntPtr Desktop;
            public IntPtr Title;
            public int X;
            public int Y;
            public int XSize;
            public int YSize;
            public int XCountChars;
            public int YCountChars;
            public int FillAttribute;
            public int Flags;
            public short ShowWindow;
            public short Reserved2Size;
            public IntPtr Reserved2;
            public IntPtr StdInput;
            public IntPtr StdOutput;
            public IntPtr StdError;
            public IntPtr AttributeList;
        }

        // PROCESS_INFORMATION.
        [StructLayout(LayoutKind.Sequential)]
        public struct ProcessInformation
        {
            public IntPtr Process;
            public IntPtr Thread;
            public int ProcessId;
            public int ThreadId;
        }
    }
}
