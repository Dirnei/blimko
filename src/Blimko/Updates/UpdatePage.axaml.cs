using Avalonia.Controls;
using Blimko.Checks;

namespace Blimko.Updates;

public sealed partial class UpdatePage : UserControl
{
    public UpdatePage()
    {
        InitializeComponent();
        Face.Source = Icons.Find(new(Symbol.Key) { Face = "update" }, light: true);
    }
}
