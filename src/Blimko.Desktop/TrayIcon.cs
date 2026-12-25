using System.Runtime.InteropServices;
using Avalonia.Threading;
using Blimko.Checks;
using Blimko.Pin;

namespace Blimko.Desktop;

/// <summary>One line of the tray menu. Without a text it is a line between the others.</summary>
internal sealed record TrayItem(string Text, Action? Click = null);

/// <summary>Blimko's own icon in the taskbar, because the one of Avalonia cannot show notifications.</summary>
internal sealed unsafe partial class TrayIcon : IDisposable
{
    private const uint OnIcon = 0x8001, ContextMenu = 0x7B, Selected = 0x400, KeySelected = 0x401, NotificationClicked = 0x405;
    private static readonly Dictionary<nint, TrayIcon> Windows = [];
    private static readonly uint TaskbarCreated = RegisterWindowMessageW("TaskbarCreated");
    private static bool s_registered;

    private readonly nint _window;
    private readonly Dictionary<Mood, nint> _faces;
    private StatusView? _view;
    private bool _added;

    public event Action? Open, OpenActivity, OpenSettings, OpenUpdate, Repair, Quit;

    public TrayIcon()
    {
        var size = GetSystemMetrics(49); // the size of a small icon
        _faces = Enum.GetValues<Mood>().ToDictionary(m => m, m => PinWindow.LoadIcon(Read(FileName(m)), size));
        var module = PinNative.GetModuleHandleW(0);
        fixed (char* name = "BlimkoTray")
        {
            if (!s_registered)
            {
                var c = new WindowClass { Size = (uint)sizeof(WindowClass), Proc = &OnMessage, Module = module, Name = name };
                if (RegisterClassExW(&c) == 0) throw new System.ComponentModel.Win32Exception();
                s_registered = true;
            }
        }
        // A real window that is never shown. One only for messages would not hear that the taskbar was started again.
        _window = PinNative.CreateWindowExW(0, "BlimkoTray", "Blimko", 0x80000000, 0, 0, 0, 0, 0, 0, module, 0);
        if (_window == 0) throw new System.ComponentModel.Win32Exception();
        Windows[_window] = this;
        try { SetPreferredAppMode(1); } // a dark menu when Windows is dark
        catch (EntryPointNotFoundException) { }
    }

    internal static string FileName(Mood mood) => mood switch
    {
        Mood.Waiting => "tray-touch.ico", Mood.Asleep => "tray-asleep.ico", Mood.Missing => "tray-missing.ico", Mood.Curious => "tray-update.ico", _ => "tray-ready.ico",
    };

    internal TrayItem[] Menu =>
    [
        new(_view?.Title ?? "Blimko"),
        new(""),
        .. _view?.Update is { } version ? [new TrayItem($"Update to {version}…", () => OpenUpdate?.Invoke())] : Array.Empty<TrayItem>(),
        new("Open Blimko", () => Open?.Invoke()),
        new("Activity", () => OpenActivity?.Invoke()),
        new("Restart GPG agent", () => Repair?.Invoke()),
        new("Settings", () => OpenSettings?.Invoke()),
        new(""),
        new("Quit until next sign-in", () => Quit?.Invoke()),
    ];

    public void Update(StatusView view)
    {
        _view = view;
        Show();
    }

    private void Show()
    {
        if (_view is not { } view) return;
        var d = Data(1 | 2 | 4 | 0x80); // message, icon, tooltip that Windows shows itself
        d.Message = OnIcon;
        d.Icon = _faces[view.Mood];
        Put(view.Tooltip, d.Tip, 128);
        if (_added && Shell_NotifyIconW(1, &d) != 0) return;
        _added = Shell_NotifyIconW(0, &d) != 0; // fails while the taskbar is not there yet; TaskbarCreated tries again
        d.Version = 4;
        if (_added) Shell_NotifyIconW(4, &d);
    }

    /// <summary>Returns false when Windows did not take it.</summary>
    public bool Notify(string title, string text)
    {
        var d = Data(0x10);
        Put(title, d.InfoTitle, 64);
        Put(text, d.Info, 256);
        return Shell_NotifyIconW(1, &d) != 0;
    }

    private NotifyData Data(uint flags) => new() { Size = (uint)sizeof(NotifyData), Window = _window, Id = 1, Flags = flags };

    private static void Put(string text, char* target, int size)
    {
        if (text.Length >= size) text = text[..(size - 2)] + "…";
        text.CopyTo(new Span<char>(target, size));
    }

    [UnmanagedCallersOnly]
    private static nint OnMessage(nint window, uint message, nint w, nint l)
    {
        if (Windows.TryGetValue(window, out var tray))
        {
            if (message == OnIcon) tray.OnEvent((uint)(l & 0xffff), (short)w, (short)(w >> 16));
            else if (message == TaskbarCreated) { tray._added = false; tray.Show(); }
        }
        return DefWindowProcW(window, message, w, l);
    }

    private void OnEvent(uint what, int x, int y)
    {
        if (what is Selected or KeySelected or NotificationClicked) Dispatcher.UIThread.Post(() => Open?.Invoke());
        else if (what == ContextMenu) ShowMenu(x, y);
    }

    private void ShowMenu(int x, int y)
    {
        var items = Menu;
        var menu = CreatePopupMenu();
        for (var i = 0; i < items.Length; i++)
            AppendMenuW(menu, items[i] is { Text: "" } ? 0x800u : items[i].Click is null ? 0x2u : 0, (nuint)(i + 1), items[i].Text.Replace("&", "&&"));
        PinNative.SetForegroundWindow(_window); // otherwise the menu stays when the user clicks somewhere else
        var chosen = TrackPopupMenuEx(menu, 0x100 | 0x2 | 0x20, x, y, _window, 0); // returns the item; right button; above the pointer
        PinNative.PostMessageW(_window, 0, 0, 0);
        DestroyMenu(menu);
        if (chosen > 0 && items[chosen - 1].Click is { } click) Dispatcher.UIThread.Post(click);
    }

    private static byte[] Read(string name)
    {
        using var s = typeof(TrayIcon).Assembly.GetManifestResourceStream(name)!;
        var bytes = new byte[s.Length];
        s.ReadExactly(bytes);
        return bytes;
    }

    public void Dispose()
    {
        var d = Data(0);
        if (_added) Shell_NotifyIconW(2, &d); // otherwise it stays in the taskbar until the mouse passes over it
        Windows.Remove(_window);
        PinNative.DestroyWindow(_window);
        foreach (var icon in _faces.Values) PinNative.DestroyIcon(icon);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NotifyData
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, Message;
        public nint Icon;
        public fixed char Tip[128];
        public uint State, StateMask;
        public fixed char Info[256];
        public uint Version;
        public fixed char InfoTitle[64];
        public uint InfoFlags;
        public Guid Item;
        public nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowClass
    {
        public uint Size, Style;
        public delegate* unmanaged<nint, uint, nint, nint, nint> Proc;
        public int ClassExtra, WindowExtra;
        public nint Module, Icon, Cursor, Background;
        public char* Menu, Name;
        public nint SmallIcon;
    }

    [LibraryImport("shell32.dll")]
    private static partial int Shell_NotifyIconW(uint action, NotifyData* data);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial ushort RegisterClassExW(WindowClass* c);

    [LibraryImport("user32.dll")]
    private static partial nint DefWindowProcW(nint window, uint message, nint w, nint l);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterWindowMessageW(string name);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll")]
    private static partial nint CreatePopupMenu();

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int AppendMenuW(nint menu, uint flags, nuint id, string text);

    [LibraryImport("user32.dll")]
    private static partial int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint area);

    [LibraryImport("user32.dll")]
    private static partial int DestroyMenu(nint menu);

    [LibraryImport("uxtheme.dll", EntryPoint = "#135")]
    private static partial int SetPreferredAppMode(int mode);
}
