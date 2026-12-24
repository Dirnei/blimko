using System.Runtime.InteropServices;

namespace Blimko.Core.Pin;

/// <summary>The parts of Windows that the PIN window needs.</summary>
internal static unsafe partial class PinNative
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left, Top, Right, Bottom;
        public Rect(int x, int y, int width, int height) => (Left, Top, Right, Bottom) = (x, y, x + width, y + height);
        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
        public readonly Rect Grow(int by) => new(Left - by, Top - by, Width + 2 * by, Height + 2 * by);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Message { public nint Window; public uint Id; public nint W, L; public uint Time; public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct PaintInfo { public nint Dc; public int Erase; public Rect Area; public int Restore, Update; public fixed byte Reserved[32]; }

    [StructLayout(LayoutKind.Sequential)]
    public struct DrawItem { public uint Type, Id, Item, Action, State; public nint Window, Dc; public Rect Area; public nuint Data; }

    [StructLayout(LayoutKind.Sequential)]
    public struct FlashInfo { public uint Size; public nint Window; public uint Flags, Count, Timeout; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MonitorInfo { public uint Size; public Rect Monitor, Work; public uint Flags; }

    [StructLayout(LayoutKind.Sequential)]
    public struct HighContrast { public uint Size, Flags; public nint Scheme; }

    public const uint WmClose = 0x10, WmPaint = 0xF, WmDrawItem = 0x2B, WmSetFont = 0x30, WmSetIcon = 0x80, WmInitDialog = 0x110, WmCommand = 0x111, WmTimer = 0x113,
        WmControlColorEdit = 0x133, WmControlColorStatic = 0x138, WmDpiChanged = 0x2E0, WmPrintClient = 0x318, WmKeyDown = 0x100, WmEraseBackground = 0x14,
        WmStop = 0x8001, WmReady = 0x8002;

    [LibraryImport("kernel32.dll")]
    public static partial nint GetModuleHandleW(nint name);

    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial nint CreateDialogIndirectParamW(nint module, void* template, nint parent, delegate* unmanaged<nint, uint, nint, nint, nint> proc, nint parameter);

    [LibraryImport("user32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint CreateWindowExW(uint exStyle, string className, string? text, uint style, int x, int y, int width, int height, nint parent, nint id, nint module, nint parameter);

    [LibraryImport("user32.dll")]
    public static partial int DestroyWindow(nint window);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int SetWindowTextW(nint window, string text);

    [LibraryImport("user32.dll")]
    public static partial int SetWindowTextW(nint window, char* text);

    [LibraryImport("user32.dll")]
    public static partial int GetWindowTextW(nint window, char* text, int size);

    [LibraryImport("user32.dll")]
    public static partial int GetWindowTextLengthW(nint window);

    [LibraryImport("user32.dll")]
    public static partial int SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll")]
    public static partial int ShowWindow(nint window, int how);

    [LibraryImport("user32.dll")]
    public static partial int UpdateWindow(nint window);

    [LibraryImport("user32.dll")]
    public static partial nint SetFocus(nint window);

    [LibraryImport("user32.dll")]
    public static partial nint GetFocus();

    [LibraryImport("user32.dll")]
    public static partial int SetForegroundWindow(nint window);

    [LibraryImport("user32.dll")]
    public static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    public static partial int FlashWindowEx(FlashInfo* info);

    [LibraryImport("user32.dll")]
    public static partial int GetMessageW(Message* message, nint window, uint first, uint last);

    [LibraryImport("user32.dll")]
    public static partial int TranslateMessage(Message* message);

    [LibraryImport("user32.dll")]
    public static partial nint DispatchMessageW(Message* message);

    [LibraryImport("user32.dll")]
    public static partial int IsDialogMessageW(nint window, Message* message);

    [LibraryImport("user32.dll")]
    public static partial int PostMessageW(nint window, uint message, nint w, nint l);

    [LibraryImport("user32.dll")]
    public static partial nint SendMessageW(nint window, uint message, nint w, nint l);

    [LibraryImport("user32.dll")]
    public static partial nuint SetTimer(nint window, nuint id, uint milliseconds, nint callback);

    [LibraryImport("user32.dll")]
    public static partial int InvalidateRect(nint window, Rect* area, int erase);

    [LibraryImport("user32.dll")]
    public static partial nint BeginPaint(nint window, PaintInfo* info);

    [LibraryImport("user32.dll")]
    public static partial int EndPaint(nint window, PaintInfo* info);

    [LibraryImport("user32.dll")]
    public static partial int GetClientRect(nint window, Rect* area);

    [LibraryImport("user32.dll")]
    public static partial int AdjustWindowRectExForDpi(Rect* area, uint style, int menu, uint exStyle, uint dpi);

    [LibraryImport("user32.dll")]
    public static partial uint GetDpiForWindow(nint window);

    [LibraryImport("user32.dll")]
    public static partial nint SetThreadDpiAwarenessContext(nint context);

    [LibraryImport("user32.dll")]
    public static partial nint MonitorFromWindow(nint window, uint fallback);

    [LibraryImport("user32.dll")]
    public static partial int GetMonitorInfoW(nint monitor, MonitorInfo* info);

    [LibraryImport("user32.dll")]
    public static partial int SystemParametersInfoW(uint action, uint size, void* data, uint flags);

    [LibraryImport("user32.dll")]
    public static partial uint GetSysColor(int index);

    [LibraryImport("user32.dll")]
    public static partial nint CreateIconFromResourceEx(byte* data, uint size, int icon, uint version, int width, int height, uint flags);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint PrivateExtractIconsW(string file, int index, int width, int height, nint* icon, uint* id, uint count, uint flags);

    [LibraryImport("user32.dll")]
    public static partial int DestroyIcon(nint icon);

    [LibraryImport("user32.dll")]
    public static partial int DrawIconEx(nint dc, int x, int y, nint icon, int width, int height, uint step, nint brush, uint flags);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int DrawTextW(nint dc, string text, int length, Rect* area, uint format);

    [LibraryImport("user32.dll")]
    public static partial int FillRect(nint dc, Rect* area, nint brush);

    [LibraryImport("user32.dll")]
    public static partial nint GetDC(nint window);

    [LibraryImport("user32.dll")]
    public static partial int ReleaseDC(nint window, nint dc);

    [LibraryImport("gdi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint CreateFontW(int height, int width, int escapement, int orientation, int weight, uint italic, uint underline, uint strike,
        uint charset, uint precision, uint clip, uint quality, uint family, string face);

    [LibraryImport("gdi32.dll")]
    public static partial nint CreateSolidBrush(uint color);

    [LibraryImport("gdi32.dll")]
    public static partial nint CreatePen(int style, int width, uint color);

    [LibraryImport("gdi32.dll")]
    public static partial nint SelectObject(nint dc, nint thing);

    [LibraryImport("gdi32.dll")]
    public static partial int DeleteObject(nint thing);

    [LibraryImport("gdi32.dll")]
    public static partial nint GetStockObject(int index);

    [LibraryImport("gdi32.dll")]
    public static partial uint SetTextColor(nint dc, uint color);

    [LibraryImport("gdi32.dll")]
    public static partial uint SetBkColor(nint dc, uint color);

    [LibraryImport("gdi32.dll")]
    public static partial int SetBkMode(nint dc, int mode);

    [LibraryImport("gdi32.dll")]
    public static partial int RoundRect(nint dc, int left, int top, int right, int bottom, int width, int height);

    [LibraryImport("gdi32.dll")]
    public static partial nint CreateCompatibleDC(nint dc);

    [LibraryImport("gdi32.dll")]
    public static partial int DeleteDC(nint dc);

    [LibraryImport("gdi32.dll")]
    public static partial nint CreateCompatibleBitmap(nint dc, int width, int height);

    [LibraryImport("gdi32.dll")]
    public static partial int SetStretchBltMode(nint dc, int mode);

    [LibraryImport("gdi32.dll")]
    public static partial int SetBrushOrgEx(nint dc, int x, int y, nint previous);

    [LibraryImport("gdi32.dll")]
    public static partial int StretchBlt(nint to, int x, int y, int width, int height, nint from, int fromX, int fromY, int fromWidth, int fromHeight, uint operation);

    [LibraryImport("dwmapi.dll")]
    public static partial int DwmSetWindowAttribute(nint window, uint attribute, int* value, uint size);
}
