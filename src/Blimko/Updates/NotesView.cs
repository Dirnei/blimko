using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace Blimko.Updates;

/// <summary>
/// Shows release notes. It knows headings, lists and bold text. Everything else, such as HTML, pictures and links,
/// stays the text it is, so notes can neither run nor load anything.
/// </summary>
public sealed class NotesView : StackPanel
{
    public static readonly StyledProperty<string> NotesProperty = AvaloniaProperty.Register<NotesView, string>(nameof(Notes), "");

    public string Notes { get => GetValue(NotesProperty); set => SetValue(NotesProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == NotesProperty) Fill(Notes ?? "");
    }

    private void Fill(string notes)
    {
        Children.Clear();
        foreach (var raw in notes.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).Where(l => l != "").Take(200))
        {
            var heading = raw.StartsWith('#');
            var item = raw.StartsWith("- ") || raw.StartsWith("* ");
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new(item ? 14 : 0, heading ? 8 : 2, 0, 2) };
            if (heading) text.FontWeight = FontWeight.SemiBold;
            if (item) text.Inlines!.Add(new Run("•  "));
            var bold = false;
            foreach (var part in (heading ? raw.TrimStart('#').Trim() : item ? raw[2..].Trim() : raw).Split("**"))
            {
                if (part != "") text.Inlines!.Add(new Run(part) { FontWeight = bold || heading ? FontWeight.SemiBold : FontWeight.Normal });
                bold = !bold;
            }
            Children.Add(text);
        }
    }
}
