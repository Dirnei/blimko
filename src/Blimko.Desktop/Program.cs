using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Blimko.Install;

namespace Blimko.Desktop;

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
        using var update = instance.IsDefault ? null : new EventWaitHandle(false, EventResetMode.AutoReset, AppSignal.Name(instance, AppSignal.Update));

        Shell? shell = null;
        var result = Build().StartWithClassicDesktopLifetime(args, desktop =>
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            desktop.Startup += (_, _) =>
            {
                Dispatcher.UIThread.UnhandledException += (_, e) => log.Write("crashed: " + e.Exception);
                shell = new Shell(() => desktop.Shutdown(), instance, log);
                On(show, shell.ShowStatus);
                On(quit, () => desktop.Shutdown());
                if (update is not null) On(update, shell.UpdateNow);
                shell.Start(byUser);
            };
            desktop.Exit += (_, _) => shell?.Dispose();
        });
        return result;

        static void On(EventWaitHandle signal, Action action) =>
            ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => Dispatcher.UIThread.Post(action), null, Timeout.Infinite, false);
    }

    // A few pages of text do not need the graphics card, its memory and its drivers.
    private static AppBuilder Build() => AppBuilder.Configure<App>().UsePlatformDetect().With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Software] });
}
