using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace Blimko.App;

/// <summary>
/// Shows release notes. It knows headings, lists and bold text. Everything else, such as HTML, pictures and links,
/// stays the text it is, so notes can neither run nor load anything.
/// </summary>
internal sealed class NotesView : StackPanel
{
    public static readonly DependencyProperty NotesProperty = DependencyProperty.Register(nameof(Notes), typeof(string), typeof(NotesView),
        new PropertyMetadata("", (d, e) => ((NotesView)d).Fill((string)e.NewValue)));

    public string Notes { get => (string)GetValue(NotesProperty); set => SetValue(NotesProperty, value); }

    private void Fill(string notes)
    {
        Children.Clear();
        foreach (var raw in notes.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).Where(l => l != "").Take(200))
        {
            var heading = raw.StartsWith('#');
            var item = raw.StartsWith("- ") || raw.StartsWith("* ");
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new(item ? 14 : 0, heading ? 8 : 2, 0, 2) };
            text.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
            if (heading) text.FontWeight = FontWeights.SemiBold;
            if (item) text.Inlines.Add(new Run("•  "));
            var bold = false;
            foreach (var part in (heading ? raw.TrimStart('#').Trim() : item ? raw[2..].Trim() : raw).Split("**"))
            {
                if (part != "") text.Inlines.Add(new Run(part) { FontWeight = bold || heading ? FontWeights.SemiBold : FontWeights.Normal });
                bold = !bold;
            }
            Children.Add(text);
        }
    }
}
