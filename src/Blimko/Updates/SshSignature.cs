using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Blimko.Ssh;

namespace Blimko.Updates;

/// <summary>
/// Checks signatures made with "ssh-keygen -Y sign". The format is in OpenSSH's PROTOCOL.sshsig, that of keys on a
/// security key in PROTOCOL.u2f. Only the two kinds of keys that Blimko's releases use are known: ECDSA P-256 in a file
/// or on a security key.
/// </summary>
public static class SshSignature
{
    private const string Ecdsa = "ecdsa-sha2-nistp256", SecurityKey = "sk-ecdsa-sha2-nistp256@openssh.com";
    private const string Head = "-----BEGIN SSH SIGNATURE-----", Foot = "-----END SSH SIGNATURE-----";

    /// <summary>Reads the public keys from the lines of an allowed_signers file.</summary>
    public static byte[][] ReadKeys(string allowedSigners) =>
        [.. allowedSigners.Split('\n').Select(l => l.Trim()).Where(l => l != "" && l[0] != '#').Select(l =>
        {
            var parts = l.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var type = Array.FindIndex(parts, p => p is Ecdsa or SecurityKey);
            return type > 0 && type + 1 < parts.Length ? Convert.FromBase64String(parts[type + 1]) : throw new FormatException("Unknown key: " + l);
        })];

    /// <summary>Whether the message was signed for this purpose with one of the keys. Never throws for a broken signature.</summary>
    public static bool Verify(byte[] message, string signature, string purpose, IEnumerable<byte[]> keys)
    {
        try
        {
            var text = signature.ReplaceLineEndings("").Trim();
            if (!text.StartsWith(Head) || !text.EndsWith(Foot)) return false;
            var r = new Reader(Convert.FromBase64String(text[Head.Length..^Foot.Length]));
            if (!r.Bytes(6).SequenceEqual("SSHSIG"u8) || r.Number() != 1) return false;
            var key = r.Field().ToArray();
            if (!keys.Any(k => k.AsSpan().SequenceEqual(key))) return false;
            if (Encoding.UTF8.GetString(r.Field()) != purpose) return false;
            var reserved = r.Field();
            var hashName = r.Field();
            var hash = Encoding.ASCII.GetString(hashName) switch
            {
                "sha512" => SHA512.HashData(message), "sha256" => SHA256.HashData(message), _ => null,
            };
            if (hash is null) return false;
            var inner = r.Field();
            if (!r.AtEnd) return false;

            byte[] signed = [.. "SSHSIG"u8, .. Field(Encoding.UTF8.GetBytes(purpose)), .. Field(reserved), .. Field(hashName), .. Field(hash)];
            return VerifyInner(key, inner, signed);
        }
        catch (Exception e) when (e is FormatException or CryptographicException or ArgumentException) { return false; }
    }

    private static bool VerifyInner(ReadOnlySpan<byte> key, ReadOnlySpan<byte> signature, byte[] signed)
    {
        var k = new Reader(key);
        var type = Encoding.ASCII.GetString(k.Field());
        if (type is not (Ecdsa or SecurityKey) || !k.Field().SequenceEqual("nistp256"u8)) return false;
        var point = k.Field();
        if (point.Length != 65 || point[0] != 4) return false;
        var application = type == SecurityKey ? k.Field() : default;
        if (!k.AtEnd) return false;

        var s = new Reader(signature);
        if (Encoding.ASCII.GetString(s.Field()) != type) return false;
        var numbers = new Reader(s.Field());
        byte[] rs = [.. Number(numbers.Field()), .. Number(numbers.Field())];
        if (!numbers.AtEnd) return false;
        if (type == SecurityKey)
        {
            var flagsAndCounter = s.Bytes(5);
            if ((flagsAndCounter[0] & 1) == 0) return false; // nobody touched the key
            signed = [.. SHA256.HashData(application), .. flagsAndCounter, .. SHA256.HashData(signed)];
        }
        if (!s.AtEnd) return false;

        using var ecdsa = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new() { X = point[1..33].ToArray(), Y = point[33..].ToArray() } });
        return ecdsa.VerifyData(signed, rs, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }

    /// <summary>A number of any length becomes one of 32 bytes.</summary>
    private static byte[] Number(ReadOnlySpan<byte> n)
    {
        n = n.TrimStart((byte)0);
        if (n.Length > 32) throw new FormatException("The number is too long.");
        var result = new byte[32];
        n.CopyTo(result.AsSpan(32 - n.Length));
        return result;
    }

    internal static byte[] Field(ReadOnlySpan<byte> data)
    {
        var result = new byte[4 + data.Length];
        BinaryPrimitives.WriteInt32BigEndian(result, data.Length);
        data.CopyTo(result.AsSpan(4));
        return result;
    }

    private ref struct Reader(ReadOnlySpan<byte> data)
    {
        private ReadOnlySpan<byte> _rest = data;
        public readonly bool AtEnd => _rest.IsEmpty;

        public ReadOnlySpan<byte> Bytes(int count)
        {
            if (count < 0 || count > _rest.Length) throw new FormatException("The signature is incomplete.");
            var result = _rest[..count];
            _rest = _rest[count..];
            return result;
        }

        public int Number() => BinaryPrimitives.ReadInt32BigEndian(Bytes(4));
        public ReadOnlySpan<byte> Field() => Bytes(Number());
    }
}
