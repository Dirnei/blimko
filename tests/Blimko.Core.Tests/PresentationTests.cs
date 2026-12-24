using Blimko.Core.Activity;
using Blimko.Core.Agent;
using Blimko.Core.Control;
using Blimko.Core.Presentation;

public class PresentationTests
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
    public void Cancelling_is_only_offered_while_the_pin_window_is_open()
    {
        Assert.Contains(View(Ready with { Waiting = Waiting }).Buttons, b => b.Action == UserAction.CancelRequest);
        Assert.Empty(View(Ready with { Waiting = Waiting with { Pin = false } }).Buttons);
    }

    [Fact]
    public void Rows_name_every_part_and_the_wsl_systems()
    {
        var rows = View(new() { Agent = AgentState.NotRunning }, "Debian").Rows;
        Assert.Equal(["YubiKey", "GPG agent", "Windows SSH", "Debian"], rows.Select(r => r.Name));
        Assert.Equal([true, true, false, false], rows.Select(r => r.Bad));
    }

    private static EntryView Line(ActivityEntry e) => EntryView.From(e, e.Time);
    private static readonly ActivityEntry Login = new(EntryKind.Login, DateTimeOffset.UnixEpoch) { Program = "Git", StartedBy = "VS Code", User = "git", Server = "github.com" };

    [Fact]
    public void Login_names_program_user_and_server()
    {
        Assert.Equal("Git signed in to github.com", Line(Login).Title);
        Assert.Equal("Windows, started by VS Code, as user git", Line(Login).Detail);
    }

    [Fact]
    public void Unknown_parts_are_said()
    {
        Assert.Contains("server unknown", Line(Login with { Server = null }).Detail);
        Assert.StartsWith("An unknown program", Line(Login with { Program = null }).Title);
        Assert.Contains("SHA256:abc", Line(Login with { Server = "SHA256:abc" }).Detail);
        Assert.Equal("ssh in Debian signed in", Line(new(EntryKind.Login, default) { Program = "ssh", System = "Debian", Time = DateTimeOffset.UnixEpoch }).Title);
        Assert.Equal("gpg-agent was restarted", Line(new(EntryKind.Repair, DateTimeOffset.UnixEpoch) { Detail = "gpg-agent was restarted" }).Detail);
        Assert.Equal("Git signed a file", Line(Login with { Kind = EntryKind.FileSignature }).Title);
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
