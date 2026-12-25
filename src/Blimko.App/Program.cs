using System.Windows;
using Blimko.Core;
using Blimko.Core.Setup;

namespace Blimko.App;

internal static class Program
{
    /// <summary>
    /// "--autostart" is used at sign-in, "--background" by the commands. Without them the user started the
    /// app, so the window opens and an earlier Quit no longer counts.
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        var instance = Instance.FromArgs(ref args);
        if (instance.IsDefault && Instance.OfSetupApp(Environment.ProcessPath!) is { } own) instance = own;
        SetupHooks.Run(instance); // ends here when the setup program started it
        var log = new Log(instance.LogFile, "app");
        log.LogCrashes();

        var byUser = !args.Contains("--autostart") && !args.Contains("--background");
        using var quit = new EventWaitHandle(false, EventResetMode.AutoReset, AppSignal.Name(instance, AppSignal.Quit));
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, AppSignal.Name(instance, AppSignal.Show), out var first);
        if (!first)
        {
            if (byUser) show.Set();
            return 0;
        }
        if (args.Contains("--autostart") && new QuitMarker(instance, QuitMarker.CurrentSession()).IsSet) return 0;

        System.Windows.Forms.Application.SetColorMode(System.Windows.Forms.SystemColorMode.System); // the tray menu
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) => log.Write("crashed: " + e.Exception);
        var shell = new Shell(app, instance, log);
        ThreadPool.RegisterWaitForSingleObject(show, (_, _) => app.Dispatcher.BeginInvoke(shell.ShowStatus), null, Timeout.Infinite, false);
        ThreadPool.RegisterWaitForSingleObject(quit, (_, _) => app.Dispatcher.BeginInvoke(() => app.Shutdown()), null, Timeout.Infinite, false);
        using var update = instance.IsDefault ? null : new EventWaitHandle(false, EventResetMode.AutoReset, AppSignal.Name(instance, AppSignal.Update));
        if (update is not null) ThreadPool.RegisterWaitForSingleObject(update, (_, _) => app.Dispatcher.BeginInvoke(shell.UpdateNow), null, Timeout.Infinite, false);
        app.Startup += (_, _) => shell.Start(byUser);
        app.Exit += (_, _) => shell.Dispose();
        return app.Run();
    }
}
