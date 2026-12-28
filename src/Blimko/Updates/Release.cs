using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Text;
using Blimko.Checks;
using Blimko.Ssh;

namespace Blimko.Updates;

/// <summary>The message is meant for the user.</summary>
public sealed class UpdateException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// The checksums of a release whose signature is valid. There is no other way to get one, so nothing can be installed
/// from a release that was not checked.
/// </summary>
public sealed partial class Release
{
    /// <summary>What the release keys sign, so that a signature made for something else does not count.</summary>
    public const string Purpose = "blimko-release";
    public const string Checksums = "checksums.txt", Signature = "checksums.txt.sig", NotesFile = "notes.md";
    public const string NotVerified = "The signature of the update is not valid. Blimko installed nothing.";
    public const string Project = "https://github.com/Dirnei/blimko";

    private readonly Dictionary<string, string> _files;

    public Version Version { get; }
    public string Notes { get; internal set; } = "";

    private Release(Version version, Dictionary<string, string> files) => (Version, _files) = (version, files);

    /// <summary>The keys that are built into this version.</summary>
    public static byte[][] BuiltInKeys()
    {
        using var r = new StreamReader(typeof(Release).Assembly.GetManifestResourceStream("release-keys")!);
        return SshSignature.ReadKeys(r.ReadToEnd());
    }

    /// <exception cref="UpdateException">The signature or the content is not valid.</exception>
    public static Release Read(byte[] checksums, byte[] signature, IEnumerable<byte[]> keys)
    {
        if (!SshSignature.Verify(checksums, Encoding.ASCII.GetString(signature), Purpose, keys)) throw new UpdateException(NotVerified);
        var lines = Encoding.UTF8.GetString(checksums).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();
        if (lines.Length == 0 || !lines[0].StartsWith("Blimko ") || ParseVersion(lines[0]["Blimko ".Length..]) is not { } version) throw new UpdateException(NotVerified);
        var files = new Dictionary<string, string>();
        foreach (var line in lines[1..])
            if (!Line().IsMatch(line) || !files.TryAdd(line[66..], line[..64])) throw new UpdateException(NotVerified);
        return new(version, files);
    }

    /// <summary>Only stable versions such as 1.3.0. A test version is never offered as an update.</summary>
    public static Version? ParseVersion(string text) => Stable().IsMatch(text) && Version.TryParse(text, out var v) ? v : null;

    /// <exception cref="UpdateException">The content is not that of the release.</exception>
    public void Check(string name, Stream content)
    {
        if (!_files.TryGetValue(name, out var expected) || Convert.ToHexStringLower(SHA256.HashData(content)) != expected) throw new UpdateException(NotVerified);
    }

    public string ChangesSince(Version installed) => $"{Project}/compare/v{installed.ToString(3)}...v{Version.ToString(3)}";

    [GeneratedRegex(@"\A[0-9a-f]{64}  [A-Za-z0-9._-]+\z")]
    private static partial Regex Line();
    [GeneratedRegex(@"\A(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\z")]
    private static partial Regex Stable();
}
