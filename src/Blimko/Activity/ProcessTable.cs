namespace Blimko.Activity;

/// <summary>The programs that run on this PC.</summary>
public sealed partial class ProcessTable : IProcessTable
{
    public ProcessEntry? Find(int id)
    {
        foreach (var p in Snapshot())
            if (p.Id == id) return OperatingSystem.IsWindows() ? WindowsDetails(p.Id, p.Parent, p.Name) : OperatingSystem.IsMacOS() ? MacDetails(p.Id, p.Parent, p.Name) : LinuxDetails(p.Id, p.Parent, p.Name);
        return null;
    }

    public static string? NameOf(int id)
    {
        if (OperatingSystem.IsLinux()) return LinuxEntry(id)?.Name;
        foreach (var p in Snapshot())
            if (p.Id == id) return p.Name;
        return null;
    }

    internal static List<(int Id, int Parent, string Name)> Snapshot() =>
        OperatingSystem.IsWindows() ? WindowsSnapshot() : OperatingSystem.IsMacOS() ? MacSnapshot() : LinuxSnapshot();

    /// <summary>One line from the arguments of a program. Those with spaces are quoted, as Windows does it.</summary>
    private static string Join(IEnumerable<string> arguments) => string.Join(' ', arguments.Select(a => a.Contains(' ') ? $"\"{a}\"" : a));
}
