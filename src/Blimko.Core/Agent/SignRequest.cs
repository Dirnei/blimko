using System.Buffers.Binary;
using System.Text;

namespace Blimko.Core.Agent;

public enum SignKind { Login, File, Other }

/// <summary>What a signature request reveals. It never holds the data to sign.</summary>
public sealed record SignRequest(SignKind Kind, string? User = null, byte[]? ServerKey = null);

/// <summary>Understands the requests of one client connection. Session bindings only apply to the connection they came on.</summary>
public sealed class ConnectionContext
{
    private const int MaxBindings = 16; // the same limit as OpenSSH's own agent
    private readonly List<(byte[] Session, byte[] ServerKey)> _bindings = [];

    /// <summary>Returns a description for signature requests and null for everything else.</summary>
    public SignRequest? Describe(byte[] message)
    {
        switch (AgentMessage.Type(message))
        {
            case AgentMessage.Extension:
                Remember(message);
                return null;
            case AgentMessage.SignRequest:
                return Parse(message);
            default:
                return null;
        }
    }

    /// <summary>session-bind@openssh.com: server key, session id, signature, forwarding flag.</summary>
    private void Remember(byte[] message)
    {
        var r = new WireReader(message.AsSpan(5));
        if (r.Next(out var name) && name.SequenceEqual("session-bind@openssh.com"u8)
            && r.Next(out var key) && r.Next(out var session) && _bindings.Count < MaxBindings)
            _bindings.Add((session.ToArray(), key.ToArray()));
    }

    private SignRequest Parse(byte[] message)
    {
        var r = new WireReader(message.AsSpan(5));
        if (!r.Next(out _) || !r.Next(out var data)) return new(SignKind.Other);
        if (data.StartsWith("SSHSIG"u8)) return new(SignKind.File);

        // RFC 4252, section 7: session id, 50, user, service, method, true, algorithm, key [, server key]
        r = new WireReader(data);
        if (!r.Next(out var session) || !r.Byte(out var type) || type != 50
            || !r.Next(out var user) || !r.Next(out var service) || !service.SequenceEqual("ssh-connection"u8)
            || !r.Next(out var method) || !method.StartsWith("publickey"u8))
            return new(SignKind.Other);

        byte[]? serverKey = null;
        if (method.SequenceEqual("publickey-hostbound-v00@openssh.com"u8)
            && r.Byte(out _) && r.Next(out _) && r.Next(out _) && r.Next(out var bound))
            serverKey = bound.ToArray();
        else
            foreach (var b in _bindings)
                if (session.SequenceEqual(b.Session)) serverKey = b.ServerKey;

        return new(SignKind.Login, Text.Clean(Encoding.UTF8.GetString(user)), serverKey);
    }
}

/// <summary>Reads SSH strings (4 byte length and data) and says no instead of throwing when something is cut off.</summary>
public ref struct WireReader(ReadOnlySpan<byte> data)
{
    private ReadOnlySpan<byte> _rest = data;

    public bool Next(out ReadOnlySpan<byte> value)
    {
        value = default;
        if (_rest.Length < 4) return false;
        var length = BinaryPrimitives.ReadUInt32BigEndian(_rest);
        if (length > _rest.Length - 4) return false;
        value = _rest.Slice(4, (int)length);
        _rest = _rest[(4 + (int)length)..];
        return true;
    }

    public bool Byte(out byte value)
    {
        value = 0;
        if (_rest.IsEmpty) return false;
        value = _rest[0];
        _rest = _rest[1..];
        return true;
    }
}

public static class Text
{
    /// <summary>Makes text from a client safe to show and to log: no control characters, limited length.</summary>
    public static string Clean(string text, int max = 100)
    {
        if (text.Length > max) text = text[..max];
        return string.Concat(text.Select(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format ? '?' : c));
    }
}
