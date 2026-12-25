namespace Blimko.Install;

/// <summary>The AppImage on Linux and the app on macOS. Both only contain the app and the other programs, and have no setup program.</summary>
public static class Package
{
    private const string InBundle = ".app/Contents/MacOS/";

    /// <summary>What has to be started to start this app again, or null when it does not run from a package.</summary>
    public static string? This =>
        OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("APPIMAGE") is { Length: > 0 } image && Environment.GetEnvironmentVariable("APPDIR") is { Length: > 0 } mounted
            && Environment.ProcessPath!.StartsWith(mounted, StringComparison.Ordinal) ? image
        : OperatingSystem.IsMacOS() && Environment.ProcessPath!.Contains(InBundle) ? Environment.ProcessPath : null;

    /// <summary>What the user sees as one file.</summary>
    public static string FileOf(string program) => program.IndexOf(InBundle, StringComparison.Ordinal) is >= 0 and var i ? program[..(i + ".app".Length)] : program;
}
