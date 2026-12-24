using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Blimko.Core.Windows;

internal static unsafe partial class Native
{
    [LibraryImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint process);

    [LibraryImport("user32", StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint FindWindowExW(nint parent, nint after, string? className, string? title);

    [LibraryImport("user32")]
    public static partial uint GetWindowThreadProcessId(nint window, out uint process);

    [StructLayout(LayoutKind.Sequential)]
    public struct CopyData { public nuint Kind; public uint Size; public void* Data; }

    [LibraryImport("user32", SetLastError = true)]
    public static partial nint SendMessageW(nint window, uint message, nint w, CopyData* data);

    public const uint WmCopyData = 0x4A;

    [LibraryImport("kernel32", SetLastError = true)]
    public static partial nint CreateToolhelp32Snapshot(uint flags, uint process);

    [StructLayout(LayoutKind.Sequential)]
    public struct ProcessEntry32
    {
        public uint Size, Usage, ProcessId;
        public nuint HeapId;
        public uint ModuleId, Threads, ParentProcessId;
        public int Priority;
        public uint Flags;
        public fixed char ExeFile[260];
    }

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool Process32FirstW(nint snapshot, ProcessEntry32* entry);

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool Process32NextW(nint snapshot, ProcessEntry32* entry);

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseHandle(nint handle);

    [LibraryImport("kernel32", SetLastError = true)]
    public static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint process);

    public const uint QueryLimitedInformation = 0x1000;

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetProcessTimes(nint process, out long created, out long exited, out long kernel, out long user);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool QueryFullProcessImageNameW(nint process, uint flags, char* name, ref uint size);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AllowSetForegroundWindow(uint process);

    public const int ExtendedLimits = 9;
    public const uint KillOnJobClose = 0x2000;

    /// <summary>JOBOBJECT_EXTENDED_LIMIT_INFORMATION; only the flags are used.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct JobLimits
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public nuint MinWorkingSet, MaxWorkingSet;
        public uint ActiveProcesses;
        public nuint Affinity;
        public uint Priority, Scheduling;
        public fixed ulong IoCounters[6];
        public nuint ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }

    [LibraryImport("kernel32.dll")]
    public static partial nint CreateJobObjectW(nint attributes, nint name);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetInformationJobObject(nint job, int kind, void* data, uint size);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AssignProcessToJobObject(nint job, nint process);

    [StructLayout(LayoutKind.Sequential)]
    public struct ObjectAttributes { public uint Length; public nint Root; public UnicodeString* Name; public uint Attributes; public nint Security, Quality; }

    [StructLayout(LayoutKind.Sequential)]
    public struct DirectoryEntry { public UnicodeString Name, Type; }

    [LibraryImport("ntdll.dll")]
    public static partial int NtOpenDirectoryObject(out nint handle, uint access, ObjectAttributes* attributes);

    [LibraryImport("ntdll.dll")]
    public static partial int NtQueryDirectoryObject(nint handle, void* buffer, uint size, [MarshalAs(UnmanagedType.U1)] bool single, [MarshalAs(UnmanagedType.U1)] bool restart, ref uint position, out uint written);

    [LibraryImport("iphlpapi.dll")]
    public static partial uint GetExtendedTcpTable(byte* table, ref uint size, [MarshalAs(UnmanagedType.Bool)] bool sorted, uint family, int kind, uint reserved);

    [LibraryImport("kernel32.dll")]
    public static partial uint GetShortPathNameW(char* path, char* result, uint size);

    [StructLayout(LayoutKind.Sequential)]
    public struct UnicodeString { public ushort Length, MaximumLength; public char* Buffer; }

    [LibraryImport("ntdll")]
    public static partial int NtQueryInformationProcess(nint process, int kind, void* data, uint size, out uint needed);

    public const int CommandLineInformation = 60;

    [LibraryImport("winscard")]
    public static partial int SCardEstablishContext(uint scope, nint a, nint b, out nint context);

    [LibraryImport("winscard")]
    public static partial int SCardReleaseContext(nint context);

    [LibraryImport("winscard")]
    public static partial int SCardListReadersW(nint context, char* groups, char* readers, ref int length);

    [StructLayout(LayoutKind.Sequential)]
    public struct ReaderState { public char* Reader; public nint User; public uint Current, Event, AtrLength; public fixed byte Atr[36]; }

    [LibraryImport("winscard")]
    public static partial int SCardGetStatusChangeW(nint context, uint timeout, ReaderState* states, int count);

    [LibraryImport("advapi32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetTokenInformation(nint token, int kind, void* data, int size, out int needed);

    [LibraryImport("user32", StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint SendMessageTimeoutW(nint window, uint message, nint w, string l, uint flags, uint timeout, out nint result);
}
