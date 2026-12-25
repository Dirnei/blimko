using System.Security.Principal;

namespace Blimko;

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

    /// <summary>The installation that an app in the folder of the setup program belongs to, or null when it lies somewhere else.</summary>
    public static Instance? OfSetupApp(string file)
    {
        file = Path.GetFullPath(file);
        var name = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(file))) ?? "";
        if (!name.Equals("Blimko", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("Blimko-", StringComparison.OrdinalIgnoreCase)) return null;
        var instance = new Instance(name["Blimko".Length..]);
        return string.Equals(instance.SetupApp, file, StringComparison.OrdinalIgnoreCase) ? instance : null;
    }

    public bool IsDefault => Suffix == "";
    public string Arguments => IsDefault ? "" : "--instance " + Suffix[1..];

    // All users of a PC share the names of pipes, so these contain the user's ID.
    private static readonly Lazy<string> User = new(() =>
    {
        using var me = WindowsIdentity.GetCurrent();
        return "-" + me.User;
    });

    // Outside of Windows, .NET makes a pipe with a path as its name into a socket at that path.
    private string Pipe(string name) => OperatingSystem.IsWindows() ? $"blimko-{name}{Suffix}{User.Value}" : Path.Combine(ProgramFolder, "run", name + ".sock");

    public string AgentPipe => Pipe("ssh");
    /// <summary>What SSH_AUTH_SOCK is set to.</summary>
    public string AgentPipePath => OperatingSystem.IsWindows() ? @"\\.\pipe\" + AgentPipe : AgentPipe;
    public string ControlPipe => Pipe("control");
    /// <summary>Only outside of Windows.</summary>
    public string AppPipe => Pipe("app");
    /// <summary>The name without the user's ID, which the first builds of 0.1.0 set.</summary>
    public string OldAgentPipePath => @"\\.\pipe\blimko-ssh" + Suffix;
    public string TaskName => "Blimko" + Suffix;
    public string RunValueName => "Blimko" + Suffix;
    public string RegistryKey => @"Software\Blimko" + Suffix;

    /// <summary>Where user environment variables are stored, relative to HKEY_CURRENT_USER.</summary>
    public string EnvironmentKey => IsDefault ? "Environment" : RegistryKey + @"\Environment";
    public string RunKey => IsDefault ? @"Software\Microsoft\Windows\CurrentVersion\Run" : RegistryKey + @"\Run";

    private static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);
    public string ProgramFolder => OperatingSystem.IsWindows() ? Path.Combine(Local, "Programs", "Blimko" + Suffix)
        : Path.Combine(Local, (OperatingSystem.IsMacOS() ? "Blimko" : "blimko") + Suffix);
    public string BinFolder => Path.Combine(ProgramFolder, "bin");
    public string AppFolder => Path.Combine(ProgramFolder, "app");
    public string DataFolder => OperatingSystem.IsWindows() ? Path.Combine(Local, "BlimkoData" + Suffix) : Path.Combine(ProgramFolder, "data");

    public string BridgeExe => Path.Combine(BinFolder, Here.Exe("blimko-bridge"));
    public string PinExe => Path.Combine(BinFolder, Here.Exe("blimko-pin"));
    public string CliExe => Path.Combine(BinFolder, Here.Exe("blimko"));
    /// <summary>The app, from the setup program if it was used.</summary>
    public string AppExe => HasSetup ? SetupApp : OperatingSystem.IsWindows() ? OwnApp : new FileInfo(OwnApp).LinkTarget ?? OwnApp;
    /// <summary>The app as "blimko install" puts it there from a build. Outside of Windows it can be a link to a package, which lies where the user wants it.</summary>
    public string OwnApp => Path.Combine(AppFolder, Here.Exe("BlimkoApp"));

    /// <summary>The name of the package. Velopack uses it for the folder.</summary>
    public string PackageId => "Blimko" + Suffix;
    public string SetupFolder => Path.Combine(Local, PackageId);
    public string SetupApp => Path.Combine(SetupFolder, "current", "BlimkoApp.exe");
    public bool HasSetup => OperatingSystem.IsWindows() && File.Exists(SetupApp);
    public string WslHelper => Path.Combine(BinFolder, "blimko-wsl");

    public string SettingsFile => Path.Combine(DataFolder, "settings.json");
    public string HistoryFile => Path.Combine(DataFolder, "activity.jsonl");
    public string LogFile => Path.Combine(DataFolder, "blimko.log");
}
