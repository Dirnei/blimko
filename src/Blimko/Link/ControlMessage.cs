using Blimko.Activity;
using Blimko.Ssh;

namespace Blimko.Link;

public enum AgentState { Running, NotRunning, NotAnswering }

/// <summary>A request that waits for the user. Pin says that gpg-agent's PIN window is open.</summary>
public sealed record WaitingRequest(long Id, bool Pin, string? Program, string? System, string? User, string? Server, bool FileSignature = false)
{
    /// <summary>The program whose icon is shown, for example GitKraken when it started Git.</summary>
    public string? ProgramFile { get; init; }
    /// <summary>The program that started Program, for example GitKraken.</summary>
    public string? StartedBy { get; init; }
}

public sealed record BridgeState
{
    public string Version { get; init; } = Log.Version;
    public AgentState Agent { get; init; }
    public bool KeyPresent { get; init; }
    public DateTimeOffset? KeyLastSeen { get; init; }
    public WaitingRequest? Waiting { get; init; }
    /// <summary>What a running repair is doing.</summary>
    public string? Repairing { get; init; }
    /// <summary>Set when requests failed because of a missing key or a repair that did not help, until it works again.</summary>
    public string? Problem { get; init; }
    /// <summary>WSL systems that are switched on.</summary>
    public string[] WslSystems { get; init; } = [];

    public bool SameAs(BridgeState other) =>
        this with { WslSystems = [] } == other with { WslSystems = [] } && WslSystems.SequenceEqual(other.WslSystems);
}

/// <summary>One line on the control pipe, in both directions. Which fields are set depends on the type.</summary>
public sealed record ControlMessage(string Type)
{
    public const int CurrentVersion = 1;

    // From the bridge
    public const string State = "state", History = "history", Entry = "entry", Result = "result", Unsupported = "unsupported";
    // To the bridge
    public const string Repair = "repair", Cancel = "cancel", ClearHistory = "clearHistory", ReloadSettings = "reloadSettings", Quit = "quit";
    /// <summary>The PIN window in Process opens and wants to know all open signature requests. The result has them in Requests.</summary>
    public const string OpenRequests = "openRequests";
    /// <summary>The PIN window in Process has closed. RequestId is the request that the user cancelled there, if any.</summary>
    public const string PromptClosed = "promptClosed";
    /// <summary>Only accepted by test instances.</summary>
    public const string Crash = "crash";

    public int V { get; init; } = CurrentVersion;
    /// <summary>Set by the client; the result repeats it.</summary>
    public long? Id { get; init; }
    public long? RequestId { get; init; }
    public BridgeState? Bridge { get; init; }
    public ActivityEntry[]? Entries { get; init; }
    /// <summary>Oldest first. Pin is not set here, because the one who asks is the PIN program.</summary>
    public WaitingRequest[]? Requests { get; init; }
    public int? Process { get; init; }
    public bool? Ok { get; init; }
    public string? Text { get; init; }
}
