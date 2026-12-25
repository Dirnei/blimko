using System.Diagnostics;
using Velopack;

namespace Blimko.Install;

/// <summary>What the setup program runs without a window. Velopack ends it after 30 seconds.</summary>
public static class SetupHooks
{
    /// <summary>The bridge, the commands and the WSL helper inside of the package.</summary>
    public static string Programs => Path.Combine(AppContext.BaseDirectory, "bin");

    public static void Run(Instance instance)
    {
        if (OperatingSystem.IsWindows()) RunInWindows(instance);
        else VelopackApp.Build().SetAutoApplyOnStartup(false).Run(); // there is no setup program
    }

    private static void RunInWindows(Instance instance) => VelopackApp.Build()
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
