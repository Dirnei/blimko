using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Blimko.Ssh;
using Blimko.Updates;
using Blimko;

/// <summary>Throwaway release keys, made once with the ssh-keygen of Windows.</summary>
public sealed class ReleaseKeys : IDisposable
{
    public string Folder { get; } = Directory.CreateTempSubdirectory("blimko-keys-").FullName;
    public byte[][] Trusted { get; }

    public ReleaseKeys()
    {
        foreach (var name in new[] { "daily", "spare", "other" }) Run("-q", "-t", "ecdsa", "-b", "256", "-N", "", "-C", "test", "-f", Path.Combine(Folder, name));
        Trusted = SshSignature.ReadKeys($"# keys\n\n{Line("daily")}\n{Line("spare")}\n");
    }

    private string Line(string key) => $"release@blimko namespaces=\"{Release.Purpose}\" {File.ReadAllText(Path.Combine(Folder, key + ".pub")).Trim()}";

    public byte[] Sign(byte[] message, string key = "daily", string purpose = Release.Purpose)
    {
        var file = Path.Combine(Folder, Guid.NewGuid().ToString("N"));
        File.WriteAllBytes(file, message);
        Run("-Y", "sign", "-f", Path.Combine(Folder, key), "-n", purpose, file);
        return File.ReadAllBytes(file + ".sig");
    }

    private static void Run(params string[] args)
    {
        using var p = Process.Start(new ProcessStartInfo(OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, @"OpenSSH\ssh-keygen.exe") : "ssh-keygen", args) { CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true })!;
        var error = p.StandardError.ReadToEndAsync();
        p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, error.Result);
    }

    public void Dispose() => Directory.Delete(Folder, true);
}

public sealed class ReleaseTests(ReleaseKeys keys) : IClassFixture<ReleaseKeys>, IReleaseSource, IDisposable
{
    private const string Package = "Blimko-1.3.0-full.nupkg";
    private readonly Dictionary<string, byte[]> _online = [];
    private readonly List<string> _asked = [];
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "blimko-dl-" + Guid.NewGuid().ToString("N"));
    private bool _offline;

    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }

    public Task<Stream> OpenAsync(Version? version, string file, CancellationToken ct)
    {
        _asked.Add((version?.ToString(3) ?? "latest") + "/" + file);
        return _offline ? throw new HttpRequestException("no network") : Task.FromResult<Stream>(new MemoryStream(_online[file]));
    }

    private static byte[] ChecksumsOf(string version, params (string Name, byte[] Data)[] files) =>
        Encoding.UTF8.GetBytes($"Blimko {version}\n" + string.Concat(files.Select(f => $"{Convert.ToHexStringLower(SHA256.HashData(f.Data))}  {f.Name}\n")));

    private void Publish(string version, string key = "daily")
    {
        _online[Package] = [1, 2, 3];
        _online[Release.NotesFile] = "Notes"u8.ToArray();
        _online[Release.Checksums] = ChecksumsOf(version, (Package, _online[Package]), (Release.NotesFile, _online[Release.NotesFile]));
        _online[Release.Signature] = keys.Sign(_online[Release.Checksums], key);
    }

    private Updater Updater(string installed = "1.2.0") => new(this, keys.Trusted, installed);
    private static async Task NotVerified(Func<Task> action) => Assert.Equal(Release.NotVerified, (await Assert.ThrowsAsync<UpdateException>(action)).Message);

    [Theory]
    [InlineData("daily")]
    [InlineData("spare")]
    public async Task Signed_release_is_accepted(string key)
    {
        Publish("1.3.0", key);
        var r = (await Updater().LookAsync())!;
        Assert.Equal((new Version(1, 3, 0), "Notes"), (r.Version, r.Notes));
        Assert.Equal("https://github.com/Dirnei/blimko/compare/v1.2.0...v1.3.0", r.ChangesSince("1.2.0"));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(await Updater().DownloadAsync(r, Package, _folder)));
    }

    [Fact]
    public async Task Test_version_gets_its_stable_version()
    {
        Publish("1.3.0");
        var updater = Updater("1.3.0-test.2");
        var r = (await updater.LookAsync())!;
        Assert.Equal(new Version(1, 3, 0), r.Version);
        Assert.Equal("https://github.com/Dirnei/blimko/compare/v1.3.0-test.2...v1.3.0", r.ChangesSince(updater.Installed));
        Assert.True(File.Exists(await updater.DownloadAsync(r, Package, _folder)));
    }

    [Fact]
    public async Task Test_version_gets_no_older_version()
    {
        Publish("1.2.0");
        Assert.Null(await Updater("1.3.0-test.1").LookAsync());
        var r = (await Updater("1.1.0").LookAsync())!;
        await Assert.ThrowsAsync<UpdateException>(() => Updater("1.3.0-test.1").DownloadAsync(r, Package, _folder));
    }

    [Fact]
    public async Task Changed_checksums_are_refused()
    {
        Publish("1.3.0");
        _online[Release.Checksums][^3] ^= 1;
        await NotVerified(() => Updater().LookAsync());
    }

    [Fact]
    public async Task Changed_package_is_refused_and_not_kept()
    {
        Publish("1.3.0");
        var r = (await Updater().LookAsync())!;
        _online[Package] = [1, 2, 4];
        await NotVerified(() => Updater().DownloadAsync(r, Package, _folder));
        Assert.Empty(Directory.GetFiles(_folder));
        await NotVerified(() => Updater().DownloadAsync(r, Release.Signature, _folder)); // a file the checksums do not name
    }

    [Fact]
    public async Task Changed_notes_are_refused()
    {
        Publish("1.3.0");
        _online[Release.NotesFile] = "Other"u8.ToArray();
        await NotVerified(() => Updater().LookAsync());
    }

    [Theory]
    [InlineData("")]
    [InlineData("-----BEGIN SSH SIGNATURE-----\n-----END SSH SIGNATURE-----")]
    [InlineData("-----BEGIN SSH SIGNATURE-----\nU1NIU0lHAAAAAX////8=\n-----END SSH SIGNATURE-----")]
    [InlineData("-----BEGIN SSH SIGNATURE-----")]
    public async Task Unsigned_release_is_refused(string signature)
    {
        Publish("1.3.0");
        _online[Release.Signature] = Encoding.ASCII.GetBytes(signature);
        await NotVerified(() => Updater().LookAsync());
    }

    [Fact]
    public async Task Release_signed_with_another_key_is_refused()
    {
        Publish("1.3.0", "other");
        await NotVerified(() => Updater().LookAsync());
    }

    [Fact]
    public async Task Signature_for_another_purpose_is_refused()
    {
        Publish("1.3.0");
        _online[Release.Signature] = keys.Sign(_online[Release.Checksums], purpose: "git");
        await NotVerified(() => Updater().LookAsync());
    }

    [Theory]
    [InlineData("1.3.0")]
    [InlineData("1.2.9")]
    public async Task Same_or_older_release_is_not_offered(string version)
    {
        Publish(version);
        Assert.Null(await Updater("1.3.0").LookAsync());
    }

    [Fact]
    public async Task Older_release_cannot_be_downloaded_either()
    {
        Publish("1.3.0");
        var r = (await Updater().LookAsync())!;
        await Assert.ThrowsAsync<UpdateException>(() => Updater("1.4.0").DownloadAsync(r, Package, _folder));
    }

    [Theory]
    [InlineData("Blimko 1.3.0-test.1\n")]
    [InlineData("Blimko 1.3\n")]
    [InlineData("Other 1.3.0\n")]
    [InlineData("Blimko 1.3.0\nabc  x\n")]
    [InlineData("")]
    public async Task Signed_nonsense_is_refused(string content)
    {
        _online[Release.Checksums] = Encoding.UTF8.GetBytes(content);
        _online[Release.Signature] = keys.Sign(_online[Release.Checksums]);
        await NotVerified(() => Updater().LookAsync());
    }

    [Fact]
    public async Task Offline_is_not_the_same_as_a_wrong_signature()
    {
        _offline = true;
        Assert.Equal("Blimko could not connect to GitHub.", (await Assert.ThrowsAsync<UpdateException>(() => Updater().LookAsync())).Message);
    }

    [Fact]
    public async Task Everything_but_the_checksums_comes_from_the_signed_version()
    {
        Publish("1.3.0");
        await Updater().DownloadAsync((await Updater().LookAsync())!, Package, _folder);
        Assert.Equal(["latest/checksums.txt", "latest/checksums.txt.sig", "1.3.0/notes.md", "1.3.0/" + Package], _asked);
    }

    /// <summary>Built as in PROTOCOL.u2f, because a test cannot touch a key.</summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)] // not touched
    public void Signature_of_a_security_key(byte flags, bool expected)
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var q = ecdsa.ExportParameters(false).Q;
        static byte[] F(ReadOnlySpan<byte> d) => SshSignature.Field(d);
        static byte[] Mpint(ReadOnlySpan<byte> n) { n = n.TrimStart((byte)0); return F(n[0] > 127 ? [0, .. n] : n); }
        var type = "sk-ecdsa-sha2-nistp256@openssh.com"u8.ToArray();
        byte[] key = [.. F(type), .. F("nistp256"u8), .. F([4, .. q.X!, .. q.Y!]), .. F("ssh:"u8)];
        var message = "hello"u8.ToArray();
        byte[] inner = [.. "SSHSIG"u8, .. F("p"u8), .. F([]), .. F("sha512"u8), .. F(SHA512.HashData(message))];
        byte[] tail = [flags, 0, 0, 0, 7];
        var rs = ecdsa.SignData([.. SHA256.HashData("ssh:"u8), .. tail, .. SHA256.HashData(inner)], HashAlgorithmName.SHA256);
        byte[] signature = [.. F(type), .. F([.. Mpint(rs.AsSpan(0, 32)), .. Mpint(rs.AsSpan(32))]), .. tail];
        byte[] blob = [.. "SSHSIG"u8, 0, 0, 0, 1, .. F(key), .. F("p"u8), .. F([]), .. F("sha512"u8), .. F(signature)];
        var text = $"-----BEGIN SSH SIGNATURE-----\n{Convert.ToBase64String(blob)}\n-----END SSH SIGNATURE-----\n";
        Assert.Equal(expected, SshSignature.Verify(message, text, "p", [key]));
        Assert.False(SshSignature.Verify("hellO"u8.ToArray(), text, "p", [key]));
    }

    [Fact]
    public void Built_in_are_a_daily_and_a_spare_key() => Assert.Equal(2, Release.BuiltInKeys().DistinctBy(Convert.ToHexString).Count());

    /// <summary>"test" and a line break, signed with the real keys on two YubiKeys.</summary>
    private const string DailySignature = """
        -----BEGIN SSH SIGNATURE-----
        U1NIU0lHAAAAAQAAAI0AAAAic2stZWNkc2Etc2hhMi1uaXN0cDI1NkBvcGVuc3NoLmNvbQ
        AAAAhuaXN0cDI1NgAAAEEE5MUGzzhbFJMzj7mJtsYP3okCm9gGHloFV7l4xWeXX/DsQfs7
        XEvUgzx/uIPzTte+K/Y9XbF6i64c+NBcA89L6wAAABJzc2g6YmxpbWtvLXJlbGVhc2UAAA
        AOYmxpbWtvLXJlbGVhc2UAAAAAAAAABnNoYTUxMgAAAHkAAAAic2stZWNkc2Etc2hhMi1u
        aXN0cDI1NkBvcGVuc3NoLmNvbQAAAEoAAAAhAIkx5qIl6MqdMqoM8eD63TIwQkjZwPfGdj
        oXdHETAiSVAAAAIQCumRGK0Sm+gxIdhLmFwGCt78IKMU6HkTKogC4VDBozhQEAAAAJ
        -----END SSH SIGNATURE-----
        """;

    private const string SpareSignature = """
        -----BEGIN SSH SIGNATURE-----
        U1NIU0lHAAAAAQAAAI0AAAAic2stZWNkc2Etc2hhMi1uaXN0cDI1NkBvcGVuc3NoLmNvbQ
        AAAAhuaXN0cDI1NgAAAEEESCmXKUIJ9cMLR7jgwH6DdPkFXAmuQNJtJRY9l4iiK9dflEpr
        eg6182y9TKsCYkfMGqz7jFnMokd5qrP0YUH9HgAAABJzc2g6YmxpbWtvLXJlbGVhc2UAAA
        AOYmxpbWtvLXJlbGVhc2UAAAAAAAAABnNoYTUxMgAAAHkAAAAic2stZWNkc2Etc2hhMi1u
        aXN0cDI1NkBvcGVuc3NoLmNvbQAAAEoAAAAhAK3jqtDHExaTpahtX6G4yC1KtQ0Cx3LI0x
        h3+ujb/T5MAAAAIQCdQOwFBTgHSxbcPm7xJO4EzbT0ZzF3UWEvb0h8T8z5vQEAAAAI
        -----END SSH SIGNATURE-----
        """;

    [Theory]
    [InlineData(DailySignature, 0)]
    [InlineData(SpareSignature, 1)]
    public void Real_signature_is_accepted_for_its_own_key_only(string signature, int key)
    {
        var keys = Release.BuiltInKeys();
        Assert.True(SshSignature.Verify("test\r\n"u8.ToArray(), signature, Release.Purpose, [keys[key]]));
        Assert.False(SshSignature.Verify("Test\r\n"u8.ToArray(), signature, Release.Purpose, [keys[key]]));
        Assert.False(SshSignature.Verify("test\r\n"u8.ToArray(), signature, Release.Purpose, [keys[1 - key]]));
    }
}

public class UpdateScheduleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Looks_once_a_day_unless_switched_off()
    {
        Assert.True(UpdateSchedule.IsDue(new(), Now));
        Assert.False(UpdateSchedule.IsDue(new() { LastUpdateCheck = Now.AddHours(-23) }, Now));
        Assert.True(UpdateSchedule.IsDue(new() { LastUpdateCheck = Now.AddHours(-24) }, Now));
        Assert.True(UpdateSchedule.IsDue(new() { LastUpdateCheck = Now.AddDays(300) }, Now)); // the clock was wrong
        Assert.False(UpdateSchedule.IsDue(new() { LookForUpdates = false }, Now));
    }

    [Fact]
    public void Later_hides_this_version_until_the_next_day()
    {
        var s = UpdateSchedule.Later(new(), new(1, 3, 0), Now);
        Assert.True(UpdateSchedule.IsHidden(s, new(1, 3, 0), Now.AddMinutes(1)));
        Assert.False(UpdateSchedule.IsHidden(s, new(1, 3, 1), Now.AddMinutes(1)));
        Assert.False(UpdateSchedule.IsHidden(s, new(1, 3, 0), new DateTimeOffset(Now.ToLocalTime().Date.AddDays(1)).AddSeconds(1)));
    }
}
