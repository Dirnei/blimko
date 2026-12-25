using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;

namespace Blimko.Pin;

/// <summary>The window that asks for the PIN on Linux and macOS. It looks like <see cref="PinWindow"/>, the one for Windows.</summary>
public sealed class PinDialog : Window
{
    private readonly TaskCompletionSource<PromptAnswer> _answer = new();
    internal PinField? Field { get; }

    /// <param name="hidden">For the self-test: outside of the screen and without the focus.</param>
    public PinDialog(Prompt prompt, PromptText text, Palette colors, bool hidden = false)
    {
        RequestedThemeVariant = colors.Variant;
        foreach (var (name, brush) in colors.Brushes) Resources[name] = brush;
        Background = colors.Brushes["Win"];
        Foreground = colors.Brushes["Ink"];
        FontSize = 15;
        (Title, Width, SizeToContent, CanResize, CanMinimize) = (text.Title, 460, SizeToContent.Height, false, false);
        (Topmost, ShowInTaskbar, ShowActivated) = (true, !hidden, !hidden);
        WindowStartupLocation = hidden ? WindowStartupLocation.Manual : WindowStartupLocation.CenterScreen;
        if (hidden) Position = new(-30000, -30000);

        TextBlock Text(string s, string brush = "Ink") => new() { Text = s, TextWrapping = TextWrapping.Wrap, Foreground = colors.Brushes[brush] };

        var beside = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(18, 0, 0, 0) };
        var heading = Text(text.Heading);
        (heading.FontSize, heading.FontWeight) = (23, FontWeight.SemiBold);
        AutomationProperties.SetHeadingLevel(heading, 1);
        beside.Children.Add(heading);
        if (text.Reason != "") beside.Children.Add(Text(text.Reason, "Mute"));
        if (text.Facts.Length > 0)
        {
            var facts = new Grid { ColumnDefinitions = new("Auto,*"), Margin = new(0, 8, 0, 0), RowSpacing = 3, ColumnSpacing = 14 };
            foreach (var (name, value) in text.Facts)
            {
                var row = facts.RowDefinitions.Count;
                facts.RowDefinitions.Add(new(GridLength.Auto));
                TextBlock left = Text(name, "Mute"), right = Text(value);
                left.MaxWidth = 160;
                Grid.SetRow(left, row);
                Grid.SetRow(right, row);
                Grid.SetColumn(right, 1);
                facts.Children.Add(left);
                facts.Children.Add(right);
            }
            beside.Children.Add(facts);
        }

        var face = new Panel { Width = 84, Height = 76, Margin = new(0, 0, -8, 0), VerticalAlignment = VerticalAlignment.Center };
        face.Children.Add(new Border
        {
            Width = 76, Height = 76, CornerRadius = new(13), Background = new ImmutableSolidColorBrush(Color.Parse("#FFD23F")), HorizontalAlignment = HorizontalAlignment.Left,
            Child = new Image { Source = Icons.Face("touch"), Margin = new(3) },
        });
        if (text.Icon is { } who)
            face.Children.Add(new Border
            {
                Width = 40, Height = 40, CornerRadius = new(14), Background = colors.Brushes["Win"], HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(0, 0, 0, -7),
                Child = new IconView { Icon = who, Ink = colors.Brushes["Ink"], Backing = colors.Brushes["Win"], Margin = default, HorizontalAlignment = HorizontalAlignment.Center },
            });
        DockPanel.SetDock(face, Dock.Left);
        var all = new StackPanel { Margin = new(22, 20, 22, 22) };
        all.Children.Add(new DockPanel { Children = { face, beside } });

        if (!string.IsNullOrEmpty(text.GnuPg))
        {
            var said = Text(text.GnuPg);
            said.FontSize = 14;
            all.Children.Add(new Border { Background = colors.Brushes["Soft"], CornerRadius = new(8), Padding = new(14, 10), Margin = new(0, 16, 0, 0), Child = said });
        }
        if (!string.IsNullOrEmpty(text.Error))
        {
            var error = Text(text.Error, "Bad");
            (error.FontWeight, error.Margin) = (FontWeight.SemiBold, new(0, 16, 0, 0));
            all.Children.Add(error);
        }
        var isPin = prompt.Kind == PromptKind.Pin;
        if (isPin)
        {
            Field = new() { Ink = colors.Brushes["Ink"], Back = colors.Brushes["Win"], Line = colors.Brushes["Go"], Margin = new(0, string.IsNullOrEmpty(text.Error) ? 20 : 8, 0, 0) };
            AutomationProperties.SetName(Field, string.Join(". ", new[] { text.Label, text.Error?.TrimEnd('.') }.Where(t => !string.IsNullOrEmpty(t))));
            all.Children.Add(Field);
        }
        if (!string.IsNullOrEmpty(text.Warning))
        {
            var warning = Text(text.Warning, "Mute");
            (warning.FontSize, warning.Margin) = (14, new(0, 12, 0, 0));
            all.Children.Add(warning);
        }

        // From right to left, but Tab starts with OK.
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 10, Margin = new(0, 18, 0, 0) };
        Button Add(string? caption, string usual, PromptResult result)
        {
            // gpg-agent's buttons can be in another language, but for a PIN everything else is Blimko's own text.
            var b = new Button
            {
                Content = new AccessText { Text = isPin || string.IsNullOrWhiteSpace(caption) ? usual : caption, TextTrimming = TextTrimming.CharacterEllipsis }, Height = 44, MinWidth = 88, MaxWidth = 130, Margin = default,
                TabIndex = buttons.Children.Count + 1, IsDefault = result == PromptResult.Ok, IsCancel = result == PromptResult.Cancelled,
            };
            b.Click += (_, _) => Press(result);
            buttons.Children.Insert(0, b);
            return b;
        }
        var focused = Add(prompt.Ok, "OK", PromptResult.Ok);
        focused.Classes.Add("primary");
        if (prompt.Kind == PromptKind.Confirm && !string.IsNullOrWhiteSpace(prompt.NotOk)) Add(prompt.NotOk, "No", PromptResult.NotOk);
        if (prompt.Kind != PromptKind.Message) focused = Add(prompt.Cancel, "Cancel", PromptResult.Cancelled);
        else focused.IsCancel = true;
        all.Children.Add(buttons);
        Content = all;

        Opened += (_, _) => ((Control?)Field ?? focused).Focus();
        Closed += (_, _) =>
        {
            Field?.Clear();
            _answer.TrySetResult(new(PromptResult.Cancelled));
        };

        void Press(PromptResult result)
        {
            if (result != PromptResult.Ok || Field is null) Finish(new(result));
            // A YubiKey has no empty PIN, so this was a slip. A password in GnuPG can be empty.
            else if (Field.IsEmpty && text.Label == PromptText.PinLabel) Field.Focus();
            else Finish(PromptAnswer.Entered(Field.Take()));
        }
    }

    private void Finish(PromptAnswer answer)
    {
        if (!_answer.TrySetResult(answer)) answer.Pin?.Dispose();
        Close();
    }

    /// <summary>Shows the window until it is answered. Only for the thread of the windows.</summary>
    public async Task<PromptAnswer> AskAsync(TimeSpan? timeout, CancellationToken stop)
    {
        var limit = new DispatcherTimer { Interval = timeout is { } t ? TimeSpan.FromMilliseconds(Math.Clamp(t.TotalMilliseconds, 1, int.MaxValue)) : TimeSpan.FromDays(1) };
        limit.Tick += (_, _) => Finish(new(PromptResult.TimedOut));
        if (timeout is not null) limit.Start();
        using var _ = stop.Register(() => Dispatcher.UIThread.Post(() => Finish(new(PromptResult.Cancelled))));
        try
        {
            Show();
            return await _answer.Task;
        }
        finally { limit.Stop(); }
    }
}
