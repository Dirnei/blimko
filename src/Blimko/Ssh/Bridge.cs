using Blimko.Activity;
using Blimko.Link;
using Blimko.Repair;
using Blimko.Updates;

namespace Blimko.Ssh;

/// <summary>gpg-agent as seen through its window.</summary>
public interface IAgentWindow
{
    bool Exists { get; }
    /// <exception cref="AgentNotFoundException"/>
    byte[] Query(byte[] message);
}

/// <summary>Everything outside the bridge, so that tests can replace it.</summary>
public sealed record BridgeParts(IAgentWindow Agent, IGnuPg GnuPg, IProcessTable Processes, IPinWindow Pins, SshFiles SshFiles, Action RememberQuit)
{
    public TimeProvider Time { get; init; } = TimeProvider.System;
    public Func<int, string?> ProcessName { get; init; } = ProcessTable.NameOf;
}

/// <summary>Serves SSH clients, repairs gpg-agent and tells the app what is going on.</summary>
public sealed class Bridge
{
    /// <summary>Listing keys never waits for the user, so an agent that needs longer is stuck.</summary>
    private static readonly TimeSpan StuckAfter = TimeSpan.FromSeconds(10);

    private readonly Instance _instance;
    private readonly BridgeParts _parts;
    private readonly Log _log;
    private readonly Repairer _repairer;
    private readonly RequestTracker _requests;
    private readonly PinWindows _pins;
    private readonly History _history;
    private readonly AgentPipe _pipe;
    private readonly ControlServer _control;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _lock = new();
    private readonly List<DateTimeOffset> _openQueries = [];
    private readonly SemaphoreSlim _look = new(0, 1);
    private BridgeState _state = new();
    private bool _keyPresent;
    private DateTimeOffset? _keyLastSeen;
    private string? _repairing, _problem;
    private bool _agentFailed;
    private string[] _wslSystems;

    /// <exception cref="AlreadyRunningException"/>
    public Bridge(Instance instance, BridgeParts parts, Log log, bool keyPresent)
    {
        (_instance, _parts, _log, _keyPresent) = (instance, parts, log, keyPresent);
        _pipe = new(instance.AgentPipe, ServeAsync, log.Write); // first: it also makes the bridge a single instance
        _pins = new(parts.Pins, parts.ProcessName);
        _requests = new(parts.Time, _pins);
        _history = new(instance.HistoryFile);
        _wslSystems = Settings.Load(instance).WslSystems;
        _repairer = new(parts.Agent.Query, parts.GnuPg, parts.Time, Thread.Sleep);
        _repairer.Started += what => { _log.Write("repair: " + what); lock (_lock) _repairing = what; LookNow(); };
        _repairer.Finished += OnRepaired;
        _control = new(instance.ControlPipe, () =>
            [new(ControlMessage.State) { Bridge = Look() }, new(ControlMessage.History) { Entries = _history.All() }], HandleAsync, log.Write);
    }

    /// <summary>Runs until someone asks the bridge to quit. Returns the reason.</summary>
    public async Task<string> RunAsync()
    {
        Add(new(EntryKind.Started, _parts.Time.GetUtcNow()) { Detail = "Version " + Log.Version });
        _ = Task.Run(() => { if (!_parts.Agent.Exists) _parts.GnuPg.LaunchAgent(); });
        await Task.WhenAll(_pipe.RunAsync(_stop.Token), _control.RunAsync(_stop.Token), WatchAsync()).ConfigureAwait(false);
        return "Quit";
    }

    public void Stop() => _stop.Cancel();

    /// <summary>The YubiKey was plugged in or removed.</summary>
    public void KeyChanged(bool present)
    {
        lock (_lock)
        {
            if (_keyPresent == present) return;
            _keyPresent = present;
            if (present) _problem = null;
            else _keyLastSeen = _parts.Time.GetUtcNow();
        }
        Add(new(present ? EntryKind.KeyPluggedIn : EntryKind.KeyRemoved, _parts.Time.GetUtcNow()));
        LookNow();
    }

    private async Task ServeAsync(Stream client, int processId, CancellationToken ct)
    {
        var context = new ConnectionContext();
        RemoteOrigin? remote = null;
        while (await AgentMessage.ReadAsync(client, ct).ConfigureAwait(false) is { } message)
        {
            byte[] reply;
            if (RemoteOrigin.Parse(message) is { } origin)
            {
                remote ??= origin;
                reply = AgentMessage.SuccessReply;
            }
            else
            {
                // gpg-agent may take minutes when it asks for a PIN, so this must not block the thread pool.
                reply = await Task.Factory.StartNew(() => Answer(message, context, remote, processId),
                    CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).ConfigureAwait(false);
            }
            await client.WriteAsync(reply, ct).ConfigureAwait(false);
        }
    }

    private byte[] Answer(byte[] message, ConnectionContext context, RemoteOrigin? remote, int processId)
    {
        var what = context.Describe(message);
        var request = what is null ? null : _requests.Begin(what, FindRequester(what, remote, processId));
        var begin = _parts.Time.GetUtcNow();
        if (request is null) lock (_lock) _openQueries.Add(begin);
        LookNow();

        byte[] reply;
        try
        {
            reply = _repairer.Query(message, () => request?.Cancelled == true);
        }
        catch (Exception e)
        {
            if (request?.Cancelled != true) _log.Write("a request failed: " + e.Message);
            reply = AgentMessage.FailureReply;
        }

        var type = AgentMessage.Type(reply);
        if (request is null)
        {
            lock (_lock)
            {
                _openQueries.Remove(begin);
                if (type == AgentMessage.IdentitiesAnswer) AgentWorks();
            }
        }
        else
        {
            var entry = _requests.End(request, signed: type == AgentMessage.SignResponse);
            lock (_lock)
            {
                if (entry.Result == EntryResult.Ok) { _problem = null; AgentWorks(); }
                else if (entry.Result == EntryResult.Failed && !_keyPresent)
                {
                    _problem ??= Repairer.KeyNotFound;
                    entry = entry with { Detail = "Blimko did not find the YubiKey" };
                }
            }
            Add(entry);
        }
        LookNow();
        return reply;
    }

    private void AgentWorks()
    {
        if (_agentFailed) _problem = null;
        _agentFailed = false;
    }

    /// <summary>Finding out who asks must never make a request fail.</summary>
    private Requester FindRequester(SignRequest what, RemoteOrigin? remote, int processId)
    {
        try
        {
            var server = what.ServerKey is not { } key ? null
                : _parts.SshFiles.ServerName(key, remote is null ? _parts.Processes.Find(processId)?.CommandLine : null, remote);
            if (remote is not null)
                return new(remote.Program is "" ? null : remote.Program == "git" ? "Git" : remote.Program, null, remote.System, what.User, server);
            var origin = Origin.Find(_parts.Processes, processId);
            return new(origin.Program, origin.StartedBy, null, what.User, server) { ProgramFile = origin.File };
        }
        catch (Exception e)
        {
            _log.Write("finding the origin failed: " + e.Message);
            return new(null, null, remote?.System, what.User, null);
        }
    }

    private void OnRepaired(RepairResult result)
    {
        _log.Write("repair: " + result.Message);
        lock (_lock)
        {
            _repairing = null;
            _agentFailed = !result.Ok && result.Message == Repairer.AgentNotStarted;
            // Look finds out by itself whether scdaemon is missing, and when it is there again.
            _problem = result.Ok || result.Message == Repairer.NoCardProgram ? null : _problem ?? result.Message;
        }
        Add(new(EntryKind.Repair, _parts.Time.GetUtcNow()) { Detail = result.Message, Result = result.Ok ? EntryResult.Ok : EntryResult.Failed });
        LookNow();
    }

    private void Add(ActivityEntry entry)
    {
        _control.Publish(() =>
        {
            _history.Add(entry);
            return new(ControlMessage.Entry) { Entries = [entry] };
        });
    }

    private async Task<ControlMessage> HandleAsync(ControlMessage m)
    {
        var done = new ControlMessage(ControlMessage.Result) { Ok = true };
        try
        {
            switch (m.Type)
            {
                case ControlMessage.Repair:
                    var result = await Task.Factory.StartNew(_repairer.RestartNow, TaskCreationOptions.LongRunning).ConfigureAwait(false);
                    return done with { Ok = result.Ok, Text = result.Message };
                case ControlMessage.Cancel:
                    return m.RequestId is { } id && _requests.Cancel(id) ? done
                        : done with { Ok = false, Text = "The request does not wait for a PIN now." };
                case ControlMessage.OpenRequests:
                    var open = _requests.Open();
                    if (m.Process is { } opened) { _pins.Opened(opened); LookNow(); }
                    return done with { Requests = open };
                case ControlMessage.PromptClosed:
                    if (m.RequestId is { } cancelled) _requests.WasCancelled(cancelled);
                    if (m.Process is { } closed) { _pins.Closed(closed); LookNow(); }
                    return done;
                case ControlMessage.ClearHistory:
                    _control.Publish(() =>
                    {
                        _history.Clear();
                        return new(ControlMessage.History) { Entries = [] };
                    });
                    return done;
                case ControlMessage.ReloadSettings:
                    var systems = Settings.Load(_instance).WslSystems;
                    lock (_lock) _wslSystems = systems;
                    LookNow();
                    return done;
                case ControlMessage.Quit:
                    _parts.RememberQuit();
                    _ = Task.Delay(200).ContinueWith(_ => Stop(), TaskScheduler.Default); // lets the answer out first
                    return done;
                case ControlMessage.Crash when !_instance.IsDefault:
                    new Thread(() => throw new InvalidOperationException("Crash on request")).Start();
                    return done;
                default:
                    return done with { Ok = false, Text = "Unknown request." };
            }
        }
        catch (Exception e)
        {
            _log.Write($"{m.Type} failed: {e.Message}");
            return done with { Ok = false, Text = e.Message };
        }
    }

    private BridgeState Look()
    {
        var waiting = _requests.Waiting();
        var exists = _parts.Agent.Exists;
        var noCards = _parts.GnuPg.CardProgramMissing;
        var now = _parts.Time.GetUtcNow();
        lock (_lock)
        {
            var stuck = _agentFailed || (_repairing is null && !_requests.Any && _openQueries.Any(q => now - q > StuckAfter));
            return new()
            {
                Agent = stuck ? AgentState.NotAnswering : exists ? AgentState.Running : AgentState.NotRunning,
                KeyPresent = _keyPresent, KeyLastSeen = _keyLastSeen,
                // During its repair a request does not wait for the user, unless a PIN window is open.
                Waiting = _repairing is not null && waiting is { Pin: false } ? null : waiting,
                Repairing = _repairing, Problem = noCards ? Repairer.NoCardProgram : _problem, WslSystems = _wslSystems,
            };
        }
    }

    private void LookNow()
    {
        try { _look.Release(); }
        catch (SemaphoreFullException) { } // a look is already due
    }

    private async Task WatchAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            var state = Look();
            if (!state.SameAs(_state))
            {
                _state = state;
                _control.Publish(new ControlMessage(ControlMessage.State) { Bridge = state });
            }
            // A PIN window has to be noticed within a second. Without requests there is little to see.
            try { await _look.WaitAsync(_requests.Any ? 300 : 1000, _stop.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
    }
}
