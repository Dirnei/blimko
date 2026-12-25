using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using System.Text;
using Blimko.Activity;
using Blimko.Repair;

namespace Blimko.Ssh;

/// <summary>
/// Talks to gpg-agent the way PuTTY talks to Pageant: the request lies in shared memory, a WM_COPYDATA
/// message carries the name of that memory, and the reply replaces the request.
/// </summary>
public sealed class PageantWindow : IAgentWindow
{
    private const uint Magic = 0x804e50ba;
    private const int MapSize = 64 * 1024; // more than any gpg-agent writes

    public bool Exists => Find().Window != 0;

    /// <summary>The process ID of the running gpg-agent, or null.</summary>
    public static int? AgentProcess => Find() is { Window: not 0 } f ? f.Process : null;

    public unsafe byte[] Query(byte[] message)
    {
        var (window, _) = Find();
        if (window == 0) throw new AgentNotFoundException();

        var name = "BlimkoRequest-" + Guid.NewGuid().ToString("N");
        using var map = MemoryMappedFile.CreateNew(name, MapSize);
        using var view = map.CreateViewAccessor();
        view.WriteArray(0, message, 0, message.Length);

        nint ok;
        fixed (byte* text = Encoding.ASCII.GetBytes(name + "\0"))
        {
            var data = new Native.CopyData { Kind = Magic, Size = (uint)name.Length + 1, Data = text };
            ok = Native.SendMessageW(window, Native.WmCopyData, 0, &data);
        }
        if (ok == 0) throw new IOException("gpg-agent did not accept the request.");

        var header = new byte[4];
        view.ReadArray(0, header, 0, 4);
        var length = BinaryPrimitives.ReadUInt32BigEndian(header);
        if (length is 0 or > MapSize - 4) throw new IOException("gpg-agent sent a broken answer.");
        var reply = new byte[4 + length];
        view.ReadArray(0, reply, 0, reply.Length);
        return reply;
    }

    /// <summary>PuTTY's Pageant uses the same window name, so the process has to be gpg-agent.</summary>
    private static (nint Window, int Process) Find()
    {
        for (nint w = 0; (w = Native.FindWindowExW(0, w, "Pageant", "Pageant")) != 0;)
        {
            Native.GetWindowThreadProcessId(w, out var id);
            if (ProcessTable.NameOf((int)id) is { } n && n.StartsWith("gpg-agent", StringComparison.OrdinalIgnoreCase)) return (w, (int)id);
        }
        return (0, 0);
    }
}
