using Blimko.Checks;

namespace Blimko.Desktop;

/// <summary>One line of the tray menu. Without a text it is a line between the others.</summary>
internal sealed record TrayItem(string Text, Action? Click = null);

/// <summary>Blimko's icon in the taskbar or menu bar.</summary>
internal abstract class Tray : IDisposable
{
    public event Action? Open, OpenActivity, OpenSettings, OpenUpdate, Repair, Quit;

    protected StatusView? View { get; private set; }

    /// <param name="mac">The macOS menu bar wants a template image: black and transparency only.</param>
    internal static string FileName(Mood mood, bool mac = false) => mood switch
    {
        Mood.Waiting => "tray-touch", Mood.Asleep => "tray-asleep", Mood.Missing => "tray-missing", Mood.Curious => "tray-update", _ => "tray-ready",
    } + (mac ? "-mac.ico" : ".ico");

    internal TrayItem[] Menu =>
    [
        new(View?.Title ?? "Blimko"),
        new(""),
        .. View?.Update is { } version ? [new TrayItem($"Update to {version}…", () => OpenUpdate?.Invoke())] : Array.Empty<TrayItem>(),
        new("Open Blimko", () => Open?.Invoke()),
        new("Activity", () => OpenActivity?.Invoke()),
        new("Restart GPG agent", () => Repair?.Invoke()),
        new("Settings", () => OpenSettings?.Invoke()),
        new(""),
        new("Quit until next sign-in", () => Quit?.Invoke()),
    ];

    protected void Clicked() => Open?.Invoke();

    public void Update(StatusView view)
    {
        View = view;
        Show();
    }

    protected abstract void Show();
    /// <summary>Returns false when the system did not take it.</summary>
    public abstract bool Notify(string title, string text);
    public abstract void Dispose();
}
