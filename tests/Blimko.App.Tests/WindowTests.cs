using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Blimko.App;
using Blimko.Core;
using Blimko.Core.Activity;
using Blimko.Core.Agent;
using Blimko.Core.Control;
using Blimko.Core.Presentation;
using Blimko.Core.Setup;

internal sealed class FakeBackend : IBackend
{
    public List<ControlMessage> Sent = [];
    public List<string> Calls = [];
    public string Copied = "";
    public WslResult Wsl = new(true, "Open a new shell to use it.", []);
    public string? AutostartProblem;
    public Task<ControlMessage> SendAsync(ControlMessage m) { Sent.Add(m); return Task.FromResult(new ControlMessage(ControlMessage.Result) { Ok = true, Text = m.Type == ControlMessage.Repair ? "gpg-agent was restarted" : null }); }
    public void StartBridge() => Calls.Add("start");
    public string? PinProblem;
    public string? SetPinWindow(bool on) { Calls.Add("pin window " + on); return PinProblem; }
    public string? SetAutostart(bool on) { Calls.Add("autostart " + on); return AutostartProblem; }
    public string[] Installed = ["Debian", "Ubuntu-22.04"];
    public string[] WslSystems() => Installed;
    public bool OtherAgent;
    public bool SshUsesOtherAgent() => OtherAgent;
    public Exception? Fails;
    public WslResult SwitchWsl(string system, bool on) { Calls.Add($"{system} {on}"); return Fails is null ? Wsl : throw Fails; }
    public Check[] Steps = [];
    public Task<Check[]> OpenStepsAsync() => Task.FromResult(Steps);
    public void UseForSsh() => Calls.Add("use for ssh");
    public Task<string> DiagnosisAsync() => Task.FromResult("diagnosis");
    public void OpenLog() { if (Fails is not null) throw Fails; Calls.Add("log"); }
    public void Copy(string text) => Copied = text;
}

public sealed partial class WindowTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 19, 42, 0, TimeSpan.Zero);
    private static readonly BridgeState Ready = new() { KeyPresent = true };
    private static readonly Dictionary<string, BridgeState?> Situations = new()
    {
        ["ready"] = Ready,
        ["touch"] = Ready with { Waiting = new(1, true, "Git", null, "git", "github.com") },
        ["missing"] = new() { KeyLastSeen = Now },
        ["stuck"] = Ready with { Agent = AgentState.NotAnswering, Problem = Repairer.AgentNotStarted },
        ["repairing"] = Ready with { Repairing = "Restarting gpg-agent" },
        ["bridge-gone"] = null,
    };
    private static string Pictures => Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "pictures")).FullName;

    private readonly Instance _instance = Instance.Named("app-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly FakeBackend _backend = new();
    private readonly FakeUpdates _updates = new();
    public void Dispose() { if (Directory.Exists(_instance.DataFolder)) Directory.Delete(_instance.DataFolder, true); }

    /// <summary>WPF needs a thread of its own kind.</summary>
    private static void Sta(Func<Task> test)
    {
        ExceptionDispatchInfo? error = null;
        var t = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var frame = new DispatcherFrame();
            async void Run()
            {
                try { await test(); }
                catch (Exception e) { error = ExceptionDispatchInfo.Capture(e); }
                frame.Continue = false;
            }
            Dispatcher.CurrentDispatcher.BeginInvoke(Run);
            Dispatcher.PushFrame(frame);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        error?.Throw();
    }

    private MainViewModel Model() => new(_instance, _backend, _updates);

    private static MainWindow Open(MainViewModel model, Theme theme)
    {
        var w = new MainWindow(model) { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0 };
        w.ApplyTheme(theme);
        w.Show();
        Settle(w);
        return w;
    }

    private static void Settle(Window w)
    {
        w.UpdateLayout();
        w.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }

    private static void Picture(MainWindow w, string name)
    {
        var content = (FrameworkElement)w.Content;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(w.Background, null, new(0, 0, content.ActualWidth, content.ActualHeight));
            dc.DrawRectangle(new VisualBrush(content) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new(0, 0, content.ActualWidth, content.ActualHeight) }, null, new(0, 0, content.ActualWidth, content.ActualHeight));
        }
        var b = new RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        b.Render(visual);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(b) } };
        using var f = File.Create(Path.Combine(Pictures, name + ".png"));
        png.Save(f);
    }

    private static List<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        var result = new List<T>();
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) result.Add(t);
            result.AddRange(All<T>(c));
        }
        return result;
    }

    private static ActivityEntry[] Sample =>
    [
        new(EntryKind.Started, Now.AddHours(-3)) { Detail = "Version 0.1.0" },
        new(EntryKind.Repair, Now.AddHours(-2)) { Detail = "gpg-agent was restarted" },
        new(EntryKind.Login, Now.AddHours(-1)) { Program = "ssh", System = "Debian", User = "deploy", Result = EntryResult.Failed, Detail = "The YubiKey was not found" },
        new(EntryKind.Login, Now) { Program = "Git", StartedBy = "VS Code", User = "git", Server = "github.com", ProgramFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe") },
    ];

    [Theory]
    [InlineData("ready", "All good!", null)]
    [InlineData("touch", "Your key needs you", "Cancel request")]
    [InlineData("missing", "Where is my hat?", "Check again")]
    [InlineData("stuck", "gpg-agent fell asleep", "Fix it")]
    [InlineData("repairing", "One moment…", null)]
    [InlineData("bridge-gone", "Blimko is asleep", "Wake it up")]
    public void Status_page_shows_the_situation(string situation, string title, string? button) => Sta(() =>
    {
        foreach (var (name, theme) in new[] { ("light", Theme.Light), ("dark", Theme.Dark) })
        {
            var model = Model();
            if (Situations[situation] is { } state) model.Receive(new(ControlMessage.State) { Bridge = state });
            var w = Open(model, theme);
            Assert.Contains(All<TextBlock>(w), t => t.Text == title);
            Assert.Equal(button, All<Button>(w).Where(b => b.IsVisible).Select(b => b.Content as string).FirstOrDefault(c => c is not null));
            Assert.Equal(3, All<TextBlock>(w).Count(t => t.Text is "YubiKey" or "GPG agent" or "Windows SSH"));
            Picture(w, $"{situation}-{name}");
            w.Close();
        }
        return Task.CompletedTask;
    });

    [Fact]
    public void Buttons_do_what_they_say() => Sta(async () =>
    {
        var model = Model();
        model.Receive(new(ControlMessage.State) { Bridge = Situations["touch"] });
        await model.RunAsync(UserAction.CancelRequest);
        Assert.Equal((ControlMessage.Cancel, 1L), (_backend.Sent[^1].Type, _backend.Sent[^1].RequestId));
        await model.RunAsync(UserAction.Repair);
        Assert.Equal(ControlMessage.Repair, _backend.Sent[^1].Type);
        Assert.Equal("gpg-agent was restarted.", model.Message);
        await model.RunAsync(UserAction.ShowLog);
        Assert.Equal(1, model.Page);
        await model.RunAsync(UserAction.StartBridge);
        Assert.Contains("start", _backend.Calls);
    });

    [Fact]
    public void Activity_is_newest_first_and_grows_while_open() => Sta(() =>
    {
        var model = Model();
        model.Page = 1;
        model.Receive(new(ControlMessage.State) { Bridge = Ready });
        model.Receive(new(ControlMessage.History) { Entries = Sample[..3] });
        var w = Open(model, Theme.Light);
        model.Receive(new(ControlMessage.Entry) { Entries = Sample[3..] });
        Settle(w);
        var items = All<ListBoxItem>(w);
        Assert.Equal(4, items.Count);
        Assert.Contains("Signed in to github.com. Git, started by VS Code", UIElementAutomationPeer.CreatePeerForElement(items[0]).GetName());
        Picture(w, "activity-light");
        w.ApplyTheme(Theme.Dark);
        Settle(w);
        Picture(w, "activity-dark");
        model.Receive(new(ControlMessage.History) { Entries = [] });
        Assert.True(model.NoEntries);
        w.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public void Long_activity_scrolls() => Sta(() =>
    {
        var model = Model();
        model.Page = 1;
        model.Receive(new(ControlMessage.State) { Bridge = Ready });
        model.Receive(new(ControlMessage.History) { Entries = [.. Enumerable.Range(0, 12).SelectMany(i => Sample.Select(e => e with { Time = e.Time.AddHours(5 * (i - 11)) }))] });
        foreach (var (name, theme) in new[] { ("light", Theme.Light), ("dark", Theme.Dark) })
        {
            var w = Open(model, theme);
            Picture(w, "activity-long-" + name);
            var list = All<ListBox>(w).Single();
            Rect Place(FrameworkElement e) => e.TransformToAncestor(w).TransformBounds(new(e.RenderSize));
            var bar = Place(All<System.Windows.Controls.Primitives.ScrollBar>(list).Single(b => b.Orientation == Orientation.Vertical && b.IsVisible));
            Assert.All(All<ListBoxItem>(list), i => Assert.True(Place(i).Right <= bar.Left, $"a row ends at {Place(i).Right}, the scroll bar begins at {bar.Left}"));
            w.Close();
        }
        return Task.CompletedTask;
    });

    [Fact]
    public void Every_switch_takes_effect_at_once() => Sta(async () =>
    {
        var model = Model();
        foreach (var s in model.Switches) { s.On = !s.On; await s.Applied; }
        Assert.Equal(["autostart False", "pin window True", "Debian True", "Ubuntu-22.04 True"], _backend.Calls);
        var saved = Settings.Load(_instance);
        Assert.False(saved.StartWithWindows);
        Assert.False(saved.Notifications);
        Assert.False(saved.LookForUpdates);
        Assert.False(model.Notifications);
        Assert.True(saved.UsePinWindow);
        Assert.Equal(["Debian", "Ubuntu-22.04"], saved.WslSystems);
        Assert.Equal(["YubiKey", "GPG agent", "Windows SSH", "Debian", "Ubuntu-22.04"], model.View.Rows.Select(r => r.Name));
        Assert.Equal(6, _backend.Sent.Count(m => m.Type == ControlMessage.ReloadSettings));
    });

    [Fact]
    public void Switch_goes_back_when_the_change_failed() => Sta(async () =>
    {
        _backend.Wsl = new(false, "It did not work.", []);
        var debian = Model().Switches.Single(s => s.Title == "Debian");
        debian.On = true;
        await debian.Applied;
        Assert.False(debian.On);
        Assert.Equal("It did not work.", debian.Detail);
        Assert.Empty(Settings.Load(_instance).WslSystems);

        _backend.AutostartProblem = "No task.";
        var start = Model().Switches[0];
        start.On = false;
        await start.Applied;
        Assert.True(start.On);
        Assert.True(Settings.Load(_instance).StartWithWindows);

        _backend.PinProblem = "It does not work on this PC.";
        var pin = Model().Switches.Single(s => s.Title == "Use Blimko for the PIN window");
        Assert.False(pin.On); // off until the user wants it
        pin.On = true;
        await pin.Applied;
        Assert.False(pin.On);
        Assert.Equal("It does not work on this PC.", pin.Detail);
        Assert.False(Settings.Load(_instance).UsePinWindow);
    });

    [Fact]
    public void Failed_action_is_shown_and_does_not_end_the_app() => Sta(() =>
    {
        _backend.Fails = new InvalidOperationException("No program for this file.");
        var model = Model();
        model.OpenLog.Execute(null);
        Assert.Contains("No program for this file.", model.Message);
        return Task.CompletedTask;
    });

    [Fact]
    public void Switch_can_be_used_again_after_an_error() => Sta(async () =>
    {
        _backend.Fails = new IOException("The disk is full.");
        var debian = Model().Switches.Single(s => s.Title == "Debian");
        debian.On = true;
        await debian.Applied;
        Assert.Equal((false, true, "The disk is full."), (debian.On, debian.Idle, debian.Detail));
    });

    [Fact]
    public void New_wsl_systems_appear_when_the_settings_are_opened() => Sta(() =>
    {
        _backend.Installed = ["Debian"];
        var model = Model();
        var debian = model.Switches.Single(s => s.Wsl);
        _backend.Installed = ["Debian", "Fedora"];
        model.Page = 2;
        Assert.Equal(["Debian", "Fedora"], model.WslSwitches.Select(s => s.Title));
        Assert.Same(debian, model.WslSwitches.First()); // it may be busy right now
        _backend.Installed = [];
        model.RefreshSystems();
        Assert.False(model.HasWsl);
        return Task.CompletedTask;
    });

    [Fact]
    public void Status_says_when_ssh_uses_another_agent() => Sta(() =>
    {
        var model = Model();
        model.Receive(new(ControlMessage.State) { Bridge = Ready });
        Assert.Equal("All good!", model.View.Title);
        _backend.OtherAgent = true;
        model.RefreshSystems();
        Assert.NotEqual("All good!", model.View.Title);
        return Task.CompletedTask;
    });

    [Fact]
    public void Other_setup_in_wsl_is_named() => Sta(async () =>
    {
        _backend.Wsl = new(true, "Open a new shell to use it.", ["~/.bashrc line 117: export SSH_AUTH_SOCK=..."]);
        var model = Model();
        model.Page = 2;
        var debian = model.Switches.Single(s => s.Title == "Debian");
        debian.On = true;
        await debian.Applied;
        Assert.Equal("Open a new shell. SSH_AUTH_SOCK is also set in ~/.bashrc line 117.", debian.Detail);
        Assert.All(Model().Switches.Where(s => s != debian), s => Assert.Equal(s.Title == Switch.LookForUpdates ? "Once a day, GitHub sees your IP address" : "", s.Detail));
        foreach (var (name, theme) in new[] { ("light", Theme.Light), ("dark", Theme.Dark) })
        {
            var w = Open(model, theme);
            Picture(w, "settings-" + name);
            w.Close();
        }
    });

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void Wsl_systems_stand_below_their_own_heading(int page) => Sta(async () =>
    {
        var model = Model();
        model.Page = page;
        model.Receive(new(ControlMessage.State) { Bridge = Ready });
        List<string> Texts()
        {
            var w = Open(model, Theme.Dark);
            var texts = All<TextBlock>(w).Where(t => t.IsVisible).Select(t => t.Text).ToList();
            if (page == 0) Picture(w, "ready-wsl-dark");
            w.Close();
            return texts;
        }
        if (page == 0) Assert.DoesNotContain("Linux systems (WSL)", Texts()); // none is switched on
        foreach (var s in model.Switches.Where(s => s.Wsl)) { s.On = true; await s.Applied; }
        var all = Texts();
        var heading = all.IndexOf("Linux systems (WSL)");
        Assert.True(heading > all.IndexOf(page == 0 ? "Windows SSH" : "Notify me about problems"));
        Assert.True(all.IndexOf("Debian") > heading && all.IndexOf("Ubuntu-22.04") > heading);
    });

    [Fact]
    public void Activity_has_a_heading_for_every_day_that_stays_right_after_midnight() => Sta(() =>
    {
        var clock = new Clock { Now = Now };
        var model = new MainViewModel(_instance, _backend, _updates, clock) { Page = 1 };
        model.Receive(new(ControlMessage.History) { Entries = [Sample[0] with { Time = Now.AddDays(-1) }, .. Sample] });
        string[] Headings()
        {
            var w = Open(model, Theme.Light);
            var texts = All<GroupItem>(w).Select(g => All<TextBlock>(g)[0].Text).ToArray();
            w.Close();
            return texts;
        }
        Assert.Equal(["Today", "Yesterday"], Headings());
        clock.Now = Now.AddDays(1);
        model.Page = 0;
        model.Page = 1;
        Assert.Equal(["Yesterday", "Wednesday, 23 December"], Headings());
        return Task.CompletedTask;
    });

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void Diagnosis_is_copied() => Sta(async () =>
    {
        var model = Model();
        model.CopyDiagnosis.Execute(null);
        for (var i = 0; i < 50 && _backend.Copied == ""; i++) await Task.Delay(20);
        Assert.Equal("diagnosis", _backend.Copied);
    });

    [Fact]
    public void Everything_can_be_reached_with_the_keyboard_and_has_a_name() => Sta(() =>
    {
        for (var page = 0; page < 3; page++)
        {
            var model = Model();
            model.Page = page;
            model.Receive(new(ControlMessage.State) { Bridge = Situations["stuck"] });
            model.Receive(new(ControlMessage.History) { Entries = Sample });
            var w = Open(model, Theme.Light);

            // The controls a user can operate, and those the Tab key visits (a list counts once).
            var wanted = All<Control>(w).Where(c => c is Button or CheckBox or ListBox && c.IsVisible && c.TemplatedParent is not System.Windows.Controls.Primitives.ScrollBar).ToList();
            Assert.NotEmpty(wanted);
            var visited = new HashSet<DependencyObject>();
            var at = (UIElement)All<TabItem>(w)[page];
            FocusManager.SetFocusedElement(w, at);
            for (var i = 0; i < 40; i++)
            {
                if (FocusManager.GetFocusedElement(w) is not UIElement now || !now.MoveFocus(new(FocusNavigationDirection.Next))) break;
                for (DependencyObject? d = FocusManager.GetFocusedElement(w) as DependencyObject; d is not null; d = VisualTreeHelper.GetParent(d)) visited.Add(d);
            }
            Assert.All(wanted, c => Assert.True(visited.Contains(c), $"Page {page}: {c} is not reached"));

            foreach (var c in wanted.Concat(All<TabItem>(w)))
                Assert.False(string.IsNullOrWhiteSpace(UIElementAutomationPeer.CreatePeerForElement(c)?.GetName()), $"{c} has no name");
            w.Close();
        }
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(0, "All good!")]
    [InlineData(1, "Copy diagnosis")]
    [InlineData(2, "Start with Windows")]
    public void Screen_reader_finds_the_content_of_every_page(int page, string text) => Sta(() =>
    {
        var model = Model();
        model.Page = page;
        model.Receive(new(ControlMessage.State) { Bridge = Ready });
        model.Receive(new(ControlMessage.History) { Entries = Sample });
        var w = Open(model, Theme.Light);
        var names = new List<string>();
        void Walk(AutomationPeer p)
        {
            names.Add(p.GetName());
            foreach (var c in p.GetChildren() ?? []) Walk(c);
        }
        Walk(UIElementAutomationPeer.CreatePeerForElement(w));
        w.Close();
        Assert.Contains(text, names);
        Assert.DoesNotContain(names, n => n.Contains(" { ") || n.StartsWith("Blimko.") || n.StartsWith("System.")); // no raw objects
        return Task.CompletedTask;
    });

    /// <summary>WCAG AA: 4.5 to 1 for text, on the backgrounds it is used on.</summary>
    [Fact]
    public void Text_has_enough_contrast_in_both_themes()
    {
        foreach (var t in new[] { Theme.Light, Theme.Dark })
            foreach (var (text, on) in new[] { ("Ink", "Win"), ("Mute", "Win"), ("Go", "Win"), ("Bad", "Win"), ("Ink", "Soft"), ("GoInk", "Go") })
            {
                double a = Light(t.Brushes[text]), b = Light(t.Brushes[on]);
                Assert.True((Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05) >= 4.5, $"{t.Mode}: {text} on {on}");
            }
        static double Light(Brush brush)
        {
            var c = ((SolidColorBrush)brush).Color;
            return 0.2126 * c.ScR + 0.7152 * c.ScG + 0.0722 * c.ScB;
        }
    }

    [Fact]
    public void Tray_menu_has_every_entry_and_every_mood_an_icon() => Sta(() =>
    {
        using var tray = new TrayIcon();
        Assert.Equal(["Open Blimko", "Activity", "Restart GPG agent", "Settings", "Quit until next sign-in"],
            tray.Menu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().Skip(1).Select(i => i.Text));
        var opened = 0;
        tray.Open += () => opened++;
        tray.Menu.Items[2].PerformClick();
        Assert.Equal(1, opened);
        Assert.Equal(5, Enum.GetValues<Mood>().Select(TrayIcon.FileName).Distinct().Count());
        return Task.CompletedTask;
    });
}
