using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Blimko;
using Blimko.Activity;
using Blimko.Checks;
using Blimko.Desktop;
using Blimko.Link;
using Blimko.Repair;
using Blimko.Ssh;
using Blimko.Updates;
using Blimko.Wsl;

internal sealed class FakeBackend : IBackend
{
    public List<ControlMessage> Sent = [];
    public List<string> Calls = [];
    public string Copied = "";
    public WslResult Wsl = new(true, "Open a new shell to use Blimko.", []);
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
    public Task CopyAsync(string text) { Copied = text; return Task.CompletedTask; }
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

    private readonly Instance _instance = Instance.Named("app-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly FakeBackend _backend = new();
    private readonly FakeUpdates _updates = new();
    public void Dispose()
    {
        // A page may still save its settings in the background and bring the folders back after a delete.
        for (var tries = 1; tries <= 20; tries++)
        {
            try
            {
                if (Directory.Exists(_instance.DataFolder)) Directory.Delete(_instance.DataFolder, true);
                if (Directory.Exists(_instance.ProgramFolder)) Directory.Delete(_instance.ProgramFolder, true);
            }
            catch (IOException) { }
            Thread.Sleep(50);
            if (!Directory.Exists(_instance.DataFolder) && !Directory.Exists(_instance.ProgramFolder)) return;
        }
    }

    private MainModel Model() => new(_instance, _backend, _updates);

    private static ActivityEntry[] Sample =>
    [
        new(EntryKind.Started, Now.AddHours(-3)) { Detail = "Version 0.1.0" },
        new(EntryKind.Repair, Now.AddHours(-2)) { Detail = "gpg-agent was restarted" },
        new(EntryKind.Login, Now.AddHours(-1)) { Program = "ssh", System = "Debian", User = "deploy", Result = EntryResult.Failed, Detail = "Blimko did not find the YubiKey" },
        new(EntryKind.Login, Now) { Program = "Git", StartedBy = "VS Code", User = "git", Server = "github.com", ProgramFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe") },
    ];

    [Theory]
    [InlineData("ready", "All good!", null)]
    [InlineData("touch", "Your YubiKey needs you", "Cancel request")]
    [InlineData("missing", "Where is my hat?", "Check again")]
    [InlineData("stuck", "gpg-agent fell asleep", "Fix it")]
    [InlineData("repairing", "One moment…", null)]
    [InlineData("bridge-gone", "Blimko is asleep", "Wake it up")]
    public void Status_page_shows_the_situation(string situation, string title, string? button) => Screen.Run(() =>
    {
        if (situation == "ready" && !OperatingSystem.IsWindows()) button = "Restart GPG agent";
        foreach (var (name, theme) in new[] { ("light", Palette.Light), ("dark", Palette.Dark) })
        {
            var model = Model();
            if (Situations[situation] is { } state) model.Receive(new(ControlMessage.State) { Bridge = state });
            var w = Screen.Open(model, theme);
            Assert.Contains(Screen.All<TextBlock>(w), t => t.Text == title);
            Assert.Equal(button, Screen.All<Button>(w).Where(b => b.IsEffectivelyVisible).Select(b => b.Content as string).FirstOrDefault(c => c is not null));
            Assert.Equal(3, Screen.All<TextBlock>(w).Count(t => t.Text is "YubiKey" or "GPG agent" || t.Text == Here.Name + " SSH"));
            Screen.Picture(w, $"{situation}-{name}");
            w.Close();
        }
    });

    [Fact]
    public void Buttons_do_what_they_say() => Screen.Run(async () =>
    {
        var model = Model();
        model.Receive(new(ControlMessage.State) { Bridge = Situations["touch"] });
        await model.Status.RunAsync(UserAction.CancelRequest);
        Assert.Equal((ControlMessage.Cancel, 1L), (_backend.Sent[^1].Type, _backend.Sent[^1].RequestId));
        await model.Status.RunAsync(UserAction.Repair);
        Assert.Equal(ControlMessage.Repair, _backend.Sent[^1].Type);
        Assert.Equal("gpg-agent was restarted.", model.Status.Message);
        await model.Status.RunAsync(UserAction.ShowLog);
        Assert.Equal(1, model.Page);
        await model.Status.RunAsync(UserAction.StartBridge);
        Assert.Contains("start", _backend.Calls);
    });

    [Fact]
    public void Activity_is_newest_first_and_grows_while_open() => Screen.Run(() =>
    {
        var model = Model();
        model.Page = 1;
        model.Receive(new(ControlMessage.State) { Bridge = Ready });
        model.Receive(new(ControlMessage.History) { Entries = Sample[..3] });
        var w = Screen.Open(model, Palette.Light);
        model.Receive(new(ControlMessage.Entry) { Entries = Sample[3..] });
        Screen.Settle(w);
        var items = Screen.All<ListBoxItem>(w).Where(i => i.Content is EntryView).OrderBy(i => i.Bounds.Top).ToList();
        Assert.Equal(4, items.Count);
        Assert.Contains("Signed in to github.com. Git, started by VS Code", ControlAutomationPeer.CreatePeerForElement(items[0]).GetName());
        Screen.Picture(w, "activity-light");
        w.Use(Palette.Dark);
        Screen.Settle(w);
        Screen.Picture(w, "activity-dark");
        model.Receive(new(ControlMessage.History) { Entries = [] });
        Assert.True(model.Activity.NoEntries);
        w.Close();
    });

    [Fact]
    public void Long_activity_scrolls() => Screen.Run(() =>
    {
        var model = Model();
        model.Page = 1;
        model.Receive(new(ControlMessage.State) { Bridge = Ready });
        model.Receive(new(ControlMessage.History) { Entries = [.. Enumerable.Range(0, 12).SelectMany(i => Sample.Select(e => e with { Time = e.Time.AddHours(5 * (i - 11)) }))] });
        foreach (var (name, theme) in new[] { ("light", Palette.Light), ("dark", Palette.Dark) })
        {
            var w = Screen.Open(model, theme);
            Screen.Picture(w, "activity-long-" + name);
            var list = Screen.All<ListBox>(w).Single();
            Rect Place(Control e) => new Rect(e.Bounds.Size).TransformToAABB(e.TransformToVisual(w)!.Value);
            var bar = Place(Screen.All<ScrollBar>(list).Single(b => b.Orientation == Orientation.Vertical && b.IsEffectivelyVisible));
            Assert.All(Screen.All<ListBoxItem>(list), i => Assert.True(Place(i).Right <= bar.Left, $"a row ends at {Place(i).Right}, the scroll bar begins at {bar.Left}"));
            w.Close();
        }
    });

    [Fact]
    public void Every_switch_takes_effect_at_once() => Screen.Run(async () =>
    {
        var model = Model();
        foreach (var s in model.Settings.Switches) { s.On = !s.On; await s.Applied; }
        Assert.Equal(["autostart False", "pin window True", "Debian True", "Ubuntu-22.04 True"], _backend.Calls);
        var saved = Settings.Load(_instance);
        Assert.False(saved.StartWithWindows);
        Assert.False(saved.Notifications);
        Assert.False(saved.LookForUpdates);
        Assert.False(model.Settings.Current.Notifications);
        Assert.True(saved.UsePinWindow);
        Assert.Equal(["Debian", "Ubuntu-22.04"], saved.WslSystems);
        Assert.Equal(["YubiKey", "GPG agent", Here.Name + " SSH", "Debian", "Ubuntu-22.04"], model.Status.View.Rows.Select(r => r.Name));
        Assert.Equal(6, _backend.Sent.Count(m => m.Type == ControlMessage.ReloadSettings));
    });

    [Fact]
    public void Switch_goes_back_when_the_change_failed() => Screen.Run(async () =>
    {
        _backend.Wsl = new(false, "It did not work.", []);
        var debian = Model().Settings.Switches.Single(s => s.Title == "Debian");
        debian.On = true;
        await debian.Applied;
        Assert.False(debian.On);
        Assert.Equal("It did not work.", debian.Detail);
        Assert.Empty(Settings.Load(_instance).WslSystems);

        _backend.AutostartProblem = "No task.";
        var start = Model().Settings.Switches[0];
        start.On = false;
        await start.Applied;
        Assert.True(start.On);
        Assert.True(Settings.Load(_instance).StartWithWindows);

        _backend.PinProblem = "It does not work on this PC.";
        var pin = Model().Settings.Switches.Single(s => s.Title == "Use Blimko for the PIN window");
        Assert.False(pin.On); // off until the user wants it
        pin.On = true;
        await pin.Applied;
        Assert.False(pin.On);
        Assert.Equal("It does not work on this PC.", pin.Detail);
        Assert.False(Settings.Load(_instance).UsePinWindow);
    });

    [Fact]
    public void Failed_action_is_shown_and_does_not_end_the_app() => Screen.Run(() =>
    {
        _backend.Fails = new InvalidOperationException("No program for this file.");
        var model = Model();
        model.Activity.OpenLog.Execute(null);
        Assert.Contains("No program for this file.", model.Activity.Message);
    });

    [Fact]
    public void Switch_can_be_used_again_after_an_error() => Screen.Run(async () =>
    {
        _backend.Fails = new IOException("The disk is full.");
        var debian = Model().Settings.Switches.Single(s => s.Title == "Debian");
        debian.On = true;
        await debian.Applied;
        Assert.Equal((false, true, "The disk is full."), (debian.On, debian.Idle, debian.Detail));
    });

    [Fact]
    public void New_wsl_systems_appear_when_the_settings_are_opened() => Screen.Run(() =>
    {
        _backend.Installed = ["Debian"];
        var model = Model();
        var debian = model.Settings.Switches.Single(s => s.Wsl);
        _backend.Installed = ["Debian", "Fedora"];
        model.Page = 2;
        Assert.Equal(["Debian", "Fedora"], model.Settings.WslSwitches.Select(s => s.Title));
        Assert.Same(debian, model.Settings.WslSwitches.First()); // it may be busy right now
        _backend.Installed = [];
        model.Refresh();
        Assert.False(model.Settings.HasWsl);
    });

    [Fact]
    public void Status_says_when_ssh_uses_another_agent() => Screen.Run(() =>
    {
        var model = Model();
        model.Receive(new(ControlMessage.State) { Bridge = Ready });
        Assert.Equal("All good!", model.Status.View.Title);
        _backend.OtherAgent = true;
        model.Refresh();
        Assert.NotEqual("All good!", model.Status.View.Title);
    });

    [Fact]
    public void Other_setup_in_wsl_is_named() => Screen.Run(async () =>
    {
        _backend.Wsl = new(true, "Open a new shell to use Blimko.", ["~/.bashrc line 117: export SSH_AUTH_SOCK=..."]);
        var model = Model();
        model.Page = 2;
        var debian = model.Settings.Switches.Single(s => s.Title == "Debian");
        debian.On = true;
        await debian.Applied;
        Assert.Equal("Open a new shell. SSH_AUTH_SOCK is also set in ~/.bashrc line 117.", debian.Detail);
        Assert.All(Model().Settings.Switches.Where(s => s != debian), s => Assert.Equal(s.Title == Switch.LookForUpdates ? "Once a day, GitHub sees your IP address" : "", s.Detail));
        foreach (var (name, theme) in new[] { ("light", Palette.Light), ("dark", Palette.Dark) })
        {
            var w = Screen.Open(model, theme);
            Screen.Picture(w, "settings-" + name);
            w.Close();
        }
    });

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void Wsl_systems_stand_below_their_own_heading(int page) => Screen.Run(async () =>
    {
        var model = Model();
        model.Page = page;
        model.Receive(new(ControlMessage.State) { Bridge = Ready });
        List<string> Texts()
        {
            var w = Screen.Open(model, Palette.Dark);
            var texts = Screen.All<TextBlock>(w).Where(t => t.IsEffectivelyVisible).Select(t => t.Text!).ToList();
            if (page == 0) Screen.Picture(w, "ready-wsl-dark");
            w.Close();
            return texts;
        }
        if (page == 0) Assert.DoesNotContain("Linux systems (WSL)", Texts()); // none is switched on
        foreach (var s in model.Settings.Switches.Where(s => s.Wsl)) { s.On = true; await s.Applied; }
        var all = Texts();
        var heading = all.IndexOf("Linux systems (WSL)");
        Assert.True(heading > all.IndexOf(page == 0 ? Here.Name + " SSH" : "Notify me about problems"));
        Assert.True(all.IndexOf("Debian") > heading && all.IndexOf("Ubuntu-22.04") > heading);
    });

    [Fact]
    public void Activity_has_a_heading_for_every_day_that_stays_right_after_midnight() => Screen.Run(() =>
    {
        var clock = new Clock { Now = Now };
        var model = new MainModel(_instance, _backend, _updates, clock) { Page = 1 };
        model.Receive(new(ControlMessage.History) { Entries = [Sample[0] with { Time = Now.AddDays(-1) }, .. Sample] });
        string[] Headings()
        {
            var w = Screen.Open(model, Palette.Light);
            var texts = Screen.All<ListBoxItem>(w).OrderBy(i => i.Bounds.Top).Select(i => i.Content).OfType<DayHeading>().Select(d => d.Name).ToArray();
            w.Close();
            return texts;
        }
        Assert.Equal(["Today", "Yesterday"], Headings());
        clock.Now = Now.AddDays(1);
        model.Page = 0;
        model.Page = 1;
        Assert.Equal(["Yesterday", "Wednesday, 23 December"], Headings());
    });

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void Diagnosis_is_copied() => Screen.Run(async () =>
    {
        var model = Model();
        model.Activity.CopyDiagnosis.Execute(null);
        for (var i = 0; i < 50 && _backend.Copied == ""; i++) await Task.Delay(20);
        Assert.Equal("diagnosis", _backend.Copied);
    });

    [Fact]
    public void Everything_can_be_reached_with_the_keyboard_and_has_a_name() => Screen.Run(() =>
    {
        for (var page = 0; page < 3; page++)
        {
            var model = Model();
            model.Page = page;
            model.Receive(new(ControlMessage.State) { Bridge = Situations["stuck"] });
            model.Receive(new(ControlMessage.History) { Entries = Sample });
            var w = Screen.Open(model, Palette.Light);

            // The controls a user can operate, and those the Tab key visits (a list counts once).
            var wanted = Screen.All<Control>(w).Where(c => c is Button or CheckBox or ListBox && c.IsEffectivelyVisible && c.TemplatedParent is not (ScrollBar or Track)).ToList();
            Assert.NotEmpty(wanted);
            var visited = new HashSet<Visual>();
            Assert.True(Screen.All<TabItem>(w)[page].Focus(NavigationMethod.Tab));
            for (var i = 0; i < 40; i++)
            {
                w.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
                Screen.Settle(w);
                for (var v = w.FocusManager!.GetFocusedElement() as Visual; v is not null; v = v.GetVisualParent()) visited.Add(v);
            }
            Assert.All(wanted, c => Assert.True(visited.Contains(c), $"Page {page}: {c} is not reached"));

            foreach (var c in wanted.Concat(Screen.All<TabItem>(w)))
                Assert.False(string.IsNullOrWhiteSpace(ControlAutomationPeer.CreatePeerForElement(c).GetName()), $"{c} has no name");
            w.Close();
        }
    });

    [Theory]
    [InlineData(0, "All good!")]
    [InlineData(1, "Copy diagnosis")]
    [InlineData(2, "Notify me about problems")]
    public void Screen_reader_finds_the_content_of_every_page(int page, string text) => Screen.Run(() =>
    {
        var model = Model();
        model.Page = page;
        model.Receive(new(ControlMessage.State) { Bridge = Ready });
        model.Receive(new(ControlMessage.History) { Entries = Sample });
        var w = Screen.Open(model, Palette.Light);
        var names = new List<string>();
        void Walk(AutomationPeer p)
        {
            names.Add(p.GetName());
            foreach (var c in p.GetChildren()) Walk(c);
        }
        Walk(ControlAutomationPeer.CreatePeerForElement(w));
        w.Close();
        Assert.Contains(text, names);
        Assert.DoesNotContain(names, n => n.Contains(" { ") || n.StartsWith("Blimko.") || n.StartsWith("System.")); // no raw objects
    });

    /// <summary>WCAG AA: 4.5 to 1 for text, on the backgrounds it is used on.</summary>
    [Fact]
    public void Text_has_enough_contrast_in_both_themes()
    {
        foreach (var t in new[] { Palette.Light, Palette.Dark })
            foreach (var (text, on) in new[] { ("Ink", "Win"), ("Mute", "Win"), ("Go", "Win"), ("Bad", "Win"), ("Ink", "Soft"), ("GoInk", "Go") })
            {
                double a = Light(t.Brushes[text]), b = Light(t.Brushes[on]);
                Assert.True((Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05) >= 4.5, $"{t.Variant}: {text} on {on}");
            }
        static double Light(ISolidColorBrush brush)
        {
            static double Linear(byte b) => b / 255.0 is var v && v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            return 0.2126 * Linear(brush.Color.R) + 0.7152 * Linear(brush.Color.G) + 0.0722 * Linear(brush.Color.B);
        }
    }

    [UnixFact]
    public void Tray_is_attached_to_the_application_so_the_system_shows_it() => Screen.Run(() =>
    {
        var icons = () => Avalonia.Controls.TrayIcon.GetIcons(Application.Current!)?.Count ?? 0;
        var before = icons();
        var tray = Screen.Tray();
        Assert.Equal(before + 1, icons());
        tray.Dispose();
        Assert.Equal(before, icons());
    });

    [UnixFact]
    public void Tray_keeps_its_menu_because_macos_refuses_a_replacement() => Screen.Run(() =>
    {
        using var tray = Screen.Tray();
        var icon = Avalonia.Controls.TrayIcon.GetIcons(Application.Current!)!.Last();
        var menu = icon.Menu;
        Assert.NotNull(menu);
        tray.Update(new StatusView(Mood.Ready, "Blimko", "", "tip"));
        Assert.Same(menu, icon.Menu);
        var entries = menu!.Items.Count;
        Assert.True(entries > 0);
        tray.Update(new StatusView(Mood.Ready, "Blimko", "", "tip") { Update = new Version(9, 9) });
        Assert.Same(menu, icon.Menu);
        Assert.Equal(entries + 1, menu.Items.Count);
    });

    [Fact]
    public void Tray_menu_has_every_entry_and_every_mood_an_icon() => Screen.Run(() =>
    {
        using var tray = Screen.Tray();
        Assert.Equal(["Open Blimko", "Activity", "Restart GPG agent", "Settings", "Quit until next sign-in"],
            tray.Menu.Where(i => i.Click is not null).Select(i => i.Text));
        var opened = 0;
        tray.Open += () => opened++;
        tray.Menu.Single(i => i.Text == "Open Blimko").Click?.Invoke();
        Assert.Equal(1, opened);
        Assert.Equal(5, Enum.GetValues<Mood>().Select(m => Blimko.Desktop.Tray.FileName(m)).Distinct().Count());
    });

    [Fact]
    public void Every_mood_has_an_icon_for_the_mac_menu_bar()
    {
        foreach (var mood in Enum.GetValues<Mood>())
            Assert.NotNull(typeof(Blimko.Desktop.Tray).Assembly.GetManifestResourceStream(Blimko.Desktop.Tray.FileName(mood, mac: true)));
    }
}
