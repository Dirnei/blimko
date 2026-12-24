using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Blimko.Core.Agent;

/// <summary>Finds the name of a server by its key.</summary>
public static class KnownHosts
{
    /// <summary>
    /// Names in the file are either plain or hashed. A hashed name cannot be read, only compared, so it is
    /// found through <paramref name="hints"/>, the names the client was called with.
    /// </summary>
    public static string? Find(IEnumerable<string> lines, byte[] serverKey, IReadOnlyCollection<string> hints)
    {
        var key = Convert.ToBase64String(serverKey);
        var names = new List<string>();
        foreach (var line in lines)
        {
            var parts = line.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3 || parts[0][0] is '#' or '@' || parts[2] != key) continue;
            foreach (var name in parts[0].Split(','))
            {
                if (name.StartsWith("|1|")) names.AddRange(hints.Where(h => IsHashOf(name, h)));
                else if (name.Length > 0 && name.IndexOfAny(['*', '?', '!']) < 0) names.Add(name);
            }
        }
        var best = names.FirstOrDefault(n => hints.Contains(n, StringComparer.OrdinalIgnoreCase))
            ?? names.FirstOrDefault(n => !IPAddress.TryParse(n.Split(']')[0].TrimStart('['), out _))
            ?? names.FirstOrDefault();
        return best is null ? null : Text.Clean(Readable(best));
    }

    /// <summary>Whether the key is there at all, under any name.</summary>
    public static bool IsListed(IEnumerable<string> lines, byte[] serverKey)
    {
        var key = Convert.ToBase64String(serverKey);
        return lines.Any(l => l.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries) is [var names, _, var k, ..] && k == key && names[0] is not ('#' or '@'));
    }

    /// <summary>The names ssh may have used for its server, in the way known_hosts writes them.</summary>
    public static IReadOnlyCollection<string> HostsFromCommandLine(string? command, IEnumerable<string> sshConfig)
    {
        var args = Split(command ?? "");
        string? target = null, port = null;
        for (var i = 1; i < args.Count && target is null; i++)
        {
            var a = args[i];
            if (a.Length < 2 || a[0] != '-') { target = a; break; }
            // The last letter of a group such as -vp may take a value, attached or as the next argument.
            var option = a.AsSpan(1).IndexOfAny("BbcDEeFIiJLlmOoPpQRSWw");
            if (option < 0) continue;
            var value = a.Length > option + 2 ? a[(option + 2)..] : ++i < args.Count ? args[i] : "";
            if (a[option + 1] == 'p') port = value;
        }
        if (target is null) return [];

        if (target.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase))
        {
            target = target[6..].Split('/')[0];
            var colon = target.LastIndexOf(':');
            if (colon > target.LastIndexOf(']')) (target, port) = (target[..colon], target[(colon + 1)..]);
        }
        target = target[(target.LastIndexOf('@') + 1)..].Trim('[', ']').ToLowerInvariant();

        var (name, configPort) = FromConfig(sshConfig, target);
        port ??= configPort;
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var host in new[] { target, name })
        {
            if (string.IsNullOrEmpty(host)) continue;
            if (port is not (null or "22")) result.Add($"[{host}]:{port}");
            result.Add(host);
        }
        return result;
    }

    /// <summary>The fingerprint as ssh prints it.</summary>
    public static string Fingerprint(byte[] serverKey) =>
        "SHA256:" + Convert.ToBase64String(SHA256.HashData(serverKey)).TrimEnd('=');

    private static bool IsHashOf(string entry, string name)
    {
        var parts = entry.Split('|');
        if (parts.Length != 4) return false;
        Span<byte> salt = stackalloc byte[64], hash = stackalloc byte[64];
        return Convert.TryFromBase64String(parts[2], salt, out var s) && Convert.TryFromBase64String(parts[3], hash, out var h)
            && HMACSHA1.HashData(salt[..s], Encoding.UTF8.GetBytes(name.ToLowerInvariant())).AsSpan().SequenceEqual(hash[..h]);
    }

    private static string Readable(string name) =>
        name.StartsWith('[') && name.IndexOf("]:", StringComparison.Ordinal) is > 0 and var end ? name[1..end] + name[(end + 1)..] : name;

    /// <summary>Reads HostName and Port for an alias. Only exact names, no patterns.</summary>
    private static (string? Name, string? Port) FromConfig(IEnumerable<string> lines, string alias)
    {
        string? name = null, port = null;
        var inside = false;
        foreach (var line in lines)
        {
            var words = line.Split('#')[0].Split([' ', '\t', '=', '"'], StringSplitOptions.RemoveEmptyEntries);
            if (words.Length < 2) continue;
            switch (words[0].ToLowerInvariant())
            {
                case "host": inside = words.Skip(1).Contains(alias, StringComparer.OrdinalIgnoreCase); break;
                case "match": inside = false; break;
                case "hostname" when inside: name ??= words[1].Replace("%h", alias).ToLowerInvariant(); break;
                case "port" when inside: port ??= words[1]; break;
            }
        }
        return (name, port);
    }

    private static List<string> Split(string command)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        bool quoted = false, any = false;
        foreach (var c in command)
        {
            if (c == '"') { quoted = !quoted; any = true; }
            else if (c is ' ' or '\t' && !quoted)
            {
                if (any) result.Add(current.ToString());
                current.Clear();
                any = false;
            }
            else { current.Append(c); any = true; }
        }
        if (any) result.Add(current.ToString());
        return result;
    }
}
