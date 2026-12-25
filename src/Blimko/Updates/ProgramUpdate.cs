using System.Diagnostics;
using Blimko.Install;
using Blimko.Link;
using Blimko.Wsl;

namespace Blimko.Updates;

public enum ProgramUpdateResult { NotNeeded, Done, Postponed, Undone }

/// <summary>
/// After the app was updated, this brings the bridge, the commands and the WSL helper to the same version. They live
/// outside of the app's folder, because an update of the app ends every program in there.
/// </summary>
/// <param name="source">The folder with the new programs.</param>
public sealed class ProgramUpdate(Instance instance, string source, Action<string> log, IWslHost wsl)
{
    /// <summary>How long an open login may hold up the update.</summary>
    public TimeSpan Patience { get; init; } = TimeSpan.FromMinutes(2);
    public TimeSpan AnswerWithin { get; init; } = TimeSpan.FromSeconds(30);

    private string NewVersion => VersionIn(source);
    public bool IsNeeded => Directory.Exists(source) && (!File.Exists(instance.BridgeExe) || VersionIn(instance.BinFolder) != NewVersion);
    private readonly IRegistration _registration = Registration.Of(instance);

    /// <param name="again">Also when this version did not start before.</param>
    public async Task<ProgramUpdateResult> RunAsync(bool again = false)
    {
        FileSwap.CleanUp(instance.BinFolder);
        if (!IsNeeded) return ProgramUpdateResult.NotNeeded;
        var version = NewVersion;
        var settings = Settings.Read(instance);
        if (settings.FailedPrograms == version && !again) return ProgramUpdateResult.Undone;

        // Everything that takes time or can fail easily happens while the old bridge still works.
        var staging = Path.Combine(instance.ProgramFolder, "new");
        try
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            Installer.Copy(source, staging);
            Directory.CreateDirectory(instance.BinFolder);
            if (!await WaitUntilIdleAsync(instance, Patience).ConfigureAwait(false))
            {
                log("the update of the programs is postponed, a request is open");
                return ProgramUpdateResult.Postponed;
            }

            var watch = Stopwatch.StartNew();
            _registration.ReleaseBridge(); // it would start the old bridge again while the files are replaced
            await Starter.StopAsync(instance, app: false).ConfigureAwait(false);
            FileSwap swap;
            try { swap = FileSwap.MoveAll(staging, instance.BinFolder); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                log("the programs could not be replaced: " + e.Message);
                Start(settings);
                return Failed(version);
            }

            if (!await StartsAsync(settings).ConfigureAwait(false))
            {
                log($"the bridge {version} does not answer, so the previous one is started again");
                _registration.ReleaseBridge();
                await Starter.StopAsync(instance, app: false).ConfigureAwait(false);
                swap.Undo();
                Start(settings);
                return Failed(version);
            }
            log($"the programs were updated to {version} in {watch.ElapsedMilliseconds} ms");
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        if (settings.FailedPrograms is not null) Settings.Update(instance, s => s with { FailedPrograms = null });
        FileSwap.CleanUp(instance.BinFolder);
        foreach (var name in settings.WslSystems)
            log(new WslSetup(instance, wsl).SwitchOn(name) is { Ok: false } r ? $"{name}: {r.Message}" : $"{name} was updated");
        return ProgramUpdateResult.Done;
    }

    /// <summary>Waits until no login is open. A bridge that does not run or answer has none.</summary>
    public static async Task<bool> WaitUntilIdleAsync(Instance instance, TimeSpan patience)
    {
        var watch = Stopwatch.StartNew();
        while (await ControlClient.OpenRequestsAsync(instance.ControlPipe, TimeSpan.FromSeconds(2), null).ConfigureAwait(false) is { Length: > 0 })
        {
            if (watch.Elapsed >= patience) return false;
            await Task.Delay(250).ConfigureAwait(false);
        }
        return true;
    }

    private void Start(Settings settings)
    {
        _registration.SetAutostart(settings.StartWithWindows);
        Starter.StartBridge(instance);
    }

    private async Task<bool> StartsAsync(Settings settings)
    {
        try { Start(settings); }
        catch (System.ComponentModel.Win32Exception e) { log(e.Message); return false; } // for example blocked by a virus scanner
        return await ControlClient.GetStateAsync(instance.ControlPipe, AnswerWithin).ConfigureAwait(false) is not null;
    }

    private ProgramUpdateResult Failed(string version)
    {
        Settings.Update(instance, s => s with { FailedPrograms = version });
        return ProgramUpdateResult.Undone;
    }

    /// <summary>Only programs of Windows say their version, so the build writes it into a file for the others.</summary>
    private static string VersionIn(string folder)
    {
        if (OperatingSystem.IsWindows()) return FileVersionInfo.GetVersionInfo(Path.Combine(folder, "blimko-bridge.exe")).ProductVersion ?? "";
        try { return File.ReadAllText(Path.Combine(folder, "version")).Trim(); }
        catch (IOException) { return ""; }
    }
}
