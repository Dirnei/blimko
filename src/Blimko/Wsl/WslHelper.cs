using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using Blimko.Checks;
using Blimko.Ssh;

namespace Blimko.Wsl;

/// <summary>Blimko's helper inside a WSL system. It offers a socket for ssh and starts "blimko.exe relay" on Windows
/// for every connection. It lives in its own folder, together with its socket and the path of blimko.exe.</summary>
public static class WslHelper
{
    private static readonly string folder = Path.GetDirectoryName(Environment.ProcessPath)!;
    private static readonly string home = Environment.GetEnvironmentVariable("HOME") ?? "/";
    private static readonly string relayFile = Path.Combine(folder, "relay"), socketFile = Path.Combine(folder, "agent.sock"), lockFile = Path.Combine(folder, "lock"), pidFile = Path.Combine(folder, "pid");

    public static int Run(string[] args) => args switch
    {
        ["install", var windowsPath, .. var rest] => Install(windowsPath, rest),
        ["uninstall"] => Uninstall(),
        ["check"] => Check(),
        ["start"] => Start(),
        ["serve"] => Serve(),
        _ => Fail("This program belongs to Blimko and is started by it."),
    };

    private static int Install(string windowsPath, string[] relayArguments)
    {
        var path = Output("wslpath", "-u", windowsPath);
        if (path is null || !File.Exists(path)) return Fail($"{windowsPath} cannot be reached from this system.");
        File.WriteAllLines(relayFile, [path, .. relayArguments]);
        Stop(); // an older version of the helper may still run

        // Not cut from the path of this program: that one is resolved, and the home folder may be a link.
        var name = "$HOME/.local/share/" + Path.GetFileName(folder);
        var body = $"""
            # Switch it off in Blimko's settings instead of editing this.
            if [ -x "{name}/blimko-wsl" ]; then
              export SSH_AUTH_SOCK="{name}/agent.sock"
              "{name}/blimko-wsl" start
            fi

            """.Replace("\r", "");
        var zsh = Path.Combine(home, ".zshrc");
        foreach (var file in File.Exists(zsh) ? [Path.Combine(home, ".bashrc"), zsh] : new[] { Path.Combine(home, ".bashrc") })
        {
            var old = File.Exists(file) ? File.ReadAllText(file, Encoding.Latin1) : null;
            var changed = ShellBlock.Add(old, body);
            if (changed != old) Replace(file, changed);
        }
        PrintOtherSetup();
        return Start();
    }

    // The old content stays until the new one is complete on the disk.
    private static void Replace(string file, string content)
    {
        var target = new FileInfo(file).LinkTarget is null ? file : File.ResolveLinkTarget(file, returnFinalTarget: true)!.FullName; // a link stays a link
        var fresh = target + ".blimko-new";
        try
        {
            using (var f = new FileStream(fresh, FileMode.Create, FileAccess.Write))
            {
                f.Write(Encoding.Latin1.GetBytes(content));
                f.Flush(flushToDisk: true);
            }
            if (File.Exists(target))
            {
                using (new FileStream(target, FileMode.Open, FileAccess.Write)) { } // a file the user made read-only stays as it is
                File.SetUnixFileMode(fresh, File.GetUnixFileMode(target));
            }
            File.Move(fresh, target, overwrite: true);
        }
        catch
        {
            File.Delete(fresh);
            throw;
        }
    }

    private static int Uninstall()
    {
        foreach (var name in new[] { ".bashrc", ".zshrc" })
        {
            var file = Path.Combine(home, name);
            if (!File.Exists(file)) continue;
            var old = File.ReadAllText(file, Encoding.Latin1);
            var changed = ShellBlock.Remove(old);
            if (changed is null) File.Delete(file);
            else if (changed != old) Replace(file, changed);
        }
        Stop();
        // Only what belongs to Blimko, then the folder if nothing else is in it.
        foreach (var f in new[] { relayFile, socketFile, lockFile, pidFile, Environment.ProcessPath! }) File.Delete(f);
        try { Directory.Delete(folder); } catch (IOException) { }
        return 0;
    }

    private static int Check()
    {
        PrintOtherSetup();
        if (Relay() is not { } relay || !File.Exists(relay[0])) return Fail("Blimko's program on Windows was not found.");
        var bashrc = Path.Combine(home, ".bashrc");
        return File.Exists(bashrc) && File.ReadAllText(bashrc, Encoding.Latin1).Contains("# >>> blimko >>>\n") ? 0 : Fail("Blimko's lines in .bashrc are missing.");
    }

    private static void PrintOtherSetup()
    {
        foreach (var name in new[] { ".bashrc", ".bash_profile", ".profile", ".zshrc", ".zshenv", ".zprofile" })
        {
            var file = Path.Combine(home, name);
            if (!File.Exists(file)) continue;
            foreach (var (line, text) in ShellBlock.OtherSetup(File.ReadAllText(file, Encoding.Latin1)))
                Console.WriteLine($"{WslSetup.WarningPrefix}~/{name} line {line}: {Text(text)}");
        }
        static string Text(string s) => Blimko.Ssh.Text.Clean(s);
    }

    // Runs in every new shell, so it has to be quick and silent.
    private static int Start()
    {
        if (Answers()) return 0;
        try
        {
            // The output goes nowhere, because an open terminal or pipe would keep the shell waiting.
            using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "serve")
                { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = "/" });
            for (var i = 0; i < 100 && !Answers(); i++) Thread.Sleep(10);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { return 1; }
        return 0;
    }

    private static bool Answers()
    {
        try
        {
            using var s = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            s.Connect(new UnixDomainSocketEndPoint(socketFile));
            return true;
        }
        catch (SocketException) { return false; }
    }

    private static void Stop()
    {
        if (!File.Exists(pidFile) || !int.TryParse(File.ReadAllText(pidFile), out var id)) return;
        try
        {
            // The ID may belong to another program by now.
            if (File.ReadAllText($"/proc/{id}/comm").Trim() != "blimko-wsl") return;
            using var p = Process.GetProcessById(id);
            p.Kill();
            p.WaitForExit(2000);
        }
        catch (Exception e) when (e is IOException or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    private static int Serve()
    {
        Linux.setsid(); // closing the terminal must not end it
        FileStream only;
        try { only = new FileStream(lockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { return 0; } // another one is starting at the same moment
        using (only)
        {
            Linux.umask(0x3F); // 077: the socket is for this user only from the first moment
            File.Delete(socketFile);
            using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            listener.Bind(new UnixDomainSocketEndPoint(socketFile));
            listener.Listen(64);
            File.WriteAllText(pidFile, Environment.ProcessId.ToString());
            while (true)
            {
                var client = listener.Accept();
                _ = Task.Run(async () =>
                {
                    using (client)
                        try { await Pass(client); }
                        catch (Exception e) when (e is IOException or SocketException or System.ComponentModel.Win32Exception or InvalidOperationException) { }
                });
            }
        }
    }

    private static async Task Pass(Socket client)
    {
        // The first byte only comes when ssh really asks. "start" just connects, and that must not start a relay.
        var first = new byte[1];
        if (await client.ReceiveAsync(first) == 0) return;

        var id = Linux.ClientOf(client);
        if (Relay() is not { } relay) return;
        var info = new ProcessStartInfo(relay[0]) { RedirectStandardInput = true, RedirectStandardOutput = true, WorkingDirectory = Path.GetDirectoryName(relay[0]) };
        foreach (var a in new[] { "relay", "--system", Environment.GetEnvironmentVariable("WSL_DISTRO_NAME") ?? "WSL", "--program", Linux.ProgramOf(id), "--home", home, "--hosts", Linux.HostsOf(id, home) }.Concat(relay[1..]))
            info.ArgumentList.Add(a);
        if (Linux.Interop(id) is { } interop) info.Environment["WSL_INTEROP"] = interop;

        using var windows = Process.Start(info)!;
        await using var stream = new NetworkStream(client);
        var toWindows = Task.Run(async () =>
        {
            try
            {
                var input = windows.StandardInput.BaseStream;
                await input.WriteAsync(first);
                await input.FlushAsync();
                var buffer = new byte[16 * 1024];
                for (int n; (n = await stream.ReadAsync(buffer)) > 0;)
                {
                    await input.WriteAsync(buffer.AsMemory(0, n));
                    await input.FlushAsync();
                }
            }
            catch (IOException) { }
            windows.StandardInput.Close(); // the relay ends when its input does
        });
        await windows.StandardOutput.BaseStream.CopyToAsync(stream);
        client.Shutdown(SocketShutdown.Both);
        await toWindows;
        await windows.WaitForExitAsync();
    }

    private static string[]? Relay()
    {
        try { return File.ReadAllLines(relayFile) is { Length: > 0 } l ? l : null; }
        catch (IOException) { return null; }
    }

    private static string? Output(string program, params string[] arguments)
    {
        using var p = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true, RedirectStandardError = true });
        var text = p!.StandardOutput.ReadToEnd().Trim();
        p.WaitForExit();
        return p.ExitCode == 0 ? text : null;
    }

    private static int Fail(string text)
    {
        Console.WriteLine(text);
        return 1;
    }
}

internal static partial class Linux
{
    [LibraryImport("libc")] public static partial int setsid();
    [LibraryImport("libc")] public static partial uint umask(uint mask);

    /// <summary>The process at the other end of the socket.</summary>
    public static int ClientOf(Socket s)
    {
        Span<byte> credentials = stackalloc byte[12]; // SO_PEERCRED: process, user, group
        s.GetRawSocketOption(1, 17, credentials);
        return MemoryMarshal.Read<int>(credentials);
    }

    /// <summary>The program that asks. For an ssh that git started, that is git.</summary>
    public static string ProgramOf(int id)
    {
        var name = Name(id);
        for (var (p, depth) = (Parent(id), 0); p > 1 && depth < 5; p = Parent(p), depth++)
        {
            var parent = Name(p);
            if (parent == "git") return "git";
            if (parent is not ("sh" or "dash" or "bash" or "ssh")) break;
        }
        return name;
    }

    /// <summary>The names ssh was called with. Only these leave the process, because the command line may hold more.</summary>
    public static string HostsOf(int id, string home)
    {
        try
        {
            if (Name(id) is not "ssh") return "";
            var command = string.Join(' ', File.ReadAllText($"/proc/{id}/cmdline").Split('\0').Select(a => a.Contains(' ') ? $"\"{a}\"" : a));
            var config = Path.Combine(home, ".ssh", "config");
            return string.Join(',', KnownHosts.HostsFromCommandLine(command, File.Exists(config) ? File.ReadAllLines(config) : []));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }

    /// <summary>
    /// The connection that WSL uses to start Windows programs. It belongs to a terminal, so the one of this
    /// process stops working when the terminal is closed. The client's own is the freshest.
    /// </summary>
    public static string? Interop(int id)
    {
        IEnumerable<string?> candidates = [FromEnvironment(id), Environment.GetEnvironmentVariable("WSL_INTEROP")];
        try { candidates = candidates.Concat(Directory.GetFiles("/run/WSL", "*_interop").OrderByDescending(File.GetLastWriteTimeUtc)); }
        catch (IOException) { }
        return candidates.FirstOrDefault(Works);
    }

    private static bool Works(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
        try
        {
            using var s = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            s.Connect(new UnixDomainSocketEndPoint(path));
            return true;
        }
        catch (Exception e) when (e is SocketException or ArgumentException)
        {
            // Some versions of WSL use another kind of socket. Then only a refusal means that it is dead.
            return e is SocketException { SocketErrorCode: not SocketError.ConnectionRefused };
        }
    }

    private static string? FromEnvironment(int id)
    {
        try
        {
            return File.ReadAllText($"/proc/{id}/environ").Split('\0').FirstOrDefault(v => v.StartsWith("WSL_INTEROP="))?["WSL_INTEROP=".Length..];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static string Name(int id)
    {
        try { return File.ReadAllText($"/proc/{id}/comm").Trim(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }

    private static int Parent(int id)
    {
        try
        {
            var stat = File.ReadAllText($"/proc/{id}/stat");
            return int.Parse(stat[(stat.LastIndexOf(')') + 2)..].Split(' ')[1]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { return 0; }
    }
}
