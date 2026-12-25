using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Blimko.Pin;

namespace Blimko.Activity;

/// <summary>Reads the icon of a program or an .ico file of Windows.</summary>
internal static unsafe partial class ProgramIcon
{
    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo { public int Icon, X, Y; public nint Mask, Color; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Header { public uint Size; public int Width, Height; public ushort Planes, Bits; public uint Compression, ImageSize; public int X, Y; public uint Used, Important; }

    [LibraryImport("user32.dll")]
    private static partial int GetIconInfo(nint icon, IconInfo* info);

    [LibraryImport("gdi32.dll")]
    private static partial int GetDIBits(nint dc, nint bitmap, uint start, uint lines, void* pixels, Header* header, uint usage);

    public static Bitmap? Read(string file, int size)
    {
        nint icon = 0;
        uint id;
        if (PinNative.PrivateExtractIconsW(file, 0, size, size, &icon, &id, 1, 0) != 1 || icon == 0) return null;
        IconInfo info;
        var known = GetIconInfo(icon, &info) != 0;
        PinNative.DestroyIcon(icon);
        if (!known) return null;
        var dc = PinNative.GetDC(0);
        try
        {
            if (info.Color == 0) return null; // only black and white
            var colors = Pixels(dc, info.Color, size);
            if (colors is null) return null;
            // Icons of old programs have no transparency of their own but a mask.
            if (!colors.Any(p => p >> 24 != 0) && Pixels(dc, info.Mask, size) is { } mask)
                for (var i = 0; i < colors.Length; i++) colors[i] = (mask[i] & 0xffffff) == 0 ? colors[i] | 0xff000000 : 0;
            fixed (uint* p = colors)
                return new(PixelFormat.Bgra8888, AlphaFormat.Unpremul, (nint)p, new PixelSize(size, size), new Vector(96, 96), size * 4);
        }
        finally
        {
            PinNative.ReleaseDC(0, dc);
            if (info.Color != 0) PinNative.DeleteObject(info.Color);
            if (info.Mask != 0) PinNative.DeleteObject(info.Mask);
        }
    }

    private static uint[]? Pixels(nint dc, nint bitmap, int size)
    {
        var header = new Header { Size = (uint)sizeof(Header), Width = size, Height = -size, Planes = 1, Bits = 32 };
        var pixels = new uint[size * size];
        fixed (uint* p = pixels) return GetDIBits(dc, bitmap, 0, (uint)size, p, &header, 0) == size ? pixels : null;
    }
}
