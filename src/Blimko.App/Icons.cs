using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Blimko.Core.Presentation;
using Blimko.Core.Windows;

namespace Blimko.App;

/// <summary>Finds pictures that are already on this PC: the Store logo of a WSL system and the icon of a program.</summary>
internal static class Icons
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
                image = icon.Face is { } face ? Face(face) : icon.System is { } system ? PictureFiles.OfSystem(system, light) is { } logo ? Load(logo) : null : icon.File is { } program && PictureFiles.OfProgram(program) is { } file ? OfProgram(file) : null;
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
        using var icon = System.Drawing.Icon.ExtractIcon(file, 0, 48);
        return icon is null ? null : Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
    }

    private static BitmapFrame Load(string file)
    {
        using var s = File.OpenRead(file);
        return BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.MaxBy(f => f.PixelWidth)!;
    }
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
        var symbol = icon.Symbol switch { Symbol.Key => "\uE8D7", Symbol.Lock => "\uE72E", Symbol.Power => "\uE7E8", Symbol.Bell => "\uEA8F", Symbol.Update => "\uE895", _ => "\uE756" };
        var text = new FormattedText(symbol, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Symbols, ActualHeight * 0.75, Ink ?? Brushes.Gray, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(text, new((ActualWidth - text.Width) / 2, (ActualHeight - text.Height) / 2));
    }
}
