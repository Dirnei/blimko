using Blimko.Repair;

namespace Blimko.Pin;

public static partial class GnuPgUse
{
    private static bool LinuxHasClient() =>
        new GnuPg(GnuPg.FindBin(), _ => { }).Folder("socketdir") is not { } folder || LinuxHasClient(File.ReadLines("/proc/net/unix"), folder);

    /// <summary>Linux lists every connection with the path of the socket. One to the SSH socket is Blimko's own.</summary>
    internal static bool LinuxHasClient(IEnumerable<string> table, string folder)
    {
        const string Connected = "03";
        var ssh = 0;
        foreach (var line in table)
        {
            var p = line.Split(' ', 8, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 8 || p[5] != Connected || !p[7].StartsWith(folder + "/S.gpg-agent", StringComparison.Ordinal)) continue;
            if (!p[7].EndsWith(".ssh") || ++ssh > 1) return true;
        }
        return false;
    }
}
