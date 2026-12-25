using Blimko.Pin;

namespace Blimko.Repair;

public sealed partial class GnuPg
{
    private static readonly string[] Display = ["DISPLAY", "WAYLAND_DISPLAY", "XAUTHORITY"];

    /// <summary>
    /// gpg-agent opens its prompts for SSH on the display it was told last. It may have been started before the desktop, and
    /// then it knows none. The app calls this, because it runs on the desktop.
    /// </summary>
    public void UseThisDesktop()
    {
        if (!OperatingSystem.IsLinux()) return;
        var mine = Display.Where(n => Environment.GetEnvironmentVariable(n) is { Length: > 0 }).ToArray();
        if (mine.Length == 0) return;
        // Most desktops do this themselves. The bridge and gpg-agent are started by systemd.
        var known = DesktopOfUser();
        if (mine.Any(n => known.GetValueOrDefault(n) != Environment.GetEnvironmentVariable(n))) Tool.Run("systemctl", ["--user", "import-environment", .. mine]);
        if (AgentProcess is not null) Run("gpg-connect-agent", "--no-autostart", "updatestartuptty", "/bye");
    }

    /// <summary>The display that systemd knows. The own environment of the bridge can be older than the desktop.</summary>
    private static Dictionary<string, string> DesktopOfUser()
    {
        if (!OperatingSystem.IsLinux()) return [];
        var r = Tool.Run("systemctl", ["--user", "show-environment"], TimeSpan.FromSeconds(3));
        return !r.Ok ? [] : r.Output.Split('\n').Select(l => l.Trim().Split('=', 2)).Where(p => p.Length == 2 && Display.Contains(p[0])).ToDictionary(p => p[0], p => p[1]);
    }
}
