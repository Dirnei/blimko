using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Blimko;

/// <summary>Calls that Linux and macOS have in common.</summary>
internal static unsafe partial class Unix
{
    [LibraryImport("libc")] public static partial uint geteuid();
    [LibraryImport("libc", SetLastError = true)] private static partial int getsockopt(nint socket, int level, int name, void* value, int* size);

    /// <summary>.NET keeps variables of its own, but the libraries for windows only see these.</summary>
    [LibraryImport("libc", StringMarshalling = StringMarshalling.Utf8)] public static partial int setenv(string name, string value, int replace);
    [LibraryImport("libc", StringMarshalling = StringMarshalling.Utf8)] private static partial nint getenv(string name);
    public static string? Variable(string name) => Marshal.PtrToStringUTF8(getenv(name));

    /// <summary>The process at the other end of a pipe, or 0.</summary>
    public static int ClientOf(SafePipeHandle pipe)
    {
        var answer = stackalloc int[3]; // Linux: process, user, group. macOS: process
        var size = OperatingSystem.IsLinux() ? 12 : 4;
        var ok = getsockopt((nint)pipe.DangerousGetHandle(), OperatingSystem.IsLinux() ? 1 : 0, OperatingSystem.IsLinux() ? 17 : 2, answer, &size) == 0;
        return ok ? answer[0] : 0;
    }

    /// <summary>Holds a lock until the process ends, even when it is killed. Returns null when another process has it.</summary>
    public static FileStream? Claim(string file)
    {
        Here.CreateFolder(Path.GetDirectoryName(file)!);
        try { return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { return null; }
    }
}
