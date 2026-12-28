using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Blimko.Link;
using Blimko.Pin;
using Blimko.Ssh;
using Blimko;

/// <summary>
/// These windows are far outside the screen and never take the focus from the user. Keys are posted to them
/// directly and all texts are invented.
/// </summary>
public unsafe partial class PinWindowTests
{
    private const uint KeyDown = 0x100, Char = 0x102, Tab = 9, Enter = 13, Escape = 27;

    [LibraryImport("user32.dll")] private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] private static partial uint GetWindowThreadProcessId(nint window, out int process);
    [LibraryImport("user32.dll")] private static partial int GetWindowRect(nint window, PinNative.Rect* area);
    [LibraryImport("user32.dll")] private static partial int GetWindowLongW(nint window, int index);
    [LibraryImport("user32.dll")] private static partial nint GetDlgItem(nint window, int id);
    [LibraryImport("user32.dll")] private static partial int PrintWindow(nint window, nint dc, uint flags);
    [LibraryImport("gdi32.dll")] private static partial int GetDIBits(nint dc, nint bitmap, uint start, uint lines, byte* bits, int* info, uint usage);
    [DllImport("oleacc.dll")] private static extern int AccessibleObjectFromWindow(nint window, uint kind, ref Guid type, [MarshalAs(UnmanagedType.IDispatch)] out object result);

    private static byte[] Icon(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Icons", name));

    private static readonly Prompt Card = new() { Description = "Please unlock the card\n\nNumber: 0000 00000000", Label = "PIN" };
    private static PromptText Text(Prompt p) => PromptText.From(p, [], others: false);

    /// <summary>Shows a window on a thread of its own and does something as soon as it is ready.</summary>
    private static (PromptAnswer Answer, PinWindow Window) Show(Prompt p, Action<nint, PinWindow> ready, PromptText? text = null, bool dark = false, int dpi = 96, CancellationToken stop = default)
    {
        PinWindow? w = null;
        w = new(Icon("pin-face.ico"), Icon("tray-touch.ico"))
        {
            Hidden = true, Dpi = dpi, Colors = dark ? PinColors.Night : PinColors.Light, IconWait = TimeSpan.FromSeconds(10), // a slow computer must not change the pictures
            Ready = h =>
            {
                GetWindowThreadProcessId(GetForegroundWindow(), out var front);
                Assert.NotEqual(Environment.ProcessId, front);
                PinNative.Rect r;
                GetWindowRect(h, &r);
                Assert.True(r.Right < -10_000, "The window is on a screen.");
                ready(h, w!);
            },
        };
        PromptAnswer? answer = null;
        Exception? error = null;
        var t = new Thread(() => { try { answer = w.Show(p, text ?? Text(p), stop); } catch (Exception e) { error = e; } }) { IsBackground = true };
        t.Start();
        Assert.True(t.Join(20_000), "The window stayed open.");
        return error is null ? (answer!, w) : throw new InvalidOperationException("failed", error.InnerException ?? error);
    }

    private static void Type(PinWindow w, string text) { foreach (var c in text) PinNative.PostMessageW(w.FieldWindow, Char, c, 0); }
    private static void Key(nint control, uint key) => PinNative.PostMessageW(control, KeyDown, (nint)key, 0);

    [WindowsFact]
    public void Window_stays_above_all_others()
    {
        var style = 0;
        Show(Card, (h, w) => { style = GetWindowLongW(h, -20); w.Cancel(); });
        Assert.Equal(8, style & 8); // Windows often refuses the focus to a program in the background, but not this
    }

    [WindowsFact]
    public void Typing_and_Enter_give_the_pin_and_leave_nothing()
    {
        var (a, w) = Show(Card, (_, w) =>
        {
            Assert.Equal(w.FieldWindow, PinNative.GetFocus());
            Type(w, "invented-äß€");
            Key(w.FieldWindow, Enter);
        });
        Assert.Equal(PromptResult.Ok, a.Result);
        Assert.Equal("invented-äß€", Encoding.UTF8.GetString(a.Pin!.Bytes));
        Assert.True(w.IsCleared);
        a.Pin.Dispose();
        Assert.True(a.Pin.IsCleared);
    }

    [WindowsFact]
    public void Escape_cancels_and_leaves_nothing() => Cancelled((h, w) => Key(w.FieldWindow, Escape));

    [WindowsFact]
    public void Closing_cancels_and_leaves_nothing() => Cancelled((h, _) => PinNative.PostMessageW(h, 0x112 /* the X in the title bar */, 0xF060, 0));

    [WindowsFact]
    public void Cancel_button_cancels_with_Enter_too() => Cancelled((h, _) => Key(GetDlgItem(h, 2), Enter));

    private static void Cancelled(Action<nint, PinWindow> how, Prompt? p = null, PromptResult expected = PromptResult.Cancelled)
    {
        var (a, w) = Show(p ?? Card, (h, w) => { Type(w, "invented"); how(h, w); });
        Assert.Equal((expected, null), (a.Result, a.Pin));
        Assert.True(w.IsCleared);
    }

    [WindowsFact]
    public void Timeout_ends_it() => Cancelled((_, _) => { }, Card with { Timeout = TimeSpan.FromMilliseconds(200) }, PromptResult.TimedOut);

    [WindowsFact]
    public void Window_closes_when_gpg_agent_is_gone()
    {
        using var gone = new CancellationTokenSource();
        var (a, w) = Show(Card, (_, w) => { Type(w, "invented"); gone.Cancel(); }, stop: gone.Token);
        Assert.Equal(PromptResult.Cancelled, a.Result);
        Assert.True(w.IsCleared);
        Assert.Equal(PromptResult.Cancelled, Show(Card, (_, _) => { }, stop: new(true)).Answer.Result);
    }

    [WindowsFact]
    public void Failure_in_the_window_is_reported_and_leaves_nothing()
    {
        PinWindow? used = null;
        var e = Assert.Throws<InvalidOperationException>(() => Show(Card, (_, w) =>
        {
            used = w;
            fixed (char* p = "invented") PinNative.SetWindowTextW(w.FieldWindow, p);
            throw new FormatException("test");
        }));
        Assert.IsType<FormatException>(e.InnerException);
        Assert.True(used!.IsCleared);
    }

    [WindowsFact]
    public void Broken_picture_fails_instead_of_hanging() =>
        Assert.ThrowsAny<Exception>(() => new PinWindow([], []) { Hidden = true }.Show(Card, Text(Card), default));

    [WindowsFact]
    public void Empty_pin_is_not_sent_but_an_empty_password_is()
    {
        var tries = 0;
        Cancelled((_, w) =>
        {
            tries++;
            PinNative.SetWindowTextW(w.FieldWindow, "");
            for (var i = 0; i < 8; i++) PinNative.PostMessageW(w.FieldWindow, Char, 8, 0);
            Key(w.FieldWindow, Enter);
            Key(w.FieldWindow, Escape);
        });
        Assert.Equal(1, tries);
        var password = new Prompt { Description = "Please enter the passphrase", Label = "Passphrase:" };
        var a = Show(password, (_, w) => Key(w.FieldWindow, Enter)).Answer;
        Assert.Equal((PromptResult.Ok, 0), (a.Result, a.Pin!.Bytes.Length));
    }

    [WindowsFact]
    public void Question_has_three_answers()
    {
        var p = new Prompt { Kind = PromptKind.Confirm, Description = "Really?", Ok = "_Yes", NotOk = "_No", Cancel = "Stop it" };
        foreach (var (button, result) in new[] { (1, PromptResult.Ok), (3, PromptResult.NotOk), (2, PromptResult.Cancelled) })
            Assert.Equal(result, Show(p, (h, _) => { Assert.NotEqual(0, GetDlgItem(h, 3)); PinNative.PostMessageW(GetDlgItem(h, button), 0xF5 /* click */, 0, 0); }).Answer.Result);
        Assert.Equal(PromptResult.Ok, Show(new() { Kind = PromptKind.Message, Description = "Done" }, (h, _) => { Assert.Equal(0, GetDlgItem(h, 2)); Key(GetDlgItem(h, 1), Enter); }).Answer.Result);
    }

    [WindowsFact]
    public void Tab_goes_from_the_field_to_the_buttons()
    {
        var order = new List<nint>();
        nint[] expected = [];
        Show(Card, (h, w) =>
        {
            expected = [w.FieldWindow, GetDlgItem(h, 1), GetDlgItem(h, 2), w.FieldWindow];
            for (var i = 0; i < 4; i++)
            {
                order.Add(PinNative.GetFocus());
                var m = new PinNative.Message { Window = order[^1], Id = KeyDown, W = (nint)Tab };
                PinNative.IsDialogMessageW(h, &m);
            }
            w.Cancel();
        });
        Assert.Equal(expected, order);
    }

    [WindowsFact]
    public void Screen_reader_finds_names_and_roles()
    {
        var seen = new List<(object? Name, object? Role)>();
        var wrong = new Prompt { Description = "Please unlock the card\nRemaining attempts: 2", Error = "Bad PIN", Label = "PIN" };
        Show(wrong, (h, w) =>
        {
            foreach (var (window, kind) in new[] { (h, 0xFFFFFFFCu), (w.FieldWindow, 0xFFFFFFFCu), (GetDlgItem(h, 1), 0xFFFFFFFCu), (GetDlgItem(h, 2), 0xFFFFFFFCu), (GetDlgItem(h, 14), 0xFFFFFFFCu) })
            {
                var type = new Guid("00020400-0000-0000-C000-000000000046");
                Marshal.ThrowExceptionForHR(AccessibleObjectFromWindow(window, kind, ref type, out var o));
                object? Get(string property) => o.GetType().InvokeMember(property, BindingFlags.GetProperty, null, o, [0]);
                seen.Add((Get("accName"), Get("accRole")));
            }
            w.Cancel();
        });
        Assert.Equal([("Blimko", 18 /* dialog */), ("PIN of your YubiKey", 42 /* text field */), ("OK", 43 /* button */), ("Cancel", 43), ("Incorrect PIN. 2 tries left.", 41 /* text */)], seen);
    }

    public static TheoryData<string, bool, int> Looks => new()
    {
        { "git", false, 96 }, { "git", true, 96 }, { "wrong", false, 144 }, { "wrong", true, 144 }, { "unknown", false, 96 }, { "unknown", true, 192 },
        { "several", false, 96 }, { "several", true, 96 }, { "unsure", false, 96 }, { "question", false, 96 }, { "ssh", false, 96 }, { "ssh", true, 96 }, { "plaingit", false, 96 },
    };

    /// <summary>With BLIMKO_PIN_PICTURES set to a folder, the pictures are kept there.</summary>
    [WindowsTheory]
    [MemberData(nameof(Looks))]
    public void Both_themes_are_drawn(string name, bool dark, int dpi)
    {
        WaitingRequest git = new(1, false, "Git", null, "git", "github.com", false) { ProgramFile = Explorer, StartedBy = "GitKraken" }, ssh = new(2, false, "ssh", "Debian", "deploy", "example.com", false);
        var text = name switch
        {
            "git" => PromptText.From(Card, [git], false),
            "wrong" => PromptText.From(Card with { Description = "Please unlock the card\nRemaining attempts: 2", Error = "Bad PIN" }, [ssh], false),
            "ssh" => PromptText.From(Card, [ssh with { System = null }], false),
            "plaingit" => PromptText.From(Card, [git with { StartedBy = null, ProgramFile = @"C:\Program Files\Git\cmd\git.exe" }], false),
            "several" => PromptText.From(Card, [git, ssh], false),
            "unsure" => PromptText.From(Card, [git], true),
            "question" => PromptText.From(new() { Kind = PromptKind.Confirm, Description = "Do you really want to delete this invented key?" }, [], false),
            _ => Text(Card),
        };
        var (pixels, width, height) = Picture(name == "question" ? new() { Kind = PromptKind.Confirm, Ok = "_Delete", NotOk = "_Keep" } : Card, text, dark, dpi, fill: name != "wrong");

        if (Environment.GetEnvironmentVariable("BLIMKO_PIN_PICTURES") is { Length: > 0 } folder) SaveBitmap(Path.Combine(folder, $"{name}-{(dark ? "dark" : "light")}-{dpi}.bmp"), pixels, width, height);
        var colors = Enumerable.Range(0, width * height).Select(i => BitConverter.ToInt32(pixels, i * 4) & 0xffffff).CountBy(c => c).ToDictionary();
        Assert.True(colors.GetValueOrDefault(dark ? 0x1b242e : 0xffffff) > width * height / 3, "background");
        Assert.True(colors.GetValueOrDefault(dark ? 0x4fdccd : 0x0b756d) > 1000, "main button");
        Assert.True(colors.GetValueOrDefault(0xffd23f) > 1000, "picture");
        Assert.True(colors.GetValueOrDefault(dark ? 0xeef4f6 : 0x1d2b3a) > 100, "text");
        Assert.Equal(name == "wrong", colors.GetValueOrDefault(dark ? 0xff917c : 0xc2351b) > 50);
    }

    private static readonly string Explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    [WindowsTheory]
    [InlineData(96)]
    [InlineData(192)]
    public void Icon_of_the_program_is_on_the_corner_of_the_picture(int dpi)
    {
        var with = Look(Explorer);
        var without = Look(null);
        var changed = Enumerable.Range(0, without.Width * without.Height).Where(i => BitConverter.ToInt32(with.Pixels, i * 4) != BitConverter.ToInt32(without.Pixels, i * 4)).ToArray();
        Assert.InRange(changed.Length, 300 * dpi / 96, 1600 * dpi / 96 * dpi / 96);
        Assert.True(changed.Max(i => i % without.Width) < 120 * dpi / 96, "It covers the text.");
        // A program without a file or with a broken one gets the window without an icon.
        Assert.Equal(without.Pixels, Look(@"C:\no\such\program.exe").Pixels);
        Assert.Equal(without.Pixels, Look(typeof(PinWindowTests).Assembly.Location).Pixels);

        (byte[] Pixels, int Width, int Height) Look(string? file) =>
            Picture(Card, PromptText.From(Card, [new(1, false, "Git", null, "git", "github.com") { ProgramFile = file }], false), dark: false, dpi, fill: true);
    }

    [WindowsFact]
    public void Program_without_an_icon_gets_a_symbol()
    {
        var text = PromptText.From(Card, [new(1, false, "ssh", null, "git", "github.com")], false);
        var with = Picture(Card, text, dark: false, 96, fill: true);
        var without = Picture(Card, text with { Icon = null }, dark: false, 96, fill: true);
        Assert.InRange(Enumerable.Range(0, with.Width * with.Height).Count(i => BitConverter.ToInt32(with.Pixels, i * 4) != BitConverter.ToInt32(without.Pixels, i * 4)), 300, 1600);
    }

    private static (byte[] Pixels, int Width, int Height) Picture(Prompt prompt, PromptText text, bool dark, int dpi, bool fill)
    {
        (byte[] Pixels, int Width, int Height) seen = ([], 0, 0);
        Show(prompt, (h, w) =>
        {
            if (w.FieldWindow != 0 && fill) PinNative.SetWindowTextW(w.FieldWindow, "000000");
            // Windows needs a moment until a new window has a picture.
            for (var i = 0; i < 100 && !HasPicture(); i++)
            {
                if (i > 0) Thread.Sleep(50);
                seen = Print(h);
            }
            w.Cancel();
        }, text, dark, dpi);
        return seen;
        bool HasPicture() => Enumerable.Range(0, seen.Width * seen.Height).Any(i => (BitConverter.ToInt32(seen.Pixels, i * 4) & 0xffffff) == 0xffd23f);
    }

    private static (byte[] Pixels, int Width, int Height) Print(nint window)
    {
        PinNative.Rect r;
        GetWindowRect(window, &r);
        nint screen = PinNative.GetDC(0), dc = PinNative.CreateCompatibleDC(screen), bitmap = PinNative.CreateCompatibleBitmap(screen, r.Width, r.Height);
        var before = PinNative.SelectObject(dc, bitmap);
        Assert.NotEqual(0, PrintWindow(window, dc, 2));
        PinNative.SelectObject(dc, before);
        var pixels = new byte[r.Width * r.Height * 4];
        var info = stackalloc int[11];
        (info[0], info[1], info[2], info[3]) = (40, r.Width, -r.Height, 1 | 32 << 16);
        fixed (byte* p = pixels) Assert.Equal(r.Height, GetDIBits(dc, bitmap, 0, (uint)r.Height, p, info, 0));
        PinNative.DeleteObject(bitmap);
        PinNative.DeleteDC(dc);
        PinNative.ReleaseDC(0, screen);
        return (pixels, r.Width, r.Height);
    }

    private static void SaveBitmap(string file, byte[] pixels, int width, int height)
    {
        using var w = new BinaryWriter(File.Create(file));
        w.Write("BM"u8); w.Write(54 + pixels.Length); w.Write(0); w.Write(54);
        w.Write(40); w.Write(width); w.Write(-height); w.Write(1 | 32 << 16);
        for (var i = 0; i < 6; i++) w.Write(0);
        w.Write(pixels);
    }
}
