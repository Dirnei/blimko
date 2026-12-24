using Blimko.Core.Activity;
using Blimko.Core.Agent;
using Blimko.Core.Control;

namespace Blimko.Core.Presentation;

/// <summary>Blimko's face, in the order in which the states win.</summary>
public enum Mood { Waiting, Asleep, Missing, Ready }

public enum UserAction { CancelRequest, Repair, ShowLog, StartBridge }

// ToString of these is what a screen reader says for an item in a list.

public sealed record ActionButton(string Label, UserAction Action, bool Primary = false)
{
    public override string ToString() => Label;
}

public sealed record StatusRow(string Name, string Detail, string Value, bool Bad = false)
{
    public override string ToString() => $"{Name}: {Value}. {Detail}";
}

/// <summary>What the tray icon, the status page and "blimko status" say about a state.</summary>
public sealed record StatusView(Mood Mood, string Title, string Text, string Tooltip)
{
    public ActionButton[] Buttons { get; init; } = [];
    public StatusRow[] Rows { get; init; } = [];

    /// <param name="s">The bridge's state, or null when it does not run.</param>
    /// <param name="wslSystems">The WSL systems that are switched on.</param>
    public static StatusView From(BridgeState? s, IReadOnlyCollection<string> wslSystems, bool incompatible = false) => Head(s, incompatible) with
    {
        Rows =
        [
            s is null ? new("YubiKey", "", "Unknown", Bad: true)
                : s.KeyPresent ? new("YubiKey", "Plugged in", s.Problem == Repairer.KeyNotFound ? "Not answering" : "Ready", s.Problem == Repairer.KeyNotFound)
                : new("YubiKey", s.KeyLastSeen is { } t ? $"Last seen {t.ToLocalTime():HH:mm}" : "Not seen since Blimko started", "Not found", Bad: true),
            s is null ? new("GPG agent", "GnuPG", "Unknown", Bad: true)
                : new("GPG agent", "GnuPG", s.Agent switch { AgentState.Running => "Running", AgentState.NotRunning => "Not running", _ => "Not answering" }, s.Agent != AgentState.Running),
            new("Windows SSH", "Used by ssh, Git and VS Code", s is null ? "Not connected" : "Connected", s is null),
            .. wslSystems.Select(w => new StatusRow(w, "WSL", s is null ? "Not connected" : "Connected", s is null)),
        ],
    };

    private static StatusView Head(BridgeState? s, bool incompatible)
    {
        if (incompatible)
            return new(Mood.Asleep, "We do not understand each other", "The app and the bridge have different versions. Install Blimko again.", "Blimko: install it again, the versions do not match");
        if (s is null)
            return new(Mood.Asleep, "Blimko is asleep", "The bridge is not running, so SSH cannot use your YubiKey. It normally comes back within a minute.", "Blimko: the bridge is not running")
                { Buttons = [new("Wake it up", UserAction.StartBridge, Primary: true), new("Show details", UserAction.ShowLog)] };
        if (s.Waiting is { } w)
        {
            var who = w.FileSignature ? $"{Who(w.Program, w.System)} wants to sign a file."
                : w.Server is { } server ? $"{Who(w.Program, w.System)} wants to sign in to {Short(server)}."
                : w.User is { } user ? $"{Who(w.Program, w.System)} wants to sign in as {user}."
                : $"{Who(w.Program, w.System)} wants to use your key.";
            return w.Pin
                ? new(Mood.Waiting, "Your key needs you", who + " Enter your PIN in the window that just opened.", "Blimko: enter your PIN. " + who) { Buttons = [new("Cancel request", UserAction.CancelRequest)] }
                : new(Mood.Waiting, "Your key needs you", who + " Tap your YubiKey if it blinks.", "Blimko: tap your YubiKey if it blinks. " + who);
        }
        if (s.Repairing is not null)
            return new(Mood.Asleep, "One moment…", "Restarting the agent and looking for your key.", "Blimko: repairing the connection to your YubiKey");
        if (s.Agent == AgentState.NotAnswering)
            return new(Mood.Asleep, "gpg-agent fell asleep", s.Problem is null ? "It stopped answering." : "It stopped answering, and the automatic repair did not help.", "Blimko: gpg-agent does not answer")
                { Buttons = [new("Fix it", UserAction.Repair, Primary: true), new("Show details", UserAction.ShowLog)] };
        if (s.Agent == AgentState.NotRunning)
            return new(Mood.Asleep, "gpg-agent is asleep", "It is not running. Blimko starts it with the next login, or right now.", "Blimko: gpg-agent is not running")
                { Buttons = [new("Fix it", UserAction.Repair, Primary: true)] };
        if (!s.KeyPresent)
            return new(Mood.Missing, "Where is my hat?", "The YubiKey is not plugged in. SSH logins will fail until it is back.", "Blimko: YubiKey not found")
                { Buttons = [new("Check again", UserAction.Repair, Primary: true)] };
        if (s.Problem is not null)
            return new(Mood.Missing, "Where is my hat?", "The YubiKey is plugged in but does not answer. Fix it, or unplug it and plug it in again.", "Blimko: YubiKey not found, it does not answer")
                { Buttons = [new("Fix it", UserAction.Repair, Primary: true), new("Show details", UserAction.ShowLog)] };
        return new(Mood.Ready, "All good!", "Your YubiKey is ready for SSH.", "Blimko: your YubiKey is ready");
    }

    internal static string Who(string? program, string? system) =>
        (string.IsNullOrEmpty(program) ? "An unknown program" : program) + (system is null ? "" : " in " + system);

    internal static string Short(string server) => server.StartsWith("SHA256:") ? "a server that is not in known_hosts" : server;
}

/// <summary>One line on the activity page.</summary>
public sealed record EntryView(string Time, string Title, string Detail, bool Bad)
{
    public override string ToString() => $"{Time}, {Title}. {Detail}";

    public static EntryView From(ActivityEntry e, DateTimeOffset now)
    {
        var local = e.Time.ToLocalTime();
        var time = local.Date == now.ToLocalTime().Date ? local.ToString("HH:mm") : local.ToString("d MMM HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        var who = StatusView.Who(e.Program, e.System);
        var title = (e.Kind, e.Result) switch
        {
            (EntryKind.Login, EntryResult.Ok) => who + " signed in" + To(e),
            (EntryKind.Login, EntryResult.Cancelled) => $"You stopped {who} from signing in" + To(e),
            (EntryKind.Login, _) => who + " could not sign in" + To(e),
            (EntryKind.FileSignature, EntryResult.Ok) => who + " signed a file",
            (EntryKind.FileSignature, EntryResult.Cancelled) => $"You stopped {who} from signing a file",
            (EntryKind.FileSignature, _) => who + " could not sign a file",
            (EntryKind.OtherSignature, EntryResult.Ok) => who + " used your key",
            (EntryKind.OtherSignature, EntryResult.Cancelled) => $"You stopped {who} from using your key",
            (EntryKind.OtherSignature, _) => who + " could not use your key",
            (EntryKind.Repair, EntryResult.Ok) => "The connection was repaired",
            (EntryKind.Repair, _) => "The repair did not help",
            (EntryKind.KeyPluggedIn, _) => "YubiKey plugged in",
            (EntryKind.KeyRemoved, _) => "YubiKey removed",
            _ => "Blimko started",
        };
        var detail = e.Detail ?? "";
        if (e.Kind is EntryKind.Login or EntryKind.FileSignature or EntryKind.OtherSignature)
        {
            detail = string.Join(", ", new[]
            {
                e.System is null ? "Windows" : null,
                e.StartedBy is null ? null : "started by " + e.StartedBy,
                e.User is null ? null : "as user " + e.User,
                e.Kind != EntryKind.Login ? null : e.Server is null ? "server unknown" : e.Server.StartsWith("SHA256:") ? "server key " + e.Server : null,
                e.Detail is null ? null : char.ToLowerInvariant(e.Detail[0]) + e.Detail[1..],
            }.Where(x => x is not null));
            if (detail.Length > 0) detail = char.ToUpperInvariant(detail[0]) + detail[1..];
        }
        return new(time, title, detail, e.Result == EntryResult.Failed);
    }

    private static string To(ActivityEntry e) => e.Server is null ? "" : " to " + StatusView.Short(e.Server);
}
