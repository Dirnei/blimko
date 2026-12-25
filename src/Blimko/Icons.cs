using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.Imaging;
using Blimko.Activity;
using Blimko.Checks;

namespace Blimko;

/// <summary>Finds pictures that are already on this PC: the Store logo of a WSL system and the icon of a program.</summary>
public static class Icons
{
    private static readonly Dictionary<(IconRef, bool), IImage?> Known = []; // only used by the window's thread

    public static IImage? Find(IconRef icon, bool light)
    {
        lock (Known)
        {
            if (Known.TryGetValue((icon, light), out var known)) return known;
            IImage? image = null;
            try
            {
                image = icon.Face is { } face ? Face(face)
                    : !OperatingSystem.IsWindows() ? null
                    : icon.System is { } system ? PictureFiles.OfSystem(system, light) is { } logo ? Load(logo) : null
                    : icon.File is { } program && PictureFiles.OfProgram(program) is { } file ? ProgramIcon.Read(file, 48) : null;
            }
            catch (Exception) { } // a broken picture must not break the page; there is a symbol instead
            return Known[(icon, light)] = image;
        }
    }

    public static DrawingImage Face(string face)
    {
        using var r = new StreamReader(typeof(Icons).Assembly.GetManifestResourceStream($"blimko-{face}.svg")!);
        return new(SvgDrawing.Read(r.ReadToEnd()).Drawing);
    }

    private static Bitmap? Load(string file)
    {
        if (file.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)) return ProgramIcon.Read(file, 48);
        using var s = File.OpenRead(file);
        return new(s);
    }
}

/// <summary>Draws a picture, or a symbol when there is none. The text beside it says the same, so screen readers skip it.</summary>
public sealed class IconView : Control
{
    public static readonly StyledProperty<IconRef?> IconProperty = AvaloniaProperty.Register<IconView, IconRef?>(nameof(Icon));
    public static readonly StyledProperty<IBrush?> InkProperty = AvaloniaProperty.Register<IconView, IBrush?>(nameof(Ink));
    public static readonly StyledProperty<IBrush?> BackingProperty = AvaloniaProperty.Register<IconView, IBrush?>(nameof(Backing));

    public IconRef? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }
    /// <summary>The colour of a symbol.</summary>
    public IBrush? Ink { get => GetValue(InkProperty); set => SetValue(InkProperty, value); }
    /// <summary>What is behind the picture. Some logos have a version for light backgrounds.</summary>
    public IBrush? Backing { get => GetValue(BackingProperty); set => SetValue(BackingProperty, value); }

    static IconView() => AffectsRender<IconView>(IconProperty, InkProperty, BackingProperty);
    public IconView() => RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);

    // Lines on a square of 24 by 24.
    private static readonly Dictionary<Symbol, Geometry> Symbols = new()
    {
        [Symbol.Key] = Geometry.Parse("M12 12.5A4.5 4.5 0 1 1 3 12.5A4.5 4.5 0 1 1 12 12.5M12 12.5H21V16M17 12.5V15.5"),
        [Symbol.Lock] = Geometry.Parse("M6 10.5H18V20H6ZM8.5 10.5V7.5A3.5 3.5 0 0 1 15.5 7.5V10.5M12 14.5V16.5"),
        [Symbol.Terminal] = Geometry.Parse("M3 5H21V19H3ZM7 9.5L10 12L7 14.5M12.5 15H17"),
        [Symbol.Power] = Geometry.Parse("M12 3.5V11.5M7.5 6.5A7.5 7.5 0 1 0 16.5 6.5"),
        [Symbol.Bell] = Geometry.Parse("M4.5 17H19.5C17.5 15 17.5 13 17.5 10A5.5 5.5 0 0 0 6.5 10C6.5 13 6.5 15 4.5 17ZM10 20H14"),
        [Symbol.Update] = Geometry.Parse("M19.5 12A7.5 7.5 0 0 1 5.6 16M4.5 12A7.5 7.5 0 0 1 18.4 8M18.8 4V8.2H14.6M5.2 20V15.8H9.4"),
    };

    public override void Render(DrawingContext dc)
    {
        if (Icon is not { } icon) return;
        var light = Backing is ISolidColorBrush { Color: var c } && c.R + c.G + c.B > 382;
        if (Icons.Find(icon, light) is { } image)
        {
            var scale = Math.Min(Bounds.Width / image.Size.Width, Bounds.Height / image.Size.Height);
            var size = image.Size * scale;
            dc.DrawImage(image, new(new((Bounds.Width - size.Width) / 2, (Bounds.Height - size.Height) / 2), size));
            return;
        }
        var part = Math.Min(Bounds.Width, Bounds.Height) * 0.9 / 24;
        using (dc.PushTransform(Matrix.CreateScale(part, part) * Matrix.CreateTranslation((Bounds.Width - 24 * part) / 2, (Bounds.Height - 24 * part) / 2)))
            dc.DrawGeometry(null, new Pen(Ink ?? Brushes.Gray, 1.7, null, PenLineCap.Round, PenLineJoin.Round), Symbols[icon.Symbol]);
    }
}
