namespace Blimko;

/// <summary>The system Blimko runs on.</summary>
public static class Here
{
    public static string Name => OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : "Linux";
    /// <summary>The file name of a program.</summary>
    public static string Exe(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;
    public static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>Creates a folder that other users cannot look into. In Windows the profile of the user already is one.</summary>
    public static void CreateFolder(string folder)
    {
        if (OperatingSystem.IsWindows()) { Directory.CreateDirectory(folder); return; }
        if (Directory.Exists(folder)) return;
        if (Path.GetDirectoryName(folder) is { } parent) CreateFolder(parent); // .NET would use the rights for the last folder only
        Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    /// <summary>Changes when the PC was started again, in Windows also with each sign-in.</summary>
    public static string Session()
    {
        try
        {
            return OperatingSystem.IsWindows() ? Install.QuitMarker.CurrentSession()
                : OperatingSystem.IsLinux() ? File.ReadAllText("/proc/sys/kernel/random/boot_id").Trim()
                : (Environment.TickCount64 / 1000 - DateTimeOffset.UtcNow.ToUnixTimeSeconds()).ToString()[..^1]; // about the time of the start
        }
        catch (IOException) { return "unknown"; }
    }
}
