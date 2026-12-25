using Avalonia.Controls;
using Avalonia.Threading;
using Blimko.Checks;

namespace Blimko.Desktop;

/// <summary>The tray icon for Linux and macOS. Some desktops, such as GNOME, show none. Then the window opens when Blimko is started again.</summary>
internal sealed class SystemTray : Tray
{
    private readonly Dictionary<Mood, WindowIcon> _faces = Enum.GetValues<Mood>().ToDictionary(m => m, m => new WindowIcon(typeof(SystemTray).Assembly.GetManifestResourceStream(FileName(m))!));
    private readonly Avalonia.Controls.TrayIcon _icon = new();
    private string _shown = "";

    public SystemTray() => _icon.Clicked += (_, _) => Clicked();

    protected override void Show()
    {
        if (View is not { } view) return;
        _icon.Icon = _faces[view.Mood];
        _icon.ToolTipText = view.Tooltip;
        // A new menu closes the one the user may have open.
        var texts = string.Join('\n', Menu.Select(i => i.Text));
        if (texts == _shown) return;
        _shown = texts;
        var menu = new NativeMenu();
        foreach (var item in Menu)
        {
            if (item.Text == "") { menu.Add(new NativeMenuItemSeparator()); continue; }
            var entry = new NativeMenuItem(item.Text) { IsEnabled = item.Click is not null };
            if (item.Click is { } click) entry.Click += (_, _) => Dispatcher.UIThread.Post(click);
            menu.Add(entry);
        }
        _icon.Menu = menu;
    }

    public override bool Notify(string title, string text)
    {
        _ = Task.Run(() => OperatingSystem.IsMacOS()
            // The texts are arguments, so nothing in them can be a command.
            ? Tool.Run("/usr/bin/osascript", ["-e", "on run argv", "-e", "display notification (item 2 of argv) with title (item 1 of argv)", "-e", "end run", title, text])
            : Tool.Run("notify-send", ["--app-name=Blimko", "--", title, text]));
        return true;
    }

    public override void Dispose() => _icon.Dispose();
}
