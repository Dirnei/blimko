using System.Buffers.Binary;
using System.Net.Sockets;
using Blimko.Repair;

namespace Blimko.Ssh;

/// <summary>Talks to gpg-agent on Linux and macOS, where it has a socket for SSH.</summary>
public sealed class AgentSocket(GnuPg gnuPg) : IAgentWindow
{
    private const int MaxReply = 256 * 1024;
    private string? _path;
    private string? SocketPath => _path ??= gnuPg.Folder("agent-ssh-socket");

    public bool Exists => gnuPg.AgentProcess is not null && File.Exists(SocketPath);

    public byte[] Query(byte[] message)
    {
        using var s = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try { s.Connect(new UnixDomainSocketEndPoint(SocketPath ?? throw new AgentNotFoundException())); }
        catch (SocketException) { throw new AgentNotFoundException(); }

        using var stream = new NetworkStream(s);
        stream.Write(message);
        var header = new byte[4];
        stream.ReadExactly(header);
        var length = BinaryPrimitives.ReadUInt32BigEndian(header);
        if (length is 0 or > MaxReply) throw new IOException("gpg-agent sent a broken answer.");
        var reply = new byte[4 + length];
        header.CopyTo(reply, 0);
        stream.ReadExactly(reply.AsSpan(4));
        return reply;
    }
}
