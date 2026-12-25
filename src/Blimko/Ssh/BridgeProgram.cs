using System.Runtime.InteropServices;
using Blimko.Activity;
using Blimko.Install;
using Blimko.Repair;

namespace Blimko.Ssh;

/// <summary>The scheduled task starts this every minute with --task. It ends at once if a bridge runs already or if
/// the user chose Quit in this Windows session.</summary>
public static class BridgeProgram
{
    public static async Task<int> RunAsync(string[] args)
    {
        var instance = Instance.FromArgs(ref args);
        var session = Here.Session();
        // Only the task of Windows needs it. systemd and launchd know from the exit code that the user chose Quit.
        var quit = OperatingSystem.IsWindows() ? new QuitMarker(instance, session) : null;
        if (args.Contains("--task"))
        {
            if (quit?.IsSet == true) return 0;
        }
        else quit?.Clear();

        var log = new Log(instance.LogFile, "bridge");
        log.LogCrashes();

        var gnuPgFolder = GnuPg.FindBin();
        var gnuPg = new GnuPg(gnuPgFolder, log.Write);
        var parts = new BridgeParts(OperatingSystem.IsWindows() ? new PageantWindow() : new AgentSocket(gnuPg), gnuPg, new ProcessTable(), new PinentryWindow(),
            new SshFiles(Here.Home), () => quit?.Set());
        // Tests have no YubiKey.
        string? devices = Path.Combine(instance.DataFolder, "test-usb");
        if (instance.IsDefault || !Directory.Exists(devices)) devices = null;

        Bridge bridge;
        try { bridge = new(instance, parts, log, ReaderWatch.IsKeyPresent(devices)); }
        catch (AlreadyRunningException) { return 0; }
        catch (ForeignPipeException e)
        {
            log.Write(e.Message);
            return 1;
        }

        var marker = new RunMarker(Path.Combine(instance.DataFolder, "running"));
        log.Write($"started, version {Log.Version}, GnuPG in {gnuPgFolder ?? "(not found)"}{(marker.Begin(session) is { } before ? "; " + before : "")}");
        ReaderWatch.Start(bridge.KeyChanged, devices);
        if (OperatingSystem.IsMacOS()) new MacRegistration(instance).SetForDesktopAgain();
        var ended = false;
        using var signal = OperatingSystem.IsWindows() ? null : PosixSignalRegistration.Create(PosixSignal.SIGTERM, c =>
        {
            (c.Cancel, ended) = (true, true);
            bridge.Stop();
        });
        var reason = await bridge.RunAsync();
        log.Write("stopped: " + (ended ? "ended by the system or another program" : reason));
        marker.End();
        return ended ? 143 : 0; // with 0 it would not be started again
    }
}
