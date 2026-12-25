using System.Diagnostics;
using System.Text.RegularExpressions;
using Blimko.Activity;
using Blimko.Ssh;

namespace Blimko.Repair;

/// <summary>Controls gpg-agent and scdaemon with the command line tools of GnuPG.</summary>
public sealed partial class GnuPg(string? bin, Action<string> log) : IGnuPg
{
    private static readonly TimeSpan KillTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Returns GnuPG's bin folder. The PATH comes last, because Git for Windows brings its own gpg, which
    /// talks to a different agent.
    /// </summary>
    public static string? FindBin() => FindBin(!OperatingSystem.IsWindows() ? ["/usr/local/MacGPG2/bin", "/opt/homebrew/bin", "/usr/local/bin", "/usr/bin"] :
        [.. new[] { "ProgramFiles(x86)", "ProgramFiles", "LOCALAPPDATA" }.Select(Environment.GetEnvironmentVariable)
            .Where(d => !string.IsNullOrEmpty(d)).Select(d => Path.Combine(d!, "GnuPG", "bin"))],
        Environment.GetEnvironmentVariable("PATH") ?? "");

    internal static string? FindBin(string[] known, string path) =>
        known.Concat(path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(d => d.Trim('"')))
            .FirstOrDefault(d => File.Exists(Path.Combine(d, Here.Exe("gpgconf"))));

    public ToolResult Run(string tool, params string[] args) => Run(tool, null, args);

    private ToolResult Run(string tool, TimeSpan? timeout, params string[] args) => Run(tool, timeout, null, args);

    private ToolResult Run(string tool, TimeSpan? timeout, IReadOnlyDictionary<string, string>? environment, params string[] args)
    {
        if (bin is null) return new(-1, "GnuPG was not found.");
        var r = Tool.Run(Path.Combine(bin, Here.Exe(tool)), args, timeout, environment: environment);
        if (!r.Ok) log($"{tool} {string.Join(' ', args)} failed: {r.Output}");
        return r;
    }

    public void LaunchAgent()
    {
        var desktop = DesktopOfUser();
        Run("gpgconf", null, desktop, "--launch", "gpg-agent");
        if (desktop.Count > 0) Run("gpg-connect-agent", null, desktop, "--no-autostart", "updatestartuptty", "/bye");
    }

    private int? _agent;
    private DateTime _asked;

    /// <summary>The process ID of the running gpg-agent, or null.</summary>
    public int? AgentProcess
    {
        get
        {
            if (OperatingSystem.IsWindows()) return PageantWindow.AgentProcess;
            if (_agent is { } known && IsAgent(ProcessTable.NameOf(known))) return known;
            _agent = null;
            // Asking starts a program, so not every second. There can be several, for other GPG folders.
            if (DateTime.UtcNow - _asked < TimeSpan.FromMilliseconds(500) || !ProcessTable.Snapshot().Any(p => IsAgent(p.Name))) return null;
            var r = Tool.Run(Path.Combine(bin ?? "", "gpg-connect-agent"), ["--no-autostart", "getinfo pid", "/bye"], TimeSpan.FromSeconds(3));
            _asked = DateTime.UtcNow;
            // One that is stuck does not say it. When there is only one, it must be that.
            if (r.ExitCode == -1) return _agent = ProcessTable.Snapshot().Where(p => IsAgent(p.Name) && ProcessTable.IsMine(p.Id)).ToArray() is [var only] ? only.Id : null;
            return _agent = AgentId().Match(r.Output) is { Success: true } m ? int.Parse(m.Groups[1].Value) : null;
        }
    }

    [GeneratedRegex(@"^D (\d+)", RegexOptions.Multiline)]
    private static partial Regex AgentId();

    private static bool IsAgent(string? name) => name?.StartsWith("gpg-agent", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>One of the paths that GnuPG uses, such as "homedir", or null.</summary>
    public string? Folder(string what)
    {
        var r = Run("gpgconf", "--list-dirs", what);
        return r.Ok && r.Output.Trim() is { Length: > 0 } path ? Uri.UnescapeDataString(path) : null;
    }

    public void RestartScdaemon() => Run("gpgconf", KillTimeout, "--kill", "scdaemon");

    public void RestartAgent()
    {
        var old = AgentProcess;
        Run("gpgconf", KillTimeout, "--kill", "scdaemon");
        Run("gpgconf", KillTimeout, "--kill", "gpg-agent");
        for (var i = 0; i < 20 && old is not null && AgentProcess == old; i++) Thread.Sleep(100);
        if (old is { } id && AgentProcess == id)
        {
            log("gpg-agent did not stop when asked, ending it");
            End(id);
            foreach (var p in ProcessTable.Snapshot().Where(p => p.Parent == id && p.Name.StartsWith("scdaemon", StringComparison.OrdinalIgnoreCase))) End(p.Id);
        }
        LaunchAgent();
    }

    public bool CardPresent()
    {
        var r = Run("gpg-connect-agent", "scd serialno", "/bye");
        return r.Ok && r.Output.Contains("S SERIALNO ");
    }

    public bool WaitForAgent(TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        while (AgentProcess is null)
        {
            if (watch.Elapsed >= timeout) return false;
            Thread.Sleep(100);
        }
        return true;
    }

    private void End(int id)
    {
        try
        {
            using var p = Process.GetProcessById(id);
            p.Kill();
            p.WaitForExit(2000);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { log(e.Message); }
    }
}
