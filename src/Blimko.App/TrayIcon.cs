using System.Drawing;
using System.Windows.Forms;
using Blimko.Checks;
using Blimko.Ssh;

namespace Blimko.App;

internal sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon = new();
    private readonly ToolStripMenuItem _title = new() { Enabled = false };
    private readonly ToolStripMenuItem _update;
    private readonly Dictionary<Mood, Icon> _faces;

    public event Action? Open, OpenActivity, OpenSettings, OpenUpdate, Repair, Quit;

    public TrayIcon()
    {
        _faces = Enum.GetValues<Mood>().ToDictionary(m => m, m => Load(FileName(m)));
        _update = Item("", () => OpenUpdate?.Invoke());
        var menu = new ContextMenuStrip();
        menu.Items.Add(_title);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("Open Blimko", () => Open?.Invoke()));
        menu.Items.Add(Item("Activity", () => OpenActivity?.Invoke()));
        menu.Items.Add(Item("Restart GPG agent", () => Repair?.Invoke()));
        menu.Items.Add(Item("Settings", () => OpenSettings?.Invoke()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("Quit until next sign-in", () => Quit?.Invoke()));
        _icon.ContextMenuStrip = menu;
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) Open?.Invoke(); };
        _icon.BalloonTipClicked += (_, _) => Open?.Invoke();
    }

    internal ContextMenuStrip Menu => _icon.ContextMenuStrip!;

    internal static string FileName(Mood mood) => mood switch
    {
        Mood.Waiting => "tray-touch.ico", Mood.Asleep => "tray-asleep.ico", Mood.Missing => "tray-missing.ico", Mood.Curious => "tray-update.ico", _ => "tray-ready.ico",
    };

    public void Update(StatusView view)
    {
        _icon.Icon = _faces[view.Mood];
        _icon.Text = view.Tooltip.Length > 127 ? view.Tooltip[..126] + "…" : view.Tooltip; // Windows allows no more
        _title.Text = view.Title;
        if (view.Update is null) Menu.Items.Remove(_update);
        else
        {
            _update.Text = $"Update to {view.Update}…";
            if (!Menu.Items.Contains(_update)) Menu.Items.Insert(2, _update);
        }
        _icon.Visible = true;
    }

    public void Notify(string title, string text) => _icon.ShowBalloonTip(10_000, title, text, ToolTipIcon.None);

    private static ToolStripMenuItem Item(string text, Action click) => new(text, null, (_, _) => click());

    private static Icon Load(string name)
    {
        using var s = typeof(TrayIcon).Assembly.GetManifestResourceStream(name)!;
        return new(s, SystemInformation.SmallIconSize);
    }

    public void Dispose()
    {
        _icon.Visible = false; // otherwise it stays in the taskbar until the mouse passes over it
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
    }
}
