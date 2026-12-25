using Avalonia;
using Avalonia.Markup.Xaml;

namespace Blimko.Desktop;

public sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);
}
