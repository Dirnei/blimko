using Blimko.Ssh;

namespace Blimko.Activity;

public sealed record ProcessEntry(int Id, int ParentId, string Name, DateTime Started, string? CommandLine)
{
    public string? File { get; init; }
}

public interface IProcessTable
{
    ProcessEntry? Find(int id);
}

/// <summary>Which program asked. It is information for the user only and never decides anything.</summary>
public sealed record Origin(string? Program, string? StartedBy)
{
    /// <summary>The program file whose icon the user knows best: that of the app, else of git, the shell or the client.</summary>
    public string? File { get; init; }

    private static readonly Dictionary<string, string> Apps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Code"] = "VS Code", ["Code - Insiders"] = "VS Code", ["VSCodium"] = "VSCodium", ["Cursor"] = "Cursor",
        ["devenv"] = "Visual Studio", ["rider64"] = "Rider", ["idea64"] = "IntelliJ IDEA", ["pycharm64"] = "PyCharm",
        ["webstorm64"] = "WebStorm", ["goland64"] = "GoLand", ["clion64"] = "CLion",
        ["GitKraken"] = "GitKraken", ["GitHubDesktop"] = "GitHub Desktop", ["Fork"] = "Fork", ["SourceTree"] = "Sourcetree",
        ["TortoiseGitProc"] = "TortoiseGit", ["WindowsTerminal"] = "Windows Terminal", ["mintty"] = "Git Bash",
        // Linux and macOS
        ["code"] = "VS Code", ["codium"] = "VSCodium", ["rider"] = "Rider", ["idea"] = "IntelliJ IDEA", ["pycharm"] = "PyCharm", ["webstorm"] = "WebStorm", ["goland"] = "GoLand", ["clion"] = "CLion",
        ["Electron"] = "VS Code", ["Code Helper"] = "VS Code", ["Terminal"] = "Terminal", ["iTerm2"] = "iTerm2", ["ghostty"] = "Ghostty", ["kitty"] = "kitty",
        ["gnome-terminal-"] = "GNOME Terminal", ["gnome-terminal-server"] = "GNOME Terminal", ["kgx"] = "GNOME Console", ["ptyxis"] = "Ptyxis", ["konsole"] = "Konsole", ["xfce4-terminal"] = "Xfce Terminal", ["xterm"] = "XTerm",
        ["claude"] = "Claude", ["wezterm-gui"] = "WezTerm", ["alacritty"] = "Alacritty",
    };

    private static readonly Dictionary<string, string> Shells = new(StringComparer.OrdinalIgnoreCase)
    {
        ["sh"] = "sh", ["dash"] = "sh", ["bash"] = "bash", ["zsh"] = "zsh", ["fish"] = "fish", ["cmd"] = "Command Prompt", ["pwsh"] = "PowerShell", ["powershell"] = "PowerShell",
    };

    /// <summary>Follows the client's parents, such as ssh, sh, git, Code.</summary>
    public static Origin Find(IProcessTable processes, int clientId)
    {
        var client = processes.Find(clientId);
        if (client is null) return new(null, null);

        var program = Name(client);
        string? app = null, shell = null, appFile = null, gitFile = null, shellFile = null;
        var nearClient = true; // only shells between here and the client, so git started exactly this ssh
        var child = client;
        for (var depth = 0; depth < 20 && app is null; depth++)
        {
            var parent = processes.Find(child.ParentId);
            // Windows reuses process IDs. A real parent is never younger than its child.
            if (parent is null || parent.Started > child.Started || parent.Id == child.Id) break;
            var name = Name(parent);
            if (nearClient && name.Equals("git", StringComparison.OrdinalIgnoreCase)) (program, gitFile) = ("Git", parent.File);
            else if (Apps.TryGetValue(name, out var known)) (app, appFile) = (known, parent.File);
            else if (Shells.TryGetValue(name, out var s))
            {
                shell ??= s;
                shellFile ??= parent.File;
            }
            else nearClient = false;
            child = parent;
        }
        return new(program, app ?? shell) { File = appFile ?? gitFile ?? shellFile ?? client.File };
    }

    private static string Name(ProcessEntry p) => Text.Clean(Path.GetFileNameWithoutExtension(p.Name));
}
