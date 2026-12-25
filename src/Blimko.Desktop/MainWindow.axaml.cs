using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform;

namespace Blimko.Desktop;

public sealed partial class MainWindow : Window
{
    /// <param name="fixedColors">Null to follow the system.</param>
    public MainWindow(MainModel model, Palette? fixedColors = null)
    {
        var system = Application.Current!.PlatformSettings;
        Use(fixedColors ?? Palette.Of(system));
        DataContext = model;
        InitializeComponent();
        Icon = new(typeof(MainWindow).Assembly.GetManifestResourceStream("tray-ready.ico")!);
        StatusTab.AddHandler(PointerPressedEvent, (_, _) => model.ShowUpdate = false, RoutingStrategies.Tunnel);
        Activated += (_, _) => { model.Refresh(); _ = model.Status.RefreshStepsAsync(); };
        if (fixedColors is not null || system is null) return;
        void Follow(object? sender, PlatformColorValues e) => Use(Palette.Of(system));
        system.ColorValuesChanged += Follow;
        Closed += (_, _) => system.ColorValuesChanged -= Follow;
    }

    internal void Use(Palette colors)
    {
        RequestedThemeVariant = colors.Variant; // scroll bars and the title bar
        foreach (var (name, brush) in colors.Brushes) Resources[name] = brush;
    }
}
