using System.Buffers.Binary;
using System.Text;

namespace Blimko.Core.Agent;

/// <summary>
/// The first message of a relay from WSL. It is an agent extension of our own that says who is asking; the
/// bridge answers it itself and never passes it on.
/// </summary>
public sealed record RemoteOrigin(string System, string Program, string Home)
{
    private static ReadOnlySpan<byte> Name => "origin@blimko"u8;

    public byte[] ToMessage()
    {
        using var m = new MemoryStream();
        m.Write([0, 0, 0, 0, AgentMessage.Extension]);
        Write(m, Name);
        foreach (var s in new[] { System, Program, Home }) Write(m, Encoding.UTF8.GetBytes(s));
        var bytes = m.ToArray();
        BinaryPrimitives.WriteInt32BigEndian(bytes, bytes.Length - 4);
        return bytes;
    }

    public static RemoteOrigin? Parse(byte[] message)
    {
        if (AgentMessage.Type(message) != AgentMessage.Extension) return null;
        var r = new WireReader(message.AsSpan(5));
        if (!r.Next(out var name) || !name.SequenceEqual(Name)) return null;
        return r.Next(out var system) && r.Next(out var program) && r.Next(out var home)
            ? new(Clean(system), Clean(program), Clean(home)) : new("WSL", "", "");
    }

    private static string Clean(ReadOnlySpan<byte> text) => Text.Clean(Encoding.UTF8.GetString(text), 200);

    private static void Write(MemoryStream m, ReadOnlySpan<byte> value)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, value.Length);
        m.Write(length);
        m.Write(value);
    }
}

/// <summary>Reads the user's SSH files to name a server.</summary>
public sealed class SshFiles(string windowsHome)
{
    public string? ServerName(byte[] serverKey, string? commandLine, RemoteOrigin? remote)
    {
        var name = Find(windowsHome, serverKey, commandLine);
        if (name is null && remote is not null && WslHome(remote) is { } home) name = Find(home, serverKey, null);
        return name;
    }

    private static string? Find(string home, byte[] key, string? commandLine)
    {
        var ssh = Path.Combine(home, ".ssh");
        var hints = KnownHosts.HostsFromCommandLine(commandLine, Lines(Path.Combine(ssh, "config")));
        return KnownHosts.Find(Lines(Path.Combine(ssh, "known_hosts")).Concat(Lines(Path.Combine(ssh, "known_hosts2"))), key, hints);
    }

    /// <summary>The names come from the client, so they must not lead anywhere but into the WSL system.</summary>
    internal static string? WslHome(RemoteOrigin r) =>
        r.System.Length > 0 && r.System.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.') && !r.System.Contains("..")
        && r.Home.StartsWith('/') && !r.Home.Contains("..") && r.Home.IndexOfAny(['\\', ':', '?', '*']) < 0
            ? $@"\\wsl.localhost\{r.System}{r.Home.Replace('/', '\\')}" : null;

    private static string[] Lines(string file)
    {
        try { return File.Exists(file) ? File.ReadAllLines(file) : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
}
