using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Blimko;
using Blimko.Desktop;

/// <summary>Draws real windows without showing them. All tests share its thread, as in the app.</summary>
internal static class Screen
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(Screen));
    private static string Pictures => Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "pictures")).FullName;

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new() { UseHeadlessDrawing = false });

    public static void Run(Action test) => Session.Dispatch(test, default).GetAwaiter().GetResult();
    public static void Run(Func<Task> test) => Session.Dispatch(async () => { await test(); return true; }, default).GetAwaiter().GetResult();

    /// <summary>The icon in the taskbar, or on Linux and macOS a tray that nobody sees.</summary>
    public static Tray Tray() => OperatingSystem.IsWindows() ? new Blimko.Desktop.TrayIcon() : new SystemTray();

    public static MainWindow Open(MainModel model, Palette colors)
    {
        var w = new MainWindow(model, colors);
        w.Show();
        Settle(w);
        return w;
    }

    public static void Settle(Window w)
    {
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    public static void Picture(Window w, string name)
    {
        Settle(w);
        using var frame = w.CaptureRenderedFrame()!;
        frame.Save(Path.Combine(Pictures, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }

    public static List<T> All<T>(Visual root) => [.. root.GetVisualDescendants().OfType<T>()];
}
