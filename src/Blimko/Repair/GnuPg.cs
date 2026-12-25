using System.Diagnostics;
using Blimko.Activity;
using Blimko.Ssh;

namespace Blimko.Repair;

/// <summary>Controls gpg-agent and scdaemon with the command line tools of Gpg4win.</summary>
public sealed class GnuPg(string? bin, Action<string> log) : IGnuPg
{
    private static readonly TimeSpan KillTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Returns GnuPG's bin folder. The PATH comes last, because Git for Windows brings its own gpg, which
    /// talks to a different agent.
    /// </summary>
    public static string? FindBin() => FindBin(
        [.. new[] { "ProgramFiles(x86)", "ProgramFiles", "LOCALAPPDATA" }.Select(Environment.GetEnvironmentVariable)
            .Where(d => !string.IsNullOrEmpty(d)).Select(d => Path.Combine(d!, "GnuPG", "bin"))],
        Environment.GetEnvironmentVariable("PATH") ?? "");

    internal static string? FindBin(string[] known, string path) =>
        known.Concat(path.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(d => d.Trim('"')))
            .FirstOrDefault(d => File.Exists(Path.Combine(d, "gpgconf.exe")));

    public ToolResult Run(string tool, params string[] args) => Run(tool, null, args);

    private ToolResult Run(string tool, TimeSpan? timeout, params string[] args)
    {
        if (bin is null) return new(-1, "GnuPG was not found.");
        var r = Tool.Run(Path.Combine(bin, tool), args, timeout);
        if (!r.Ok) log($"{tool} {string.Join(' ', args)} failed: {r.Output}");
        return r;
    }

    public void LaunchAgent() => Run("gpgconf.exe", "--launch", "gpg-agent");

    public void RestartScdaemon() => Run("gpgconf.exe", KillTimeout, "--kill", "scdaemon");

    public void RestartAgent()
    {
        var old = PageantWindow.AgentProcess;
        Run("gpgconf.exe", KillTimeout, "--kill", "scdaemon");
        Run("gpgconf.exe", KillTimeout, "--kill", "gpg-agent");
        for (var i = 0; i < 20 && old is not null && PageantWindow.AgentProcess == old; i++) Thread.Sleep(100);
        if (old is { } id && PageantWindow.AgentProcess == id)
        {
            log("gpg-agent did not stop when asked, ending it");
            End(id);
            foreach (var p in ProcessTable.Snapshot().Where(p => p.Parent == id && p.Name.StartsWith("scdaemon", StringComparison.OrdinalIgnoreCase))) End(p.Id);
        }
        LaunchAgent();
    }

    public bool CardPresent()
    {
        var r = Run("gpg-connect-agent.exe", "scd serialno", "/bye");
        return r.Ok && r.Output.Contains("S SERIALNO ");
    }

    public bool WaitForAgent(TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        while (PageantWindow.AgentProcess is null)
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
