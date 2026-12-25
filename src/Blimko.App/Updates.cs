using System.Diagnostics;
using System.IO;
using System.Windows;
using Blimko.Core;
using Blimko.Core.Setup;
using Blimko.Core.Updates;
using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace Blimko.App;

/// <summary>Blimko finds and checks a new version itself. Velopack only gets a package whose signature was valid.</summary>
internal sealed class Updates(Instance instance, Application app, Log log) : IUpdates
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
        if (!manager.IsInstalled) throw new UpdateException("This Blimko was built from source. Download the setup program from GitHub.");

        var folder = Path.Combine(instance.DataFolder, "update");
        try
        {
            var shown = new Progress<int>(mb => progress($"Downloading… {mb} MB")); // back on the window's thread
            var file = await Task.Run(() => _updater.DownloadAsync(release, $"{instance.PackageId}-{release.Version.ToString(3)}-full.nupkg", folder, ((IProgress<int>)shown).Report));
            var package = await VelopackAsset.FromNupkgGenerateChecksumAsync(file);
            manager = Manager(new CheckedFile(file));
            await manager.DownloadUpdatesAsync(new UpdateInfo(package, false));

            progress("Waiting for open logins…");
            if (!await Task.Run(() => ProgramUpdate.WaitUntilIdleAsync(instance, TimeSpan.FromMinutes(2)))) throw new UpdateException("Postponed. A login is still open.");
            log.Write($"installing {release.Version.ToString(3)}");
            manager.WaitExitThenApplyUpdates(package, silent: true, restart: true, ["--background"]);
            app.Shutdown();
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

/// <summary>What the setup program runs without a window. Velopack ends it after 30 seconds.</summary>
internal static class SetupHooks
{
    /// <summary>The bridge, the commands and the WSL helper inside of the package.</summary>
    public static string Programs => Path.Combine(AppContext.BaseDirectory, "bin");

    public static void Run(Instance instance) => VelopackApp.Build()
        .SetAutoApplyOnStartup(false) // nothing is installed without the user
        .OnAfterInstallFastCallback(_ => Guarded(instance, "install", log => new Installer(instance, log.Write, _ => null).InstallFromSetupAsync(Programs)))
        .OnBeforeUninstallFastCallback(_ =>
        {
            // "blimko uninstall" has cleaned up already when it started this.
            if (Directory.Exists(instance.DataFolder)) Guarded(instance, "uninstall", log => UninstallAsync(instance, log));
        })
        .Run();

    /// <summary>
    /// In a program of its own, because WSL may need longer than Velopack waits. When something is left, that program and
    /// the settings stay, so "blimko uninstall" can be run again.
    /// </summary>
    private static async Task UninstallAsync(Instance instance, Log log)
    {
        if (!File.Exists(instance.CliExe)) return;
        AppSignal.Send(instance, AppSignal.Quit);
        using var p = Process.Start(new ProcessStartInfo(instance.CliExe, ("uninstall --keep-app " + instance.Arguments).Trim()) { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() })!;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        try { await p.WaitForExitAsync(limit.Token); }
        catch (OperationCanceledException) { log.Write("uninstall goes on in the background"); }
    }

    private static void Guarded(Instance instance, string what, Func<Log, Task> action)
    {
        var log = new Log(instance.LogFile, "setup");
        try { Task.Run(() => action(log)).Wait(); }
        catch (Exception e) { log.Write($"{what} failed: {e}"); }
    }
}
