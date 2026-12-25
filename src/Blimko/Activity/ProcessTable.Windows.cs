namespace Blimko.Activity;

public sealed unsafe partial class ProcessTable
{
    private static List<(int, int, string)> WindowsSnapshot()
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

    private static ProcessEntry? WindowsDetails(int id, int parent, string name)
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
