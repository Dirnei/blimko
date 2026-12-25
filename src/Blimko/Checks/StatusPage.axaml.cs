using System.ComponentModel;
using Avalonia.Automation;
using Avalonia.Controls;

namespace Blimko.Checks;

public sealed partial class StatusPage : UserControl
{
    private StatusModel? _model;

    public StatusPage() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_model is not null) _model.PropertyChanged -= OnModelChanged;
        _model = DataContext as StatusModel;
        if (_model is null) return;
        _model.PropertyChanged += OnModelChanged;
        ShowFace(_model);
    }

    // The model lives longer than the window.
    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_model is not null) _model.PropertyChanged -= OnModelChanged;
    }

    protected override void OnAttachedToVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_model is null) return;
        _model.PropertyChanged -= OnModelChanged;
        _model.PropertyChanged += OnModelChanged;
        ShowFace(_model);
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StatusModel.View)) ShowFace(_model!);
    }

    private void ShowFace(StatusModel model)
    {
        var face = model.View.Mood switch { Mood.Waiting => "touch", Mood.Asleep => "asleep", Mood.Missing => "missing", Mood.Curious => "update", _ => "ready" };
        Face.Source = Icons.Find(new(Symbol.Key) { Face = face }, light: true);
        AutomationProperties.SetName(Face, "Blimko, " + face);
    }
}
