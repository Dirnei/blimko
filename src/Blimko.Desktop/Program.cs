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
        if (!OperatingSystem.IsWindows() && Path.GetFileName(Environment.ProcessPath) == "blimko-pin") return PinRole.Run(args, Build("blimko-pin"));
        var instance = Instance.FromArgs(ref args);
        if (OperatingSystem.IsWindows() && instance.IsDefault && Instance.OfSetupApp(Environment.ProcessPath!) is { } own) instance = own;
        SetupHooks.Run(instance); // ends here when the setup program started it
        var log = new Log(instance.LogFile, "app");
        log.LogCrashes();

        var byUser = !args.Contains("--autostart") && !args.Contains("--background");
        using var signal = Claim();
        if (signal is null)
        {
            if (byUser) AppSignal.Send(instance, AppSignal.Show);
            return 0;
        }
        if (OperatingSystem.IsWindows() && args.Contains("--autostart") && new QuitMarker(instance, QuitMarker.CurrentSession()).IsSet) return 0;

        Shell? shell = null;
        var result = Build().StartWithClassicDesktopLifetime(args, desktop =>
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            desktop.Startup += (_, _) =>
            {
                Dispatcher.UIThread.UnhandledException += (_, e) => log.Write("crashed: " + e.Exception);
                shell = new Shell(() => desktop.Shutdown(), instance, log);
                signal.Listen(what => Dispatcher.UIThread.Post(() =>
                {
                    if (what == AppSignal.Show) shell.ShowStatus();
                    else if (what == AppSignal.Quit) desktop.Shutdown();
                    else if (what == AppSignal.Update && !instance.IsDefault) shell.UpdateNow();
                }));
                shell.Start(byUser);
            };
            desktop.Exit += (_, _) => shell?.Dispose();
        });
        return result;

        AppSignal? Claim()
        {
            var s = AppSignal.Claim(instance);
            // After an update on Linux or macOS the old app may need a moment to end.
            for (var i = 0; i < 50 && s is null && !byUser && !OperatingSystem.IsWindows(); i++)
            {
                Thread.Sleep(100);
                s = AppSignal.Claim(instance);
            }
            return s;
        }
    }

    // A few pages of text do not need the graphics card, its memory and its drivers.
    private static AppBuilder Build(string kind = "blimko") => AppBuilder.Configure<App>().UsePlatformDetect()
        .With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Software] })
        .With(new X11PlatformOptions { RenderingMode = [X11RenderingMode.Software], WmClass = kind })
        .With(new AvaloniaNativePlatformOptions { RenderingMode = [AvaloniaNativeRenderingMode.Software] })
        .With(new MacOSPlatformOptions { ShowInDock = false }); // it lives in the menu bar
}
