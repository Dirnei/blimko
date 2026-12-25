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
        var session = QuitMarker.CurrentSession();
        var quit = new QuitMarker(instance, session);
        if (args.Contains("--task"))
        {
            if (quit.IsSet) return 0;
        }
        else quit.Clear();

        var log = new Log(instance.LogFile, "bridge");
        log.LogCrashes();

        var gnuPgFolder = GnuPg.FindBin();
        var parts = new BridgeParts(new PageantWindow(), new GnuPg(gnuPgFolder, log.Write), new ProcessTable(), new PinentryWindow(),
            new SshFiles(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)), quit.Set);

        Bridge bridge;
        try { bridge = new(instance, parts, log, ReaderWatch.IsKeyPresent()); }
        catch (AlreadyRunningException) { return 0; }
        catch (ForeignPipeException e)
        {
            log.Write(e.Message);
            return 1;
        }

        var marker = new RunMarker(Path.Combine(instance.DataFolder, "running"));
        log.Write($"started, version {Log.Version}, GnuPG in {gnuPgFolder ?? "(not found)"}{(marker.Begin(session) is { } before ? "; " + before : "")}");
        ReaderWatch.Start(bridge.KeyChanged);
        var reason = await bridge.RunAsync();
        log.Write("stopped: " + reason);
        marker.End();
        return 0;
    }
}
