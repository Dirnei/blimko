using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using Blimko.Core.Presentation;
using Microsoft.Win32;

namespace Blimko.App;

internal partial class MainWindow : Window
{
    private readonly MainViewModel _model;

    public MainWindow(MainViewModel model)
    {
        _model = model;
        ApplyTheme(Theme.FromWindows());
        DataContext = model;
        InitializeComponent();
        using (var s = typeof(MainWindow).Assembly.GetManifestResourceStream("tray-ready.ico")!)
            Icon = System.Windows.Media.Imaging.BitmapFrame.Create(s, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
        NewFace.Source = Icons.Find(new(Symbol.Key) { Face = "update" }, light: true);
        ShowFace();
        StatusTab.PreviewMouseLeftButtonDown += (_, _) => model.ShowUpdate = false;
        model.PropertyChanged += OnModelChanged;
        Activated += (_, _) => { model.RefreshDays(); model.RefreshSystems(); _ = model.RefreshStepsAsync(); };
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
        Closed += (_, _) =>
        {
            model.PropertyChanged -= OnModelChanged;
            SystemEvents.UserPreferenceChanged -= OnPreferenceChanged; // a static event would keep the window alive
        };
    }

    internal void ApplyTheme(Theme theme)
    {
        ThemeMode = theme.Mode; // scroll bars and the title bar
        foreach (var (name, brush) in theme.Brushes) Resources[name] = brush;
        SetResourceReference(BackgroundProperty, "Win");
        SetResourceReference(ForegroundProperty, "Ink");
    }

    private void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e) => Dispatcher.BeginInvoke(() => ApplyTheme(Theme.FromWindows()));

    private void OnModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.View)) return;
        ShowFace();
        // Lets a screen reader say the new state.
        foreach (var text in new UIElement[] { Headline, Explanation })
            UIElementAutomationPeer.FromElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void ShowFace()
    {
        var face = _model.View.Mood switch { Mood.Waiting => "touch", Mood.Asleep => "asleep", Mood.Missing => "missing", Mood.Curious => "update", _ => "ready" };
        Face.Source = Icons.Find(new(Symbol.Key) { Face = face }, light: true);
        AutomationProperties.SetName(Face, "Blimko, " + face);
    }
}

/// <summary>The colours of docs/mockups/app.html, or those of Windows in a high contrast theme.</summary>
internal sealed record Theme(ThemeMode Mode, Dictionary<string, Brush> Brushes)
{
    public static Theme Light { get; } = Create(ThemeMode.Light, "#1d2b3a", "#ffffff", "#f1f5f6", "#546373", "#dbe3e6", "#0b756d", "#ffffff", "#c2351b");
    public static Theme Dark { get; } = Create(ThemeMode.Dark, "#eef4f6", "#1b242e", "#27323e", "#a9b8c4", "#384553", "#4fdccd", "#0c2422", "#ff917c");

    public static Theme FromWindows()
    {
        if (SystemParameters.HighContrast)
            return new(ThemeMode.System, new()
            {
                ["Ink"] = SystemColors.WindowTextBrush, ["Win"] = SystemColors.WindowBrush, ["Soft"] = SystemColors.ControlBrush, ["Mute"] = SystemColors.WindowTextBrush,
                ["Line"] = SystemColors.WindowTextBrush, ["Go"] = SystemColors.HighlightBrush, ["GoInk"] = SystemColors.HighlightTextBrush, ["Bad"] = SystemColors.WindowTextBrush,
                ["ButtonLine"] = SystemColors.WindowTextBrush,
            });
        return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0 ? Dark : Light;
    }

    private static Theme Create(ThemeMode mode, params string[] colors)
    {
        string[] names = ["Ink", "Win", "Soft", "Mute", "Line", "Go", "GoInk", "Bad"];
        var brushes = names.Zip(colors).ToDictionary(x => x.First, x => (Brush)new SolidColorBrush((Color)ColorConverter.ConvertFromString(x.Second)));
        brushes["ButtonLine"] = System.Windows.Media.Brushes.Transparent;
        foreach (var b in brushes.Values) b.Freeze();
        return new(mode, brushes);
    }
}
