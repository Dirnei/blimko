using System.Diagnostics;
using Blimko.Core.Activity;
using Blimko.Core.Agent;

namespace Blimko.Core.Windows;

public sealed unsafe class ProcessTable : IProcessTable
{
    public ProcessEntry? Find(int id)
    {
        foreach (var p in Snapshot())
            if (p.Id == id) return Details(p.Id, p.Parent, p.Name);
        return null;
    }

    public static string? NameOf(int id)
    {
        foreach (var p in Snapshot())
            if (p.Id == id) return p.Name;
        return null;
    }

    internal static List<(int Id, int Parent, string Name)> Snapshot()
    {
        var result = new List<(int, int, string)>(400);
        var snapshot = Native.CreateToolhelp32Snapshot(2, 0);
        if (snapshot == -1) return result;
        try
        {
            var e = new Native.ProcessEntry32 { Size = (uint)sizeof(Native.ProcessEntry32) };
            for (var ok = Native.Process32FirstW(snapshot, &e); ok; ok = Native.Process32NextW(snapshot, &e))
                result.Add(((int)e.ProcessId, (int)e.ParentProcessId, new string(e.ExeFile)));
        }
        finally { Native.CloseHandle(snapshot); }
        return result;
    }

    private static ProcessEntry? Details(int id, int parent, string name)
    {
        var handle = Native.OpenProcess(Native.QueryLimitedInformation, false, (uint)id);
        if (handle == 0) return null;
        try
        {
            if (!Native.GetProcessTimes(handle, out var created, out _, out _, out _)) return null;
            return new(id, parent, name, DateTime.FromFileTimeUtc(created), CommandLine(handle)) { File = FileOf(handle) };
        }
        finally { Native.CloseHandle(handle); }
    }

    private static string? FileOf(nint handle)
    {
        var buffer = stackalloc char[1024];
        var size = 1024u;
        return Native.QueryFullProcessImageNameW(handle, 0, buffer, ref size) ? new string(buffer, 0, (int)size) : null;
    }

    private static string? CommandLine(nint handle)
    {
        Native.NtQueryInformationProcess(handle, Native.CommandLineInformation, null, 0, out var size);
        if (size is 0 or > 128 * 1024) return null;
        var buffer = new byte[size];
        fixed (byte* p = buffer)
        {
            if (Native.NtQueryInformationProcess(handle, Native.CommandLineInformation, p, size, out _) != 0) return null;
            var s = (Native.UnicodeString*)p;
            return new string(s->Buffer, 0, s->Length / 2);
        }
    }
}

/// <summary>pinentry, or Blimko's own program in its place, shows gpg-agent's PIN window. It only runs while the window is open.</summary>
public sealed class PinentryWindow : IPinWindow
{
    private static bool IsPinProgram(string name) =>
        name.StartsWith("pinentry", StringComparison.OrdinalIgnoreCase) || name.StartsWith(PinWindows.Program, StringComparison.OrdinalIgnoreCase);

    public int? Find()
    {
        var all = ProcessTable.Snapshot();
        foreach (var p in all.Where(p => IsPinProgram(p.Name)))
        {
            // Some versions of pinentry start another one, so gpg-agent may be its grandparent.
            var parent = p.Parent;
            for (var depth = 0; depth < 3; depth++)
            {
                var found = all.Find(x => x.Id == parent);
                if (found.Name is null) break;
                if (found.Name.StartsWith("gpg-agent", StringComparison.OrdinalIgnoreCase)) return p.Id;
                parent = found.Parent;
            }
        }
        return null;
    }

    public void Close(int process)
    {
        try
        {
            using var p = Process.GetProcessById(process);
            if (IsPinProgram(p.ProcessName)) p.Kill(); // Blimko's takes the original one, if that is open, with it
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { } // already closed
    }
}
