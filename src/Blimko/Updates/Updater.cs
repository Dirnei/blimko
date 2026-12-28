using System.Net.Http.Headers;
using Blimko.Checks;
using Blimko.Ssh;

namespace Blimko.Updates;

public interface IReleaseSource
{
    /// <param name="version">Null means the newest release.</param>
    Task<Stream> OpenAsync(Version? version, string file, CancellationToken ct);
}

/// <summary>Drafts and test versions are not reachable through "latest", so they are never found.</summary>
public sealed class GitHubSource : IReleaseSource
{
    private static readonly HttpClient Http = Create();

    private static HttpClient Create()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) }; // until the answer begins
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Blimko", Log.Version));
        return http;
    }

    public async Task<Stream> OpenAsync(Version? version, string file, CancellationToken ct)
    {
        var r = await Http.GetAsync($"{Release.Project}/releases/{(version is null ? "latest/download" : "download/v" + version.ToString(3))}/{file}",
            HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        r.EnsureSuccessStatusCode();
        return await r.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
    }
}

/// <summary>A folder with the files of one release, for tests.</summary>
public sealed class FolderSource(string folder) : IReleaseSource
{
    public Task<Stream> OpenAsync(Version? version, string file, CancellationToken ct) => Task.FromResult<Stream>(File.OpenRead(Path.Combine(folder, file)));
}

/// <summary>Finds and downloads new versions. It installs nothing.</summary>
/// <param name="installed">For example 1.2.0 or 1.2.0-test.1.</param>
public sealed class Updater(IReleaseSource source, IReadOnlyCollection<byte[]> keys, string installed)
{
    private const int MaxText = 256 * 1024;
    private const long MaxPackage = 1L << 30;

    private readonly Version _number = Release.ParseVersion(installed.Split('-')[0]) ?? throw new ArgumentException("Not a version: " + installed, nameof(installed));

    public string Installed => installed;

    /// <summary>The stable version comes after its test versions, which have the same number.</summary>
    private bool IsNewer(Version version) => version > _number || (version == _number && installed.Contains('-'));

    /// <summary>Returns the newest release, or null when it is not newer than the installed version.</summary>
    /// <exception cref="UpdateException"/>
    public async Task<Release?> LookAsync(CancellationToken ct = default)
    {
        try
        {
            var release = Release.Read(await ReadAsync(null, Release.Checksums, ct).ConfigureAwait(false), await ReadAsync(null, Release.Signature, ct).ConfigureAwait(false), keys);
            if (!IsNewer(release.Version)) return null;
            var notes = await ReadAsync(release.Version, Release.NotesFile, ct).ConfigureAwait(false);
            release.Check(Release.NotesFile, new MemoryStream(notes));
            release.Notes = System.Text.Encoding.UTF8.GetString(notes);
            return release;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException) { throw new UpdateException("Blimko could not connect to GitHub.", e); }
    }

    /// <summary>Downloads the package and checks it. The file only gets its name when it is the right one.</summary>
    /// <exception cref="UpdateException"/>
    public async Task<string> DownloadAsync(Release release, string package, string folder, Action<int>? progress = null, CancellationToken ct = default)
    {
        if (!IsNewer(release.Version)) throw new UpdateException("The update is not newer than the installed version.");
        var file = Path.Combine(folder, package);
        try
        {
            Directory.CreateDirectory(folder);
            await using (var from = await source.OpenAsync(release.Version, package, ct).ConfigureAwait(false))
            await using (var to = File.Create(file + ".part"))
                await CopyAsync(from, to, MaxPackage, progress, ct).ConfigureAwait(false);
            await using (var part = File.OpenRead(file + ".part")) release.Check(package, part);
            File.Move(file + ".part", file, overwrite: true);
            return file;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException) { throw new UpdateException("The download failed. " + e.Message, e); }
        finally { File.Delete(file + ".part"); }
    }

    private async Task<byte[]> ReadAsync(Version? version, string file, CancellationToken ct)
    {
        await using var from = await source.OpenAsync(version, file, ct).ConfigureAwait(false);
        using var to = new MemoryStream();
        await CopyAsync(from, to, MaxText, null, ct).ConfigureAwait(false);
        return to.ToArray();
    }

    private static async Task CopyAsync(Stream from, Stream to, long limit, Action<int>? progress, CancellationToken ct)
    {
        var buffer = new byte[128 * 1024];
        long done = 0;
        var megabytes = 0;
        while (true)
        {
            // A connection that hangs must not hold the update for ever.
            var n = await from.ReadAsync(buffer, ct).AsTask().WaitAsync(TimeSpan.FromSeconds(60), ct).ConfigureAwait(false);
            if (n == 0) return;
            if ((done += n) > limit) throw new IOException("The file is too large.");
            await to.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
            if (done >> 20 > megabytes) progress?.Invoke(megabytes = (int)(done >> 20));
        }
    }
}

/// <summary>When to look, and whether a version is shown.</summary>
public static class UpdateSchedule
{
    public static bool IsDue(Settings s, DateTimeOffset now) =>
        s.LookForUpdates && (s.LastUpdateCheck is not { } last || now - last >= TimeSpan.FromDays(1) || last > now); // the clock was changed

    /// <summary>"Later" hides a version until the next day. A newer one is shown at once.</summary>
    public static bool IsHidden(Settings s, Version version, DateTimeOffset now) => s.HiddenUpdate == version.ToString(3) && now < s.HiddenUntil;

    public static Settings Later(Settings s, Version version, DateTimeOffset now)
    {
        var tomorrow = now.ToLocalTime().Date.AddDays(1);
        return s with { HiddenUpdate = version.ToString(3), HiddenUntil = new DateTimeOffset(tomorrow) };
    }
}
