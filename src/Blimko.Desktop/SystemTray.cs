using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Blimko.Checks;

namespace Blimko.Desktop;

/// <summary>The tray icon for Linux and macOS. Some desktops, such as GNOME, show none. Then the window opens when Blimko is started again.</summary>
internal sealed class SystemTray : Tray
{
    private readonly Dictionary<Mood, WindowIcon> _faces = Enum.GetValues<Mood>().ToDictionary(m => m, m => new WindowIcon(typeof(SystemTray).Assembly.GetManifestResourceStream(FileName(m, OperatingSystem.IsMacOS()))!));
    private readonly Avalonia.Controls.TrayIcon _icon = new();
    // macOS binds the icon to its first menu for good, so this one stays and only its items change.
    private readonly NativeMenu _menu = new();
    private string _shown = "";

    public SystemTray()
    {
        _icon.Clicked += (_, _) => Clicked();
        _icon.Menu = _menu;
        // Like the menu, this is read only once, when the icon joins the application.
        if (OperatingSystem.IsMacOS()) MacOSProperties.SetIsTemplateIcon(_icon, true);
        // The system only shows an icon that belongs to the application.
        var icons = Avalonia.Controls.TrayIcon.GetIcons(Application.Current!);
        if (icons is null) Avalonia.Controls.TrayIcon.SetIcons(Application.Current!, new TrayIcons { _icon });
        else icons.Add(_icon);
    }

    protected override void Show()
    {
        if (View is not { } view) return;
        _icon.Icon = _faces[view.Mood];
        _icon.ToolTipText = view.Tooltip;
        var texts = string.Join('\n', Menu.Select(i => i.Text));
        if (texts == _shown) return;
        _shown = texts;
        _menu.Items.Clear();
        foreach (var item in Menu)
        {
            if (item.Text == "") { _menu.Add(new NativeMenuItemSeparator()); continue; }
            var entry = new NativeMenuItem(item.Text) { IsEnabled = item.Click is not null };
            if (item.Click is { } click) entry.Click += (_, _) => Dispatcher.UIThread.Post(click);
            _menu.Add(entry);
        }
    }

    public override bool Notify(string title, string text)
    {
        _ = Task.Run(() => OperatingSystem.IsMacOS()
            // The texts are arguments, so nothing in them can be a command.
            ? Tool.Run("/usr/bin/osascript", ["-e", "on run argv", "-e", "display notification (item 2 of argv) with title (item 1 of argv)", "-e", "end run", title, text])
            : Tool.Run("notify-send", ["--app-name=Blimko", "--", title, text]));
        return true;
    }

    public override void Dispose()
    {
        Avalonia.Controls.TrayIcon.GetIcons(Application.Current!)?.Remove(_icon);
        _icon.Dispose();
    }
}
