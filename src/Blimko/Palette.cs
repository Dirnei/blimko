using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Platform;
using Avalonia.Styling;
using Blimko.Pin;

namespace Blimko;

/// <summary>The colours of docs/mockups/app.html, or those of Windows in a high contrast theme.</summary>
public sealed record Palette(ThemeVariant Variant, Dictionary<string, ISolidColorBrush> Brushes)
{
    private static readonly string[] Names = ["Ink", "Win", "Soft", "Mute", "Line", "Go", "GoInk", "Bad"];

    public static Palette Light { get; } = Create(ThemeVariant.Light, Colors.Transparent, "#1d2b3a", "#ffffff", "#f1f5f6", "#546373", "#dbe3e6", "#0b756d", "#ffffff", "#c2351b");
    public static Palette Dark { get; } = Create(ThemeVariant.Dark, Colors.Transparent, "#eef4f6", "#1b242e", "#27323e", "#a9b8c4", "#384553", "#4fdccd", "#0c2422", "#ff917c");

    public static Palette Of(IPlatformSettings? system)
    {
        var colors = system?.GetColorValues();
        var usual = colors?.ThemeVariant == PlatformThemeVariant.Dark ? Dark : Light;
        if (colors?.ContrastPreference != ColorContrastPreference.High || !OperatingSystem.IsWindows()) return usual;
        string text = Windows(8), back = Windows(5), button = Windows(15), marked = Windows(13), markedText = Windows(14);
        return Create(usual.Variant, Color.Parse(text), text, back, button, text, text, marked, markedText, text);
    }

    /// <summary>GetSysColor has the colours of the contrast theme that the user chose.</summary>
    private static string Windows(int index)
    {
        var c = PinNative.GetSysColor(index);
        return $"#{c & 0xff:x2}{c >> 8 & 0xff:x2}{c >> 16 & 0xff:x2}";
    }

    private static Palette Create(ThemeVariant variant, Color buttonLine, params string[] colors)
    {
        var brushes = Names.Zip(colors).ToDictionary(x => x.First, x => (ISolidColorBrush)new ImmutableSolidColorBrush(Color.Parse(x.Second)));
        brushes["ButtonLine"] = new ImmutableSolidColorBrush(buttonLine);
        return new(variant, brushes);
    }
}
