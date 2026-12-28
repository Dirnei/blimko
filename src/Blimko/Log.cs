using System.Globalization;
using System.Reflection;
using Blimko.Ssh;

namespace Blimko;

/// <summary>
/// A log file with limited size, shared by all Blimko programs. When it is full, it becomes blimko.old.log.
/// Never pass request contents to it.
/// </summary>
public sealed class Log(string file, string program, long maxBytes = 512 * 1024)
{
    private readonly Lock _lock = new();

    /// <summary>For example 1.3.0, or 1.3.0-test.1 for a test version.</summary>
    public static string Version { get; } = typeof(Log).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

    public void Write(string text)
    {
        lock (_lock)
        {
            try
            {
                Here.CreateFolder(Path.GetDirectoryName(file)!);
                if (File.Exists(file) && new FileInfo(file).Length > maxBytes)
                    File.Move(file, Path.ChangeExtension(file, ".old.log"), overwrite: true);
                var time = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
                using var s = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                s.Write(System.Text.Encoding.UTF8.GetBytes($"{time} {program} {text}{Environment.NewLine}"));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // logging must never break SSH
        }
    }

    /// <summary>Writes the reason when the program crashes.</summary>
    public void LogCrashes() => AppDomain.CurrentDomain.UnhandledException += (_, e) => Write("crashed: " + e.ExceptionObject);
}

/// <summary>
/// A file that exists while the bridge runs. A crash in native code or a kill cannot be logged by the bridge
/// itself, so the next start finds the file and logs it.
/// </summary>
public sealed class RunMarker(string file)
{
    /// <summary>Returns what happened to the previous run, or null when it stopped normally.</summary>
    public string? Begin(string session)
    {
        try
        {
            var previous = File.Exists(file) ? File.ReadAllText(file) : null;
            Here.CreateFolder(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, session);
            return previous is null ? null
                : previous == session ? "the previous run was killed or crashed"
                : "the previous run ended together with the session";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public void End()
    {
        try { File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
