using System.Buffers.Binary;
using System.Diagnostics;
using Blimko.Activity;
using Blimko.Ssh;

namespace Blimko.Pin;

/// <summary>Looks for programs that ask gpg-agent for something without Blimko.</summary>
public static unsafe partial class GnuPgUse
{
    /// <summary>True also when it cannot be found out.</summary>
    /// <param name="agent">The process ID of gpg-agent.</param>
    public static bool ByOthers(int agent) => OperatingSystem.IsLinux() ? LinuxHasClient() : !OperatingSystem.IsWindows() || SharedMemory() is not { } names || names.Any(IsPageantRequest) || HasClient(agent);

    /// <summary>
    /// Programs such as plink and WinSCP put each request into shared memory with a name that PuTTY chose.
    /// Blimko's own requests have another name.
    /// </summary>
    internal static bool IsPageantRequest(string name) => name.Contains("PageantRequest", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// gpg, Kleopatra and all others talk to gpg-agent over TCP on this PC, because that is how GnuPG imitates
    /// Unix sockets in Windows. gpg-agent also checks its own socket and has connections to scdaemon.
    /// </summary>
    internal static bool HasClient(int agent)
    {
        uint size = 0;
        Native.GetExtendedTcpTable(null, ref size, false, 2, 5, 0);
        byte[] table;
        uint result;
        do
        {
            table = new byte[size += 4096]; // it can grow between the two calls
            fixed (byte* p = table) result = Native.GetExtendedTcpTable(p, ref size, false, 2, 5, 0);
        }
        while (result == 122);
        if (result != 0) return true;

        var rows = new List<(int State, int Port, int Peer, int Owner)>();
        for (var i = 0; i < BitConverter.ToInt32(table); i++)
        {
            var row = table.AsSpan(4 + 24 * i, 24);
            rows.Add((BitConverter.ToInt32(row), BinaryPrimitives.ReadUInt16BigEndian(row[8..]), BinaryPrimitives.ReadUInt16BigEndian(row[16..]), BitConverter.ToInt32(row[20..])));
        }
        const int Connected = 5;
        return rows.Any(r => r.State == Connected && r.Owner == agent
            && rows.FirstOrDefault(o => o.State == Connected && o.Port == r.Peer && o.Peer == r.Port).Owner is var other && other != agent
            && ProcessTable.NameOf(other)?.StartsWith("scdaemon", StringComparison.OrdinalIgnoreCase) != true);
    }

    /// <summary>The names of all shared memory in this Windows session, or null.</summary>
    internal static List<string>? SharedMemory()
    {
        var session = Process.GetCurrentProcess().SessionId;
        var path = session == 0 ? @"\BaseNamedObjects" : $@"\Sessions\{session}\BaseNamedObjects";
        nint folder;
        fixed (char* p = path)
        {
            var name = new Native.UnicodeString { Length = (ushort)(path.Length * 2), MaximumLength = (ushort)(path.Length * 2), Buffer = p };
            var attributes = new Native.ObjectAttributes { Length = (uint)sizeof(Native.ObjectAttributes), Name = &name };
            if (Native.NtOpenDirectoryObject(out folder, 1, &attributes) != 0) return null;
        }
        try
        {
            var result = new List<string>();
            var buffer = new byte[64 * 1024];
            uint position = 0;
            var first = true;
            fixed (byte* b = buffer)
                while (Native.NtQueryDirectoryObject(folder, b, (uint)buffer.Length, false, first, ref position, out _) is var status and (0 or 0x105))
                {
                    first = false;
                    for (var e = (Native.DirectoryEntry*)b; e->Name.Buffer is not null; e++)
                        if (Text(e->Type) == "Section") result.Add(Text(e->Name));
                    if (status == 0) break;
                }
            return result;
        }
        finally { Native.CloseHandle(folder); }
        static string Text(Native.UnicodeString s) => new(s.Buffer, 0, s.Length / 2);
    }
}
