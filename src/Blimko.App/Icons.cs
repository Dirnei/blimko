using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Blimko.Core.Presentation;
using Microsoft.Win32;

namespace Blimko.App;

/// <summary>Finds pictures that are already on this PC: the Store logo of a WSL system and the icon of a program.</summary>
internal static partial class Icons
{
    private static readonly Dictionary<(IconRef, bool), ImageSource?> Known = []; // only used by the window's thread

    public static ImageSource? Find(IconRef icon, bool light)
    {
        lock (Known)
        {
            if (Known.TryGetValue((icon, light), out var known)) return known;
            ImageSource? image = null;
            try
            {
                image = icon.Face is { } face ? Face(face) : icon.System is { } system ? OfSystem(system, light) : icon.File is { } file ? OfProgram(file) : null;
                image?.Freeze();
            }
            catch (Exception) { } // a broken picture must not break the page; there is a symbol instead
            return Known[(icon, light)] = image;
        }
    }

    private static DrawingImage Face(string face)
    {
        using var r = new StreamReader(typeof(Icons).Assembly.GetManifestResourceStream($"blimko-{face}.svg")!);
        return new(SvgDrawing.Read(r.ReadToEnd()).Drawing);
    }

    private static BitmapSource? OfProgram(string file)
    {
        if (file is not [_, ':', '\\', ..] || !File.Exists(file)) return null;
        using var icon = System.Drawing.Icon.ExtractIcon(file, 0, 48);
        return icon is null ? null : Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
    }

    private static BitmapFrame? OfSystem(string system, bool light)
    {
        using var root = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Lxss");
        foreach (var id in root?.GetSubKeyNames() ?? [])
        {
            using var k = root!.OpenSubKey(id);
            if (k?.GetValue("DistributionName") as string != system) continue;
            if (k.GetValue("PackageFamilyName") is string { Length: > 0 } family && PackageFolder(family) is { } package)
            {
                var assets = Path.Combine(package, "Assets");
                if (Directory.Exists(assets) && PickLogo(Directory.GetFiles(assets, "*.png").Select(f => Path.GetFileName(f)!), light) is { } logo)
                    return Load(Path.Combine(assets, logo));
            }
            // Systems that were not installed from the Store have their icon next to the disk.
            if (k.GetValue("BasePath") is string folder && Path.Combine(folder, "shortcut.ico") is var ico && File.Exists(ico)) return Load(ico);
        }
        return null;
    }

    private static BitmapFrame Load(string file)
    {
        using var s = File.OpenRead(file);
        return BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.MaxBy(f => f.PixelWidth)!;
    }

    /// <summary>The small logo without a coloured plate, in the size closest above 48 pixels.</summary>
    internal static string? PickLogo(IEnumerable<string> files, bool light)
    {
        return files.Where(f => f.Contains("Logo", StringComparison.OrdinalIgnoreCase) && !f.Contains("contrast", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => f.Contains("44x44")).ThenByDescending(Plate).ThenBy(Distance).ThenBy(f => f, StringComparer.Ordinal).FirstOrDefault();

        int Plate(string f) => f.Contains("altform-lightunplated") ? (light ? 2 : 0) : f.Contains("altform-unplated") ? 1 : 0;
        int Distance(string f) => TargetSize().Match(f) is { Success: true } m && int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) is var size
            ? size >= 48 ? size - 48 : 1000 - size : 500;
    }

    [GeneratedRegex(@"targetsize-(\d{1,4})")]
    private static partial Regex TargetSize();

    private static unsafe string? PackageFolder(string family)
    {
        uint count = 0, length = 0;
        GetPackagesByPackageFamily(family, ref count, null, ref length, null);
        if (count == 0) return null;
        var names = new nint[count];
        var buffer = new char[length];
        fixed (nint* n = names)
        fixed (char* b = buffer)
        {
            if (GetPackagesByPackageFamily(family, ref count, n, ref length, b) != 0 || count == 0) return null;
            var name = new string((char*)n[0]);
            var path = stackalloc char[1024];
            uint size = 1024;
            return GetPackagePathByFullName(name, ref size, path) == 0 ? new string(path) : null;
        }
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int GetPackagesByPackageFamily(string family, ref uint count, nint* names, ref uint length, char* buffer);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int GetPackagePathByFullName(string name, ref uint length, char* path);
}

/// <summary>Draws a picture, or a symbol when there is none. The text beside it says the same, so screen readers skip it.</summary>
internal sealed class IconView : FrameworkElement
{
    private static readonly Typeface Symbols = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(IconRef), typeof(IconView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty InkProperty = DependencyProperty.Register(nameof(Ink), typeof(Brush), typeof(IconView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty BackingProperty = DependencyProperty.Register(nameof(Backing), typeof(Brush), typeof(IconView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IconRef? Icon { get => (IconRef?)GetValue(IconProperty); set => SetValue(IconProperty, value); }
    /// <summary>The colour of a symbol.</summary>
    public Brush? Ink { get => (Brush?)GetValue(InkProperty); set => SetValue(InkProperty, value); }
    /// <summary>What is behind the picture. Some logos have a version for light backgrounds.</summary>
    public Brush? Backing { get => (Brush?)GetValue(BackingProperty); set => SetValue(BackingProperty, value); }

    public IconView() => RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);

    protected override void OnRender(DrawingContext dc)
    {
        if (Icon is not { } icon) return;
        var light = Backing is SolidColorBrush { Color: var c } && c.R + c.G + c.B > 382;
        if (Icons.Find(icon, light) is { } image)
        {
            var scale = Math.Min(ActualWidth / image.Width, ActualHeight / image.Height);
            var size = new Size(image.Width * scale, image.Height * scale);
            dc.DrawImage(image, new(new((ActualWidth - size.Width) / 2, (ActualHeight - size.Height) / 2), size));
            return;
        }
        var symbol = icon.Symbol switch { Symbol.Key => "\uE8D7", Symbol.Lock => "\uE72E", Symbol.Power => "\uE7E8", Symbol.Bell => "\uEA8F", _ => "\uE756" };
        var text = new FormattedText(symbol, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Symbols, ActualHeight * 0.75, Ink ?? Brushes.Gray, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(text, new((ActualWidth - text.Width) / 2, (ActualHeight - text.Height) / 2));
    }
}
