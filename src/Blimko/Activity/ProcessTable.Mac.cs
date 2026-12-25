using System.Runtime.InteropServices;
using System.Text;

namespace Blimko.Activity;

public sealed unsafe partial class ProcessTable
{
    [LibraryImport("libproc")] private static partial int proc_listallpids(int* buffer, int bytes);
    [LibraryImport("libproc")] private static partial int proc_pidinfo(int process, int kind, ulong argument, void* buffer, int bytes);
    [LibraryImport("libproc")] private static partial int proc_pidpath(int process, byte* buffer, uint bytes);
    [LibraryImport("libc")] private static partial int sysctl(int* name, uint length, void* old, nuint* oldBytes, void* fresh, nuint freshBytes);

    private static List<(int, int, string)> MacSnapshot()
    {
        var ids = new int[proc_listallpids(null, 0) + 50];
        int count;
        fixed (int* p = ids) count = proc_listallpids(p, ids.Length * sizeof(int));
        var result = new List<(int, int, string)>(ids.Length);
        foreach (var id in ids.AsSpan(0, Math.Clamp(count, 0, ids.Length)))
            if (MacEntry(id) is { } e) result.Add((id, e.Parent, e.Name));
        return result;
    }

    /// <summary>From struct proc_bsdinfo. Only the own programs can be read.</summary>
    private static (int Parent, string Name, long Started)? MacEntry(int id)
    {
        const int Size = 136;
        var b = stackalloc byte[Size];
        if (proc_pidinfo(id, 3, 0, b, Size) != Size) return null;
        static string Text(byte* from, int length) => Encoding.UTF8.GetString(new ReadOnlySpan<byte>(from, length)).Split('\0')[0];
        var name = Text(b + 64, 32);
        return *(uint*)(b + 4) == 5 ? null /* has ended */ : (*(int*)(b + 16), name == "" ? Text(b + 48, 16) : name, *(long*)(b + 120) * 1_000_000 + *(long*)(b + 128));
    }

    private static ProcessEntry? MacDetails(int id, int parent, string name)
    {
        if (MacEntry(id) is not { } entry) return null;
        var path = stackalloc byte[4096];
        var length = proc_pidpath(id, path, 4096);
        return new(id, parent, name, DateTime.UnixEpoch.AddMicroseconds(entry.Started), MacCommandLine(id)) { File = length > 0 ? Encoding.UTF8.GetString(path, length) : null };
    }

    /// <summary>The number of arguments, the path of the program, zeros, and then the arguments.</summary>
    private static string? MacCommandLine(int id)
    {
        var name = stackalloc int[] { 1, 49, id };
        nuint size = 0;
        if (sysctl(name, 3, null, &size, null, 0) != 0 || size is < 4 or > 1024 * 1024) return null;
        var data = new byte[size];
        fixed (byte* p = data) if (sysctl(name, 3, p, &size, null, 0) != 0) return null;
        var count = BitConverter.ToInt32(data);
        var rest = data.AsSpan(4, (int)size - 4);
        rest = rest[Math.Max(0, rest.IndexOf((byte)0))..].TrimStart((byte)0);
        return Join(Encoding.UTF8.GetString(rest).Split('\0').Take(count));
    }
}
