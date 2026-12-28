using Blimko.Activity;
using Blimko.Checks;
using Blimko.Link;
using Blimko.Repair;
using Blimko.Ssh;
using Blimko;

public class StatusViewTests
{
    private static readonly BridgeState Ready = new() { KeyPresent = true };
    private static readonly WaitingRequest Waiting = new(1, true, "Git", null, "git", "github.com");
    private static StatusView View(BridgeState? s, params string[] wsl) => StatusView.From(s, wsl);

    [Fact]
    public void Order_of_states()
    {
        var all = Ready with { Waiting = Waiting, Agent = AgentState.NotAnswering, KeyPresent = false };
        Assert.Equal(Mood.Waiting, View(all).Mood);
        Assert.Equal(Mood.Asleep, View(all with { Waiting = null }).Mood);
        Assert.Equal(Mood.Missing, View(all with { Waiting = null, Agent = AgentState.Running }).Mood);
        Assert.Equal(Mood.Ready, View(Ready).Mood);
        Assert.Equal(Mood.Asleep, View(null).Mood);
    }

    [Fact]
    public void Tooltip_says_the_same_in_words()
    {
        Assert.Contains("YubiKey not found", View(new()).Tooltip);
        Assert.Contains("enter your PIN", View(Ready with { Waiting = Waiting }).Tooltip);
        Assert.Contains("does not answer", View(Ready with { Agent = AgentState.NotAnswering }).Tooltip);
        Assert.Contains("ready", View(Ready).Tooltip);
        Assert.Contains("not running", View(null).Tooltip);
    }

    [Fact]
    public void Stuck_agent_offers_to_fix_it() =>
        Assert.Contains(View(Ready with { Agent = AgentState.NotAnswering }).Buttons, b => b is { Label: "Fix it", Action: UserAction.Repair });

    [Fact]
    public void Missing_scdaemon_comes_before_the_missing_key()
    {
        var v = View(new BridgeState { Problem = Repairer.NoCardProgram });
        Assert.Equal(("scdaemon is missing", Doctor.GetCardProgram), (v.Title, v.Text));
        Assert.Empty(v.Buttons); // a repair does not help
        Assert.True(View(Ready with { Problem = Repairer.NoCardProgram }).Rows[0].Bad);
    }

    [Fact]
    public void Cancelling_is_only_offered_while_the_pin_window_is_open()
    {
        Assert.Contains(View(Ready with { Waiting = Waiting }).Buttons, b => b.Action == UserAction.CancelRequest);
        Assert.Empty(View(Ready with { Waiting = Waiting with { Pin = false } }).Buttons);
    }

    [Fact]
    public void Rows_name_every_part_and_the_wsl_systems()
    {
        var rows = View(new() { Agent = AgentState.NotRunning }, "Debian").Rows;
        Assert.Equal(["YubiKey", "GPG agent", Here.Name + " SSH", "Debian"], rows.Select(r => r.Name));
        Assert.Equal([true, true, false, false], rows.Select(r => r.Bad));
        Assert.Equal([false, false, false, true], rows.Select(r => r.Wsl));
        Assert.Equal("Debian (WSL)", rows[3].FullName);
    }

    private static EntryView Line(ActivityEntry e) => EntryView.From(e, e.Time);
    private static readonly ActivityEntry Login = new(EntryKind.Login, DateTimeOffset.UnixEpoch) { Program = "Git", StartedBy = "VS Code", User = "git", Server = "github.com" };

    [Fact]
    public void Entry_says_first_what_happened_and_then_who_did_it()
    {
        Assert.Equal("Signed in to github.com", Line(Login).Title);
        Assert.Equal("Git, started by VS Code · " + Here.Name, Line(Login).Detail); // the user git is the same for every Git server
        Assert.Equal("ssh · Debian (WSL) · as user deploy", Line(Login with { Program = "ssh", StartedBy = null, System = "Debian", User = "deploy" }).Detail);
        Assert.Equal("Signed a file", Line(Login with { Kind = EntryKind.FileSignature }).Title);
        Assert.Equal("gpg-agent was restarted", Line(new(EntryKind.Repair, DateTimeOffset.UnixEpoch) { Detail = "gpg-agent was restarted" }).Detail);
    }

    [Fact]
    public void Failed_entry_begins_with_the_reason()
    {
        var e = Line(Login with { Result = EntryResult.Failed, Detail = "Blimko did not find the YubiKey" });
        Assert.Equal("Could not sign in to github.com", e.Title);
        Assert.StartsWith("Blimko did not find the YubiKey · Git", e.Detail);
        Assert.True(e.Bad);
    }

    [Fact]
    public void Unknown_parts_are_said()
    {
        Assert.Equal("Signed in", Line(Login with { Server = null }).Title);
        Assert.Contains("server unknown", Line(Login with { Server = null }).Detail);
        Assert.StartsWith("Unknown program", Line(Login with { Program = null }).Detail);
        Assert.Contains("SHA256:abc", Line(Login with { Server = "SHA256:abc" }).Detail);
    }

    [Fact]
    public void Waiting_text_says_that_a_system_is_wsl() =>
        Assert.StartsWith("ssh in Debian (WSL) wants to", View(Ready with { Waiting = Waiting with { Program = "ssh", System = "Debian" } }).Text);

    [Fact]
    public void Entry_has_the_icon_of_the_wsl_system_or_the_program_or_a_face()
    {
        Assert.Equal(@"C:\x\Code.exe", Line(Login with { ProgramFile = @"C:\x\Code.exe" }).Icon.File);
        Assert.Equal("Debian", Line(Login with { System = "Debian" }).Icon.System);
        Assert.Equal("missing", Line(new(EntryKind.KeyRemoved, DateTimeOffset.UnixEpoch)).Icon.Face);
        Assert.Equal("Debian", View(Ready, "Debian").Rows[^1].Icon.System);
    }

    [Fact]
    public void Restart_is_in_the_window_where_the_tray_may_be_missing()
    {
        StatusView[] views = [StatusView.From(Ready, []), StatusView.From(Ready, [], otherAgent: true), StatusView.From(Ready, [], otherAgent: true, keepOtherAgent: true), StatusView.From(Ready, [], update: new(9, 9, 9))];
        Assert.All(views, v => Assert.Equal(!OperatingSystem.IsWindows(), v.Buttons.Any(b => b is { Label: "Restart GPG agent", Action: UserAction.Repair })));
    }

    [Fact]
    public void Ssh_that_uses_another_agent_is_not_all_good()
    {
        var v = StatusView.From(Ready, ["Debian"], otherAgent: true);
        Assert.NotEqual("All good!", v.Title);
        Assert.Equal(("Not connected", true), v.Rows.Where(r => r.Name == Here.Name + " SSH").Select(r => (r.Value, r.Bad)).Single());
        Assert.False(v.SshWorks);
        Assert.Equal("Switched on", v.Rows[^1].Value); // the helper itself is only checked by doctor
    }

    [Fact]
    public void Ssh_works_only_without_any_problem()
    {
        Assert.True(View(Ready).SshWorks);
        Assert.False(View(Ready with { Problem = Repairer.KeyNotFound }).SshWorks);
        Assert.False(View(Ready with { Agent = AgentState.NotRunning }).SshWorks);
        Assert.False(View(new()).SshWorks);
        Assert.False(View(null).SshWorks);
    }

    /// <summary>The window is for looking at, not for reading.</summary>
    [Fact]
    public void Texts_are_short()
    {
        BridgeState?[] states = [Ready, new(), null, Ready with { Problem = "x" }, Ready with { Problem = Repairer.NoCardProgram }, Ready with { Agent = AgentState.NotAnswering, Problem = "x" }, Ready with { Agent = AgentState.NotRunning }, Ready with { Repairing = "x" }];
        foreach (var v in states.SelectMany(s => new[] { View(s), StatusView.From(s, [], otherAgent: true) }).Append(StatusView.From(null, [], incompatible: true)))
        {
            Assert.InRange(v.Text.Length, 0, 45);
            Assert.All(v.Rows, r => Assert.InRange(r.Detail.Length, 0, 45));
        }
        Assert.All(View(Ready).Rows, r => Assert.Equal("", r.Detail));
    }

    [Fact]
    public void Days_have_names()
    {
        var now = new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
        string Day(int ago) => EntryView.From(Login with { Time = now.AddDays(-ago) }, now).Day;
        Assert.Equal(["Today", "Yesterday", "Tuesday, 22 December", "Wednesday, 24 December 2025"], new[] { 0, 1, 2, 365 }.Select(Day));
    }
}

public class NotifierTests
{
    private readonly List<string> _shown = [];
    private static readonly BridgeState Fine = new() { KeyPresent = true }, Missing = new() { Problem = "x" };

    [Fact]
    public void One_notification_per_incident()
    {
        var n = new Notifier((title, _) => _shown.Add(title));
        n.Update(new(), true); // unplugged, but nobody needed it
        Assert.Empty(_shown);
        n.Update(Missing, true);
        n.Update(Missing with { Repairing = "again" }, true);
        n.Update(null, true);
        n.Update(Missing, true);
        Assert.Single(_shown);
        n.Update(Fine, true);
        n.Update(Missing, true);
        Assert.Equal(2, _shown.Count);
    }

    [Fact]
    public void Switched_off_means_none()
    {
        new Notifier((title, _) => _shown.Add(title)).Update(Missing, false);
        Assert.Empty(_shown);
    }
}
