namespace Blimko.Activity;

public sealed partial class ProcessTable
{
    private static List<(int, int, string)> LinuxSnapshot()
    {
        var result = new List<(int, int, string)>(400);
        foreach (var folder in Directory.EnumerateDirectories("/proc"))
            if (int.TryParse(Path.GetFileName(folder), out var id) && LinuxEntry(id) is { } e) result.Add((id, e.Parent, e.Name));
        return result;
    }

    /// <summary>Only the programs of the user can be stopped, and macOS lists no others.</summary>
    internal static bool IsMine(int id)
    {
        if (!OperatingSystem.IsLinux()) return true;
        try
        {
            // gpg-agent hides everything else in this folder, also from its user.
            var ids = File.ReadLines($"/proc/{id}/status").First(l => l.StartsWith("Uid:")).Split('\t', StringSplitOptions.RemoveEmptyEntries);
            return ids[1] == Unix.geteuid().ToString();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { return false; }
    }

    /// <summary>From /proc/id/stat. The name is in brackets and may contain some itself. A program that has ended but whose parent does not know yet does not count.</summary>
    private static (int Parent, string Name, long Started)? LinuxEntry(int id)
    {
        try
        {
            var stat = File.ReadAllText($"/proc/{id}/stat");
            int open = stat.IndexOf('('), close = stat.LastIndexOf(')');
            var rest = stat[(close + 2)..].Split(' ');
            return rest[0] is "Z" or "X" ? null : (int.Parse(rest[1]), stat[(open + 1)..close], long.Parse(rest[19]));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or ArgumentException or IndexOutOfRangeException) { return null; }
    }

    private static ProcessEntry? LinuxDetails(int id, int parent, string name)
    {
        if (LinuxEntry(id) is not { } entry) return null;
        string? command = null, file = null;
        try { command = Join(File.ReadAllText($"/proc/{id}/cmdline").TrimEnd('\0').Split('\0')); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        try { file = File.ResolveLinkTarget($"/proc/{id}/exe", returnFinalTarget: false)?.FullName; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        // Only compared with that of other programs, so it does not matter that it counts from the start of the PC.
        return new(id, parent, name, new DateTime(entry.Started * (TimeSpan.TicksPerSecond / 100), DateTimeKind.Utc), command) { File = file };
    }
}
