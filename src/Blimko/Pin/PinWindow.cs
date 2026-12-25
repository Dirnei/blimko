using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Blimko.Activity;
using Blimko.Checks;
using Blimko.Repair;
using Blimko.Ssh;
using Microsoft.Win32;
using static Blimko.Pin.PinNative;

namespace Blimko.Pin;

/// <summary>Colours as Windows wants them: blue, green, red.</summary>
internal sealed record PinColors(uint Ink, uint Window, uint Soft, uint Mute, uint Accent, uint AccentInk, uint Bad, bool Dark)
{
    public static PinColors Light { get; } = new(Rgb(0x1d2b3a), Rgb(0xffffff), Rgb(0xf1f5f6), Rgb(0x546373), Rgb(0x0b756d), Rgb(0xffffff), Rgb(0xc2351b), false);
    public static PinColors Night { get; } = new(Rgb(0xeef4f6), Rgb(0x1b242e), Rgb(0x27323e), Rgb(0xa9b8c4), Rgb(0x4fdccd), Rgb(0x0c2422), Rgb(0xff917c), true);

    public static unsafe PinColors Current()
    {
        var contrast = new HighContrast { Size = (uint)sizeof(HighContrast) };
        if (SystemParametersInfoW(0x42, contrast.Size, &contrast, 0) != 0 && (contrast.Flags & 1) != 0)
        {
            uint window = GetSysColor(5), text = GetSysColor(8);
            return new(text, window, window, text, GetSysColor(13), GetSysColor(14), text, false);
        }
        return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0 ? Night : Light;
    }

    private static uint Rgb(uint c) => (c & 0xff) << 16 | c & 0xff00 | c >> 16;
}

/// <summary>
/// The window that asks for the PIN, made of plain Windows controls. A password box of a UI framework hands out
/// the PIN as a string, which nobody can overwrite.
/// </summary>
/// <param name="face">An .ico file with the picture beside the heading.</param>
/// <param name="icon">An .ico file for the title bar.</param>
public sealed unsafe class PinWindow(byte[] face, byte[] icon)
{
    private const int OkId = 1, CancelId = 2, NotOkId = 3, Field = 10, HeadingId = 11, ReasonId = 12, GnuPgId = 13, ErrorId = 14, LabelId = 15, WarningId = 16, FactId = 100 /* names even, values odd */;
    private const int MaxPin = 255;
    private const uint Wrap = 0x10 | 0x800 /* no prefix */, Style = 0x80C80000 /* popup, caption, system menu */;

    [ThreadStatic] private static PinWindow? t_open;

    private readonly char[] _typed = GC.AllocateArray<char>(MaxPin + 1, pinned: true);
    private readonly Dictionary<int, (nint Window, string Text)> _controls = [];
    private readonly List<nint> _drawing = [];
    private Prompt _prompt = new();
    private PromptAnswer? _answer;
    private Exception? _error;
    private PinColors _colors = PinColors.Light;
    private IconRef? _who;
    private nint _window, _windowBrush, _softBrush, _face, _icon, _whoIcon, _bold, _body;
    private Rect _faceArea, _whoArea, _boxArea, _fieldArea;
    private int _dpi = 96, _facts;

    /// <summary>For tests and the self-test: far outside the screen, without focus and without a taskbar button.</summary>
    public bool Hidden { get; init; }
    /// <summary>How long the window waits for the icon of the program that asks. After that it shows a symbol.</summary>
    internal TimeSpan IconWait { get; init; } = TimeSpan.FromMilliseconds(150);
    /// <summary>Called on the window's thread as soon as the user could type.</summary>
    public Action<nint>? Ready { get; init; }
    internal PinColors? Colors { get; init; }
    internal int? Dpi { get; init; }
    internal bool IsCleared => !_typed.AsSpan().ContainsAnyExcept('\0');
    internal nint FieldWindow => _controls.TryGetValue(Field, out var f) ? f.Window : 0;

    /// <summary>Closes the window as if the user had pressed Cancel. Works on every thread.</summary>
    public void Cancel() => PostMessageW(_window, WmStop, 0, 0);

    public PromptAnswer Show(Prompt prompt, PromptText text, CancellationToken stop)
    {
        (_prompt, _answer, _error, _colors) = (prompt, null, null, Colors ?? PinColors.Current());
        var dpiBefore = SetThreadDpiAwarenessContext(-4); // sharp on every screen
        var outer = t_open;
        t_open = this;
        try
        {
            Create(text);
            using var _ = stop.Register(() => PostMessageW(_window, WmStop, 0, 0));
            if (prompt.Timeout is { } t) SetTimer(_window, 1, (uint)Math.Min(t.TotalMilliseconds, int.MaxValue), 0);
            Open();
            Message m;
            while (_answer is null && _error is null)
            {
                if (GetMessageW(&m, 0, 0, 0) <= 0) throw new InvalidOperationException("The window was closed by Windows.");
                // Enter would press OK even while another button has the focus, because the buttons are drawn by us.
                if (m.Id == WmKeyDown && m.W == 0x0D && IdOf(m.Window) is var focused and (OkId or CancelId or NotOkId)) Press(focused);
                else if (IsDialogMessageW(_window, &m) == 0)
                {
                    TranslateMessage(&m);
                    DispatchMessageW(&m);
                }
            }
            if (_error is not null) throw new InvalidOperationException("The window failed.", _error);
            var answer = _answer!;
            _answer = null;
            return answer;
        }
        finally
        {
            _answer?.Pin?.Dispose();
            Close();
            t_open = outer;
            if (dpiBefore != 0) SetThreadDpiAwarenessContext(dpiBefore);
        }
    }

    private void Create(PromptText text)
    {
        var template = stackalloc uint[8]; // no controls, menu, class or title
        new Span<uint>(template, 8).Clear();
        template[0] = Style;
        template[1] = 8 /* above all others */ | (Hidden ? 0x08000080u /* no activation, no taskbar button */ : 0x00040000u /* a taskbar button */);
        _window = CreateDialogIndirectParamW(GetModuleHandleW(0), template, 0, &Procedure, 0);
        if (_window == 0) throw new InvalidOperationException("No window: error " + Marshal.GetLastPInvokeError());
        SetWindowTextW(_window, text.Title);
        _who = text.Icon;
        var dark = _colors.Dark ? 1 : 0;
        DwmSetWindowAttribute(_window, 20, &dark, 4);
        _windowBrush = CreateSolidBrush(_colors.Window);
        _softBrush = CreateSolidBrush(_colors.Soft);

        // A screen reader takes the name of the field from the text created before it.
        AddText(HeadingId, text.Heading);
        AddText(ReasonId, text.Reason);
        for (var i = 0; i < text.Facts.Length; i++)
        {
            AddText(FactId + 2 * i, text.Facts[i].Name);
            AddText(FactId + 2 * i + 1, text.Facts[i].Value);
        }
        _facts = text.Facts.Length;
        AddText(GnuPgId, text.GnuPg);
        AddText(ErrorId, text.Error);
        AddText(LabelId, text.Label);
        if (_prompt.Kind == PromptKind.Pin)
        {
            Add(Field, "EDIT", "", 0x50010000 | 0x20 /* password */ | 0x80 /* scrolls */);
            SendMessageW(FieldWindow, 0xCC, 0x25CF, 0); // a round dot for each character
            SendMessageW(FieldWindow, 0xC5, MaxPin, 0);
        }
        AddText(WarningId, text.Warning);
        // gpg-agent's buttons can be in another language, but for a PIN everything else is Blimko's own text.
        var own = _prompt.Kind == PromptKind.Pin;
        AddButton(OkId, own ? "OK" : Caption(_prompt.Ok) ?? "OK");
        if (_prompt.Kind == PromptKind.Confirm && Caption(_prompt.NotOk) is { } no) AddButton(NotOkId, no);
        if (_prompt.Kind != PromptKind.Message) AddButton(CancelId, own ? "Cancel" : Caption(_prompt.Cancel) ?? "Cancel");

        if (!Hidden)
        {
            // First to the screen where the user is, because that decides about the size of everything.
            var info = new MonitorInfo { Size = (uint)sizeof(MonitorInfo) };
            if (GetMonitorInfoW(MonitorFromWindow(GetForegroundWindow(), 1), &info) != 0) SetWindowPos(_window, 0, info.Work.Left + 50, info.Work.Top + 50, 100, 100, 0x14);
        }
        Arrange(Dpi ?? (int)GetDpiForWindow(_window));
        if (_error is not null) throw new InvalidOperationException("The window failed.", _error);
    }

    /// <summary>gpg-agent marks the access key with an underscore, Windows with an ampersand.</summary>
    private static string? Caption(string? s) =>
        string.IsNullOrWhiteSpace(s) ? null : s.Replace("&", "&&").Replace("__", "\0").Replace('_', '&').Replace('\0', '_');

    private void AddText(int id, string? text)
    {
        if (!string.IsNullOrEmpty(text)) Add(id, "STATIC", text, 0x50000080);
    }

    private void AddButton(int id, string text) => Add(id, "BUTTON", text, 0x5001000B /* drawn by us */);

    private void Add(int id, string kind, string text, uint style)
    {
        var w = CreateWindowExW(0, kind, text, style, 0, 0, 0, 0, _window, id, GetModuleHandleW(0), 0);
        if (w == 0) throw new InvalidOperationException("No " + kind + ": error " + Marshal.GetLastPInvokeError());
        _controls[id] = (w, text);
    }

    private int IdOf(nint control) => _controls.FirstOrDefault(c => c.Value.Window == control).Key;

    private int Px(double size) => (int)Math.Round(size * _dpi / 96);

    /// <summary>Sizes and places everything for a screen with this many dots per inch.</summary>
    private void Arrange(int dpi)
    {
        _dpi = dpi;
        FreeDrawing();
        nint Font(double size, int weight) => Keep(CreateFontW(-Px(size), 0, 0, 0, weight, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI"));
        nint heading = Font(23, 600), small = Font(14, 400), field = Font(20, 400);
        (_body, _bold) = (Font(15, 400), Font(15, 600));
        _face = LoadIcon(face, Px(76));
        _icon = LoadIcon(icon, Px(16));
        _whoIcon = LoadWho(Px(32));
        SendMessageW(_window, WmSetIcon, 0, _icon);
        SendMessageW(_window, WmSetIcon, 1, _icon);

        int width = Px(460), side = Px(22), inner = width - 2 * side, y = Px(20);
        var dc = GetDC(_window);
        try
        {
            // The picture on the left, the heading and the facts beside it, both centred.
            int left = side + Px(76 + 18), textWidth = width - side - left;
            int h1 = Measure(dc, HeadingId, heading, textWidth), h2 = Measure(dc, ReasonId, _body, textWidth), gap = h2 > 0 ? Px(4) : 0;
            var names = 0;
            for (var i = 0; i < _facts; i++) names = Math.Max(names, Measure(dc, FactId + 2 * i, _body, 0));
            names = Math.Min(names, textWidth / 2);
            int valueLeft = names > 0 ? names + Px(14) : 0, factsHeight = 0;
            var heights = new int[_facts];
            for (var i = 0; i < _facts; i++)
            {
                heights[i] = Math.Max(Measure(dc, FactId + 2 * i, _body, Math.Max(names, 1)), Measure(dc, FactId + 2 * i + 1, _body, textWidth - valueLeft));
                factsHeight += Px(i == 0 ? 8 : 3) + heights[i];
            }
            var textHeight = h1 + gap + h2 + factsHeight;
            var head = Math.Max(Px(76), textHeight);
            _faceArea = new(side, y + (head - Px(76)) / 2, Px(76), Px(76));
            _whoArea = new(_faceArea.Right - Px(32), _faceArea.Bottom - Px(33), Px(40), Px(40)); // on the corner of the picture
            var top = y + (head - textHeight) / 2;
            Place(HeadingId, left, top, textWidth, h1);
            Place(ReasonId, left, top + h1 + gap, textWidth, h2);
            top += h1 + gap + h2;
            for (var i = 0; i < _facts; i++)
            {
                top += Px(i == 0 ? 8 : 3);
                Place(FactId + 2 * i, left, top, names, heights[i]);
                Place(FactId + 2 * i + 1, left + valueLeft, top, textWidth - valueLeft, heights[i]);
                top += heights[i];
            }
            y += head;

            void Text(int id, nint font, double space)
            {
                if (!_controls.ContainsKey(id)) return;
                y += Px(space);
                var h = Measure(dc, id, font, inner);
                Place(id, side, y, inner, h);
                y += h;
            }

            _boxArea = default;
            if (_controls.ContainsKey(GnuPgId))
            {
                y += Px(16);
                var h = Measure(dc, GnuPgId, small, inner - Px(28));
                _boxArea = new(side, y, inner, h + Px(20));
                Place(GnuPgId, side + Px(14), y + Px(10), inner - Px(28), h);
                y += _boxArea.Height;
            }
            Text(ErrorId, _bold, 16);
            if (_controls.ContainsKey(Field))
            {
                y += Px(_controls.ContainsKey(ErrorId) ? 8 : 20);
                Place(LabelId, side, y, 0, 0); // only for a screen reader, because the heading says the same
                _fieldArea = new(side, y, inner, Px(46));
                SendMessageW(FieldWindow, WmSetFont, field, 0);
                Place(Field, side + Px(14), y + Px(9), inner - Px(28), Px(28));
                y += _fieldArea.Height;
            }
            Text(WarningId, small, 12);

            y += Px(18);
            var x = width - side;
            foreach (var id in new[] { OkId, NotOkId, CancelId })
                if (_controls.ContainsKey(id))
                {
                    var w = Math.Min(inner / 3 - Px(8), Math.Max(Px(88), Measure(dc, id, _bold, 0) + Px(36)));
                    Place(id, x -= w, y, w, Px(44));
                    x -= Px(10);
                }
            y += Px(44 + 22);
        }
        finally { ReleaseDC(_window, dc); }

        var size = new Rect(0, 0, width, y);
        AdjustWindowRectExForDpi(&size, Style, 0, 0, (uint)_dpi);
        int atX = -30000, atY = -30000;
        if (!Hidden)
        {
            var info = new MonitorInfo { Size = (uint)sizeof(MonitorInfo) };
            GetMonitorInfoW(MonitorFromWindow(_window, 2), &info);
            atX = info.Work.Left + (info.Work.Width - size.Width) / 2;
            atY = info.Work.Top + Math.Max(0, (info.Work.Height - size.Height) * 2 / 5);
        }
        SetWindowPos(_window, 0, atX, atY, size.Width, size.Height, 0x14);
        InvalidateRect(_window, null, 1);
    }

    /// <summary>The height of a text, or the width of a button's text.</summary>
    private int Measure(nint dc, int id, nint font, int width)
    {
        if (!_controls.TryGetValue(id, out var c)) return 0;
        SendMessageW(c.Window, WmSetFont, font, 0);
        var before = SelectObject(dc, font);
        var area = new Rect(0, 0, width, 0);
        DrawTextW(dc, c.Text, -1, &area, 0x400 /* only measure */ | (width == 0 ? 0x20u : Wrap));
        SelectObject(dc, before);
        return width == 0 ? area.Width : area.Height;
    }

    private void Place(int id, int x, int y, int width, int height)
    {
        if (_controls.TryGetValue(id, out var c)) SetWindowPos(c.Window, 0, x, y, width, height, 0x14);
    }

    private void Open()
    {
        ShowWindow(_window, Hidden ? 4 : 5);
        SetWindowPos(_window, -1, 0, 0, 0, 0, 0x13); // above all others, or it opens unseen behind the program in front
        if (!Hidden) SetForegroundWindow(_window);
        SetFocus(_controls.ContainsKey(Field) ? FieldWindow : _controls[_controls.ContainsKey(CancelId) ? CancelId : OkId].Window);
        UpdateWindow(_window);
        if (!Hidden && GetForegroundWindow() != _window)
        {
            // Windows refused the focus. Do not force it: keys meant for another program could count as a wrong PIN.
            var flash = new FlashInfo { Size = (uint)sizeof(FlashInfo), Window = _window, Flags = 3 | 12 };
            FlashWindowEx(&flash);
        }
        PostMessageW(_window, WmReady, 0, 0);
    }

    private void Close()
    {
        if (_window != 0)
        {
            ClearField();
            DestroyWindow(_window);
        }
        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(_typed.AsSpan()));
        _window = 0;
        _controls.Clear();
        FreeDrawing();
        DeleteObject(_windowBrush);
        DeleteObject(_softBrush);
    }

    /// <summary>The control keeps its text in memory of its own. A text of the same length replaces it there.</summary>
    private void ClearField()
    {
        if (FieldWindow is not (not 0 and var field)) return;
        var length = Math.Min(GetWindowTextLengthW(field), MaxPin);
        _typed.AsSpan(0, length).Fill(' ');
        _typed[length] = '\0';
        fixed (char* p = _typed) SetWindowTextW(field, p);
        SendMessageW(field, 0xCD, 0, 0); // forgets what could be undone
        SetWindowTextW(field, "");
    }

    private void FreeDrawing()
    {
        foreach (var d in _drawing) DeleteObject(d);
        _drawing.Clear();
        if (_face != 0) DestroyIcon(_face);
        if (_icon != 0) DestroyIcon(_icon);
        if (_whoIcon != 0) DestroyIcon(_whoIcon);
        _face = _icon = _whoIcon = 0;
    }

    private nint Keep(nint thing)
    {
        _drawing.Add(thing);
        return thing;
    }

    /// <summary>The picture of the program or WSL system that asks, or 0. The window must not wait long for it or fail because of it.</summary>
    private nint LoadWho(int size)
    {
        if (_who is not { } who) return 0;
        var light = !_colors.Dark;
        var loading = Task.Run(() =>
        {
            if (who.System is { } system)
            {
                if (PictureFiles.OfSystem(system, light) is not { } file) return 0;
                var bytes = File.ReadAllBytes(file);
                if (file.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)) return LoadIcon(bytes, size);
                fixed (byte* p = bytes) return CreateIconFromResourceEx(p, (uint)bytes.Length, 1, 0x30000, 0, 0, 0);
            }
            nint found = 0;
            uint id;
            return who.File is { } asks && PictureFiles.OfProgram(asks) is { } program && PrivateExtractIconsW(program, 0, size, size, &found, &id, 1, 0) == 1 ? found : 0;
        });
        try { return loading.Wait(IconWait) ? loading.Result : 0; }
        catch (AggregateException) { return 0; }
    }

    /// <summary>Takes the smallest picture that is large enough.</summary>
    internal static nint LoadIcon(byte[] file, int size)
    {
        int best = -1, bestWidth = 0;
        for (var i = 0; i < BitConverter.ToInt16(file, 4); i++)
        {
            var w = file[6 + 16 * i] is 0 ? 256 : file[6 + 16 * i];
            if (best < 0 || (bestWidth < size ? w > bestWidth : w >= size && w < bestWidth)) (best, bestWidth) = (i, w);
        }
        int length = BitConverter.ToInt32(file, 6 + 16 * best + 8), start = BitConverter.ToInt32(file, 6 + 16 * best + 12);
        fixed (byte* p = file.AsSpan(start, length)) return CreateIconFromResourceEx(p, (uint)length, 1, 0x30000, bestWidth, bestWidth, 0);
    }

    [UnmanagedCallersOnly]
    private static nint Procedure(nint window, uint message, nint w, nint l)
    {
        if (t_open is not { } me) return 0;
        try { return me.Handle(window, message, w, l); }
        catch (Exception e) // must not reach Windows; the original PIN program takes over
        {
            me._error = e;
            return 0;
        }
    }

    private nint Handle(nint window, uint message, nint w, nint l)
    {
        switch (message)
        {
            case WmInitDialog:
                return 0; // the focus is set later
            case WmCommand when (w >> 16) == 0:
                Press((int)w & 0xffff);
                return 1;
            case WmClose or WmStop:
                Finish(new(PromptResult.Cancelled));
                return 1;
            case WmTimer:
                Finish(new(PromptResult.TimedOut));
                return 1;
            case WmReady:
                Ready?.Invoke(window);
                return 1;
            case WmDpiChanged when Dpi is null && _controls.Count > 0:
                Arrange((int)w & 0xffff);
                return 1;
            case WmEraseBackground:
                return 1;
            case WmPaint:
                PaintInfo info;
                Paint(BeginPaint(window, &info));
                EndPaint(window, &info);
                return 1;
            case WmPrintClient:
                Paint(w);
                return 1;
            case WmControlColorEdit:
                return Color(w, _colors.Ink, _colors.Window, _windowBrush);
            case WmControlColorStatic:
                var id = IdOf(l);
                return id == GnuPgId ? Color(w, _colors.Ink, _colors.Soft, _softBrush)
                    : Color(w, id switch { ErrorId => _colors.Bad, ReasonId or WarningId => _colors.Mute, >= FactId when id % 2 == 0 => _colors.Mute, _ => _colors.Ink }, _colors.Window, _windowBrush);
            case WmDrawItem:
                DrawButton((DrawItem*)l);
                return 1;
        }
        return 0;
    }

    private static nint Color(nint dc, uint text, uint back, nint brush)
    {
        SetTextColor(dc, text);
        SetBkColor(dc, back);
        return brush;
    }

    private void Press(int button)
    {
        if (button == OkId && _prompt.Kind == PromptKind.Pin)
        {
            fixed (char* p = _typed)
            {
                var length = GetWindowTextW(FieldWindow, p, _typed.Length);
                // A YubiKey has no empty PIN, so this was a slip. A password in GnuPG can be empty.
                if (length == 0 && _controls[LabelId].Text == PromptText.PinLabel) SetFocus(FieldWindow);
                else Finish(PromptAnswer.Entered(Secret.From(_typed.AsSpan(0, length))));
            }
        }
        else if (button is OkId or NotOkId or CancelId) Finish(new(button switch { OkId => PromptResult.Ok, NotOkId => PromptResult.NotOk, _ => PromptResult.Cancelled }));
    }

    private void Finish(PromptAnswer answer)
    {
        if (_answer is null) _answer = answer;
        else answer.Pin?.Dispose();
    }

    private void Paint(nint dc)
    {
        Rect all;
        GetClientRect(_window, &all);
        FillRect(dc, &all, _windowBrush);
        DrawIconEx(dc, _faceArea.Left, _faceArea.Top, _face, _faceArea.Width, _faceArea.Height, 0, 0, 3);
        if (_who is not null) DrawWho(dc);
        if (_boxArea.Width > 0) Round(dc, _boxArea, _colors.Soft, _colors.Soft);
        if (_controls.ContainsKey(Field)) Round(dc, _fieldArea, _colors.Window, _colors.Accent);
    }

    /// <summary>The icon, or a symbol when the program has none, on a plate, drawn over Blimko's picture. As in <see cref="Round"/>, large first and then made smaller.</summary>
    private void DrawWho(nint dc)
    {
        const int More = 4;
        var r = _whoArea;
        int width = r.Width * More, height = r.Height * More, edge = Px(4) * More;
        nint memory = CreateCompatibleDC(dc), bitmap = CreateCompatibleBitmap(dc, width, height), pen = CreatePen(0, 1, _colors.Window);
        nint oldBitmap = SelectObject(memory, bitmap), oldBrush = SelectObject(memory, _windowBrush), oldPen = SelectObject(memory, pen);
        SetStretchBltMode(memory, 3);
        StretchBlt(memory, 0, 0, width, height, dc, r.Left, r.Top, r.Width, r.Height, 0xCC0020);
        RoundRect(memory, 0, 0, width, height, Px(28) * More, Px(28) * More);
        if (_whoIcon != 0) DrawIconEx(memory, edge, edge, _whoIcon, width - 2 * edge, height - 2 * edge, 0, 0, 3);
        else
        {
            var font = CreateFontW(-Px(26) * More, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe MDL2 Assets"); // part of Windows 10 and 11
            var oldFont = SelectObject(memory, font);
            SetBkMode(memory, 1);
            SetTextColor(memory, _colors.Ink);
            var all = new Rect(0, 0, width, height);
            DrawTextW(memory, "\uE756", -1, &all, 0x1 | 0x4 | 0x20); // a terminal, centred
            SelectObject(memory, oldFont);
            DeleteObject(font);
        }
        SetStretchBltMode(dc, 4);
        SetBrushOrgEx(dc, 0, 0, 0);
        StretchBlt(dc, r.Left, r.Top, r.Width, r.Height, memory, 0, 0, width, height, 0xCC0020);
        SelectObject(memory, oldBitmap); SelectObject(memory, oldBrush); SelectObject(memory, oldPen);
        DeleteObject(bitmap); DeleteObject(pen);
        DeleteDC(memory);
    }

    private void DrawButton(DrawItem* d)
    {
        var id = (int)d->Id;
        var primary = id == OkId;
        // The focus is a frame in the colour of the text, which is visible in every theme.
        Round(d->Dc, d->Area, primary ? _colors.Accent : _colors.Soft, (d->State & 0x10) != 0 ? _colors.Ink : primary ? _colors.Accent : _colors.Soft);
        var before = SelectObject(d->Dc, _bold);
        SetBkMode(d->Dc, 1);
        SetTextColor(d->Dc, primary ? _colors.AccentInk : _colors.Ink);
        var area = d->Area;
        if ((d->State & 1) != 0) area = new(area.Left, area.Top + Px(1), area.Width, area.Height);
        DrawTextW(d->Dc, _controls[id].Text, -1, &area, 0x1 | 0x4 | 0x20 | 0x8000 | ((d->State & 0x100) != 0 ? 0x100000u : 0)); // centred, one line, dots at the end
        SelectObject(d->Dc, before);
    }

    /// <summary>A rounded box, drawn four times as large and then made smaller, because Windows draws steps otherwise.</summary>
    private void Round(nint dc, Rect r, uint fill, uint line)
    {
        const int More = 4;
        nint memory = CreateCompatibleDC(dc), bitmap = CreateCompatibleBitmap(dc, r.Width * More, r.Height * More);
        nint brush = CreateSolidBrush(fill), pen = CreatePen(6 /* inside */, Px(2) * More, line);
        nint oldBitmap = SelectObject(memory, bitmap), oldBrush = SelectObject(memory, brush), oldPen = SelectObject(memory, pen);
        var all = new Rect(0, 0, r.Width * More, r.Height * More);
        FillRect(memory, &all, _windowBrush);
        RoundRect(memory, 0, 0, all.Right, all.Bottom, Px(16) * More, Px(16) * More);
        SetStretchBltMode(dc, 4);
        SetBrushOrgEx(dc, 0, 0, 0);
        StretchBlt(dc, r.Left, r.Top, r.Width, r.Height, memory, 0, 0, all.Right, all.Bottom, 0xCC0020);
        SelectObject(memory, oldBitmap); SelectObject(memory, oldBrush); SelectObject(memory, oldPen);
        DeleteObject(bitmap); DeleteObject(brush); DeleteObject(pen);
        DeleteDC(memory);
    }
}
