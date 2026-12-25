using Avalonia.Automation;
using Avalonia.Controls;

namespace Blimko.Activity;

public sealed partial class ActivityPage : UserControl
{
    public ActivityPage()
    {
        InitializeComponent();
        List.ContainerPrepared += (_, e) =>
        {
            var line = List.Items[e.Index];
            e.Container.Focusable = line is not DayHeading;
            AutomationProperties.SetName(e.Container, line?.ToString());
        };
    }
}
