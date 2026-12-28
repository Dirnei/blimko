using Blimko.Activity;
using Blimko.Link;
using Blimko.Repair;
using Blimko.Ssh;

namespace Blimko.Checks;

/// <summary>Blimko's face, in the order in which the states win.</summary>
public enum Mood { Waiting, Asleep, Missing, Curious, Ready }

public enum UserAction { CancelRequest, Repair, ShowLog, StartBridge, ShowUpdate, UseBlimko, KeepOtherAgent }

/// <summary>Drawn when there is no picture.</summary>
public enum Symbol { Key, Lock, Terminal, Power, Bell, Update }

/// <summary>Which picture to show: that of a WSL system, a program file or one of Blimko's faces. The app looks for it.</summary>
public sealed record IconRef(Symbol Symbol)
{
    public string? System { get; init; }
    public string? File { get; init; }
    public string? Face { get; init; }
}

// ToString of these is what a screen reader says for an item in a list.

public sealed record ActionButton(string Label, UserAction Action, bool Primary = false)
{
    public override string ToString() => Label;
}

public sealed record StatusRow(string Name, string Detail, string Value, bool Bad = false)
{
    /// <summary>Whether this is a Linux system in WSL and not a part of Windows.</summary>
    public bool Wsl { get; init; }
    public IconRef Icon => Wsl ? new(Symbol.Terminal) { System = Name } : new(Name switch { "YubiKey" => Symbol.Key, "GPG agent" => Symbol.Lock, _ => Symbol.Terminal });
    public string FullName => Wsl ? Name + " (WSL)" : Name;
    public override string ToString() => $"{FullName}: {Value}. {Detail}".TrimEnd();
}

/// <summary>What the tray icon, the status page and "blimko status" say about a state.</summary>
public sealed record StatusView(Mood Mood, string Title, string Text, string Tooltip)
{
    public ActionButton[] Buttons { get; init; } = [];
    public StatusRow[] Rows { get; init; } = [];
    public IEnumerable<StatusRow> OwnRows => Rows.Where(r => !r.Wsl);
    public IEnumerable<StatusRow> WslRows => Rows.Where(r => r.Wsl);
    /// <summary>Whether SSH on this system can use the key right now.</summary>
    public bool SshWorks { get; init; }
    public bool HasWsl => WslRows.Any();
    /// <summary>A new version the user can install, whatever else is going on.</summary>
    public Version? Update { get; init; }

    /// <param name="s">The bridge's state, or null when it does not run.</param>
    /// <param name="wslSystems">The WSL systems that are switched on.</param>
    /// <param name="otherAgent">SSH_AUTH_SOCK does not point to Blimko.</param>
    /// <param name="update">A new version that is not hidden.</param>
    /// <param name="keepOtherAgent">The user decided that, so there is no question.</param>
    public static StatusView From(BridgeState? s, IReadOnlyCollection<string> wslSystems, bool incompatible = false, bool otherAgent = false, Version? update = null, bool keepOtherAgent = false) => Head(s, incompatible, otherAgent, update, keepOtherAgent) with
    {
        Update = update,
        SshWorks = s is { Agent: AgentState.Running, KeyPresent: true, Problem: null } && !otherAgent,
        Rows =
        [
            s is null ? new("YubiKey", "", "Unknown", Bad: true)
                : s.KeyPresent && s.Problem == Repairer.NoCardProgram ? new("YubiKey", "", "Not usable", Bad: true)
                : s.KeyPresent ? new("YubiKey", "", s.Problem == Repairer.KeyNotFound ? "Not answering" : "Ready", s.Problem == Repairer.KeyNotFound)
                : new("YubiKey", s.KeyLastSeen is { } t ? $"Last seen {t.ToLocalTime():HH:mm}" : "", "Not found", Bad: true),
            s is null ? new("GPG agent", "", "Unknown", Bad: true)
                : new("GPG agent", "", s.Agent switch { AgentState.Running => "Running", AgentState.NotRunning => "Not running", _ => "Not answering" }, s.Agent != AgentState.Running),
            otherAgent ? new(Here.Name + " SSH", "SSH_AUTH_SOCK points to another agent", "Not connected", Bad: true)
                : new(Here.Name + " SSH", "", s is null ? "Not connected" : "Connected", s is null),
            .. wslSystems.Select(w => new StatusRow(w, "", s is null ? "Not connected" : "Switched on", s is null) { Wsl = true }),
        ],
    };

    private static StatusView Head(BridgeState? s, bool incompatible, bool otherAgent, Version? update, bool keepOtherAgent)
    {
        if (incompatible)
            return new(Mood.Asleep, "We do not understand each other", "Install Blimko again.", "Blimko: install Blimko again, the versions are different");
        if (s is null)
            return new(Mood.Asleep, "Blimko is asleep", "SSH cannot use your YubiKey.", "Blimko: the bridge is not running")
                { Buttons = [new("Wake it up", UserAction.StartBridge, Primary: true), new("Show details", UserAction.ShowLog)] };
        if (s.Waiting is { } w)
        {
            var who = Wish(w, Who(w.Program, w.System)) + ".";
            return w.Pin
                ? new(Mood.Waiting, "Your YubiKey needs you", who + " Enter your PIN.", "Blimko: enter your PIN. " + who) { Buttons = [new("Cancel request", UserAction.CancelRequest)] }
                : new(Mood.Waiting, "Your YubiKey needs you", who + " Touch your YubiKey if it blinks.", "Blimko: touch your YubiKey if it blinks. " + who);
        }
        if (s.Repairing is not null)
            return new(Mood.Asleep, "One moment…", "Blimko looks for your YubiKey.", "Blimko: repairing the connection to your YubiKey");
        if (s.Problem == Repairer.NoCardProgram)
            return new(Mood.Missing, "scdaemon is missing", Doctor.GetCardProgram, "Blimko: scdaemon is missing");
        if (s.Agent == AgentState.NotAnswering)
            return new(Mood.Asleep, "gpg-agent fell asleep", s.Problem is null ? "" : "The automatic repair did not help.", "Blimko: gpg-agent does not answer")
                { Buttons = [new("Fix it", UserAction.Repair, Primary: true), new("Show details", UserAction.ShowLog)] };
        if (s.Agent == AgentState.NotRunning)
            return new(Mood.Asleep, "gpg-agent is asleep", "It starts with the next login.", "Blimko: gpg-agent is not running")
                { Buttons = [new("Fix it", UserAction.Repair, Primary: true)] };
        if (!s.KeyPresent)
            return new(Mood.Missing, "Where is my hat?", "Plug in your YubiKey.", "Blimko: YubiKey not found")
                { Buttons = [new("Check again", UserAction.Repair, Primary: true)] };
        if (s.Problem is not null)
            return new(Mood.Missing, "Where is my hat?", "Your YubiKey does not answer.", "Blimko: the YubiKey does not answer")
                { Buttons = [new("Fix it", UserAction.Repair, Primary: true), new("Show details", UserAction.ShowLog)] };
        if (update is not null)
            return new(Mood.Curious, "Something new!", $"Blimko {update}", $"Blimko: version {update} is available")
                { Buttons = [new("See what is new", UserAction.ShowUpdate, Primary: true), .. Restart] };
        if (otherAgent)
            return new(Mood.Ready, "SSH uses another agent", "", "Blimko: your YubiKey is ready, but SSH uses another agent")
                { Buttons = keepOtherAgent ? Restart : [new("Use Blimko", UserAction.UseBlimko, Primary: true), new("Keep the other", UserAction.KeepOtherAgent), .. Restart] };
        return new(Mood.Ready, "All good!", "Your YubiKey is ready.", "Blimko: your YubiKey is ready") { Buttons = Restart };
    }

    /// <summary>Not every desktop on Linux shows the tray, so its menu entry is in the window too.</summary>
    private static ActionButton[] Restart => OperatingSystem.IsWindows() ? [] : [new("Restart GPG agent", UserAction.Repair)];

    internal static string Wish(WaitingRequest w, string who) =>
        w.FileSignature ? $"{who} wants to sign a file"
        : w.Server is { } server ? $"{who} wants to sign in to {Short(server)}"
        : w.User is { } user ? $"{who} wants to sign in as {user}"
        : $"{who} wants to use your YubiKey";

    internal static string Who(string? program, string? system) =>
        (string.IsNullOrEmpty(program) ? "An unknown program" : program) + (system is null ? "" : $" in {system} (WSL)");

    internal static string Short(string server) => server.StartsWith("SHA256:") ? "a server that is not in known_hosts" : server;
}

/// <summary>One line on the activity page: what happened, and below it who did it.</summary>
public sealed record EntryView(string Day, string Time, string Title, string Detail, bool Bad)
{
    public required IconRef Icon { get; init; }
    public override string ToString() => $"{Day} {Time}, {Title}. {Detail}";

    public static EntryView From(ActivityEntry e, DateTimeOffset now)
    {
        var local = e.Time.ToLocalTime();
        var title = (e.Kind, e.Result) switch
        {
            (EntryKind.Login, EntryResult.Ok) => "Signed in" + To(e),
            (EntryKind.Login, EntryResult.Cancelled) => "You stopped a login" + To(e),
            (EntryKind.Login, _) => "Could not sign in" + To(e),
            (EntryKind.FileSignature, EntryResult.Ok) => "Signed a file",
            (EntryKind.FileSignature, EntryResult.Cancelled) => "You stopped a file signature",
            (EntryKind.FileSignature, _) => "Could not sign a file",
            (EntryKind.OtherSignature, EntryResult.Ok) => "A program used your YubiKey",
            (EntryKind.OtherSignature, EntryResult.Cancelled) => "You stopped the use of your YubiKey",
            (EntryKind.OtherSignature, _) => "A program could not use your YubiKey",
            (EntryKind.Repair, EntryResult.Ok) => "Blimko repaired the connection",
            (EntryKind.Repair, _) => "The repair did not help",
            (EntryKind.KeyPluggedIn, _) => "YubiKey plugged in",
            (EntryKind.KeyRemoved, _) => "YubiKey removed",
            _ => "Blimko started",
        };
        var detail = e.Detail ?? "";
        if (e.Kind is EntryKind.Login or EntryKind.FileSignature or EntryKind.OtherSignature)
            detail = string.Join(" · ", new[]
            {
                e.Detail,
                (string.IsNullOrEmpty(e.Program) ? "Unknown program" : e.Program) + (e.StartedBy is null ? "" : ", started by " + e.StartedBy),
                e.System is null ? Here.Name : e.System + " (WSL)",
                e.User is null or "git" ? null : "as user " + e.User, // every Git server uses the name git
                e.Kind != EntryKind.Login ? null : e.Server is null ? "server unknown" : e.Server.StartsWith("SHA256:") ? "server key " + e.Server : null,
            }.Where(x => !string.IsNullOrEmpty(x)));
        return new(DayName(local.Date, now.ToLocalTime().Date), local.ToString("HH:mm"), title, detail, e.Result == EntryResult.Failed) { Icon = IconOf(e) };
    }

    private static IconRef IconOf(ActivityEntry e) => e.Kind switch
    {
        EntryKind.KeyRemoved => new(Symbol.Key) { Face = "missing" },
        EntryKind.Repair when e.Result != EntryResult.Ok => new(Symbol.Key) { Face = "asleep" },
        EntryKind.Repair or EntryKind.KeyPluggedIn or EntryKind.Started => new(Symbol.Key) { Face = "ready" },
        _ => new(Symbol.Terminal) { System = e.System, File = e.System is null ? e.ProgramFile : null },
    };

    private static string DayName(DateTime day, DateTime today) =>
        day == today ? "Today" : day == today.AddDays(-1) ? "Yesterday"
        : day.ToString(day.Year == today.Year ? "dddd, d MMMM" : "dddd, d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture);

    private static string To(ActivityEntry e) => e.Server is null ? "" : " to " + StatusView.Short(e.Server);
}
