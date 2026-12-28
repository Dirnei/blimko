using System.Diagnostics;
using Velopack.Logging;
using Velopack.Sources;
using Velopack;

namespace Blimko.Updates;

/// <summary>Blimko finds and checks a new version itself. Velopack only gets a package whose signature was valid.</summary>
public sealed class AppUpdates(Instance instance, Action quit, Log log) : IUpdates
{
    private readonly Updater _updater = new(Source(instance), Keys(instance), Release.ParseVersion(Log.Version)!);
    private Release? _found;

    // Only test instances can get their updates from somewhere else.
    private static string TestFolder(Instance instance) => Path.Combine(instance.DataFolder, "test-release");
    private static IReleaseSource Source(Instance instance) => instance.IsDefault ? new GitHubSource() : new FolderSource(TestFolder(instance));
    private static byte[][] Keys(Instance instance) =>
        !instance.IsDefault && Path.Combine(TestFolder(instance), "release-keys") is var file && File.Exists(file) ? SshSignature.ReadKeys(File.ReadAllText(file)) : Release.BuiltInKeys();

    public async Task<Offer?> LookAsync()
    {
        try
        {
            _found = await Task.Run(() => _updater.LookAsync());
            log.Write("looked for updates: " + (_found is null ? "none" : _found.Version.ToString(3)));
            return _found is { } r ? new(r.Version, r.Notes, r.ChangesSince(_updater.Installed)) : null;
        }
        catch (UpdateException e)
        {
            log.Write($"looking for updates failed: {e.Message} {e.InnerException?.Message}");
            throw;
        }
    }

    public async Task InstallAsync(Offer offer, Action<string> progress)
    {
        if (_found is not { } release || release.Version != offer.Version) throw new UpdateException("Look for updates again.");
        var manager = Manager(new NoSource());
        if (!manager.IsInstalled) throw new UpdateException("This Blimko is a build from source. Download Blimko from GitHub.");

        var folder = Path.Combine(instance.DataFolder, "update");
        try
        {
            var shown = new Progress<int>(mb => progress($"Downloading… {mb} MB")); // back on the window's thread
            var file = await Task.Run(() => _updater.DownloadAsync(release, $"{instance.PackageId}-{release.Version.ToString(3)}-{(OperatingSystem.IsWindows() ? "" : OperatingSystem.IsMacOS() ? "osx-" : "linux-")}full.nupkg", folder, ((IProgress<int>)shown).Report));
            var package = await VelopackAsset.FromNupkgGenerateChecksumAsync(file);
            manager = Manager(new CheckedFile(file));
            await manager.DownloadUpdatesAsync(new UpdateInfo(package, false));

            progress("Blimko waits for open logins…");
            if (!await Task.Run(() => ProgramUpdate.WaitUntilIdleAsync(instance, TimeSpan.FromMinutes(2)))) throw new UpdateException("Postponed. A login is still open.");
            log.Write($"installing {release.Version.ToString(3)}");
            manager.WaitExitThenApplyUpdates(package, silent: true, restart: true, ["--background", .. OperatingSystem.IsWindows() ? [] : instance.Arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries)]);
            quit();
        }
        catch (Exception e) when (e is not UpdateException)
        {
            log.Write("the update failed: " + e);
            throw new UpdateException("The update failed. " + e.Message, e);
        }
        finally { try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch (IOException) { } }
    }

    public void Open(string url)
    {
        using var p = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private static UpdateManager Manager(IUpdateSource source) => new(source);

    private class NoSource : IUpdateSource
    {
        public Task<VelopackAssetFeed> GetReleaseFeed(IVelopackLogger logger, string? appId, string channel, Guid? stagingId = null, VelopackAsset? latestLocalRelease = null) => Task.FromResult(new VelopackAssetFeed());
        public virtual Task DownloadReleaseEntry(IVelopackLogger logger, VelopackAsset releaseEntry, string localFile, Action<int> progress, CancellationToken cancelToken = default) => throw new NotSupportedException();
    }

    private sealed class CheckedFile(string file) : NoSource
    {
        public override Task DownloadReleaseEntry(IVelopackLogger logger, VelopackAsset releaseEntry, string localFile, Action<int> progress, CancellationToken cancelToken = default)
        {
            File.Copy(file, localFile, overwrite: true);
            return Task.CompletedTask;
        }
    }
}
