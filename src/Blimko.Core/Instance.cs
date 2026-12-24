using System.Security.Principal;

namespace Blimko.Core;

/// <summary>
/// Names of everything Blimko creates on the PC. A test instance has its own pipes, task, folders and
/// registry keys, so it can never touch the installation that is in use.
/// </summary>
public sealed record Instance(string Suffix)
{
    public static Instance Default { get; } = new("");

    public static Instance Named(string? name) =>
        string.IsNullOrEmpty(name) ? Default
        : name.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ? new("-" + name)
        : throw new ArgumentException("An instance name may only contain letters, digits and '-'.");

    /// <summary>Reads and removes "--instance name" from the arguments.</summary>
    public static Instance FromArgs(ref string[] args)
    {
        var i = Array.IndexOf(args, "--instance");
        if (i < 0 || i + 1 >= args.Length) return Default;
        var instance = Named(args[i + 1]);
        args = [.. args[..i], .. args[(i + 2)..]];
        return instance;
    }

    /// <summary>The installation a program in "bin" belongs to, or null when it lies somewhere else.</summary>
    public static Instance? OfProgram(string file)
    {
        var bin = Path.GetDirectoryName(Path.GetFullPath(file)) ?? ""; // GetFullPath also makes short names long
        if (Path.GetFileName(Path.GetDirectoryName(bin)) is not ['B' or 'b', ..] name || !name.StartsWith("Blimko", StringComparison.OrdinalIgnoreCase)) return null;
        var instance = new Instance(name["Blimko".Length..]);
        return string.Equals(instance.BinFolder, bin, StringComparison.OrdinalIgnoreCase) ? instance : null;
    }

    public bool IsDefault => Suffix == "";
    public string Arguments => IsDefault ? "" : "--instance " + Suffix[1..];

    // All users of a PC share the names of pipes, so these contain the user's ID.
    private static readonly Lazy<string> User = new(() =>
    {
        using var me = WindowsIdentity.GetCurrent();
        return "-" + me.User;
    });

    public string AgentPipe => "blimko-ssh" + Suffix + User.Value;
    public string AgentPipePath => @"\\.\pipe\" + AgentPipe;
    public string ControlPipe => "blimko-control" + Suffix + User.Value;
    /// <summary>The name without the user's ID, which the first builds of 0.1.0 set.</summary>
    public string OldAgentPipePath => @"\\.\pipe\blimko-ssh" + Suffix;
    public string TaskName => "Blimko" + Suffix;
    public string RunValueName => "Blimko" + Suffix;
    public string RegistryKey => @"Software\Blimko" + Suffix;

    /// <summary>Where user environment variables are stored, relative to HKEY_CURRENT_USER.</summary>
    public string EnvironmentKey => IsDefault ? "Environment" : RegistryKey + @"\Environment";
    public string RunKey => IsDefault ? @"Software\Microsoft\Windows\CurrentVersion\Run" : RegistryKey + @"\Run";

    private static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public string ProgramFolder => Path.Combine(Local, "Programs", "Blimko" + Suffix);
    public string BinFolder => Path.Combine(ProgramFolder, "bin");
    public string AppFolder => Path.Combine(ProgramFolder, "app");
    public string DataFolder => Path.Combine(Local, "BlimkoData" + Suffix);

    public string BridgeExe => Path.Combine(BinFolder, "blimko-bridge.exe");
    public string PinExe => Path.Combine(BinFolder, "blimko-pin.exe");
    public string CliExe => Path.Combine(BinFolder, "blimko.exe");
    public string AppExe => Path.Combine(AppFolder, "BlimkoApp.exe");
    public string WslHelper => Path.Combine(BinFolder, "blimko-wsl");

    public string SettingsFile => Path.Combine(DataFolder, "settings.json");
    public string HistoryFile => Path.Combine(DataFolder, "activity.jsonl");
    public string LogFile => Path.Combine(DataFolder, "blimko.log");
}
