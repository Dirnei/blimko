using Blimko.Core.Agent;
using Blimko.Core.Control;

namespace Blimko.Core.Activity;

/// <summary>gpg-agent's PIN window.</summary>
public interface IPinWindow
{
    /// <summary>The process of an open PIN window, or null.</summary>
    int? Find();
    void Close(int process);
}

/// <summary>Who asks, as far as it is known.</summary>
public sealed record Requester(string? Program, string? StartedBy, string? System, string? User, string? Server)
{
    public string? ProgramFile { get; init; }
}

/// <summary>Knows the open signature requests and which of them waits for the user.</summary>
public sealed class RequestTracker(TimeProvider time, IPinWindow pins)
{
    /// <summary>A normal signature takes about a second, so a request only counts as waiting after this time.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    public sealed class Request(long id, DateTimeOffset begin, SignRequest what, Requester who)
    {
        internal long Id => id;
        internal SignRequest What => what;
        internal Requester Who => who;
        /// <summary>When the PIN window was last seen, or the begin of the request.</summary>
        internal DateTimeOffset Quiet = begin;
        public volatile bool Cancelled;
    }

    private readonly Lock _lock = new();
    private readonly List<Request> _open = []; // oldest first
    private long _lastId;

    public bool Any { get { lock (_lock) return _open.Count > 0; } }

    public Request Begin(SignRequest what, Requester who)
    {
        lock (_lock)
        {
            var r = new Request(++_lastId, time.GetUtcNow(), what, who);
            _open.Add(r);
            return r;
        }
    }

    /// <summary>Closes the request and returns its history entry.</summary>
    public ActivityEntry End(Request request, bool signed)
    {
        lock (_lock) _open.Remove(request);
        var kind = request.What.Kind switch
        {
            SignKind.Login => EntryKind.Login, SignKind.File => EntryKind.FileSignature, _ => EntryKind.OtherSignature,
        };
        return new(kind, time.GetUtcNow())
        {
            Result = signed ? EntryResult.Ok : request.Cancelled ? EntryResult.Cancelled : EntryResult.Failed,
            Program = request.Who.Program, StartedBy = request.Who.StartedBy, System = request.Who.System,
            User = request.Who.User, Server = request.Who.Server, ProgramFile = request.Who.ProgramFile,
        };
    }

    /// <summary>
    /// The request that waits for the user. With several open requests it is not certain which one the
    /// PIN window belongs to, so it is the oldest.
    /// </summary>
    public WaitingRequest? Waiting()
    {
        lock (_lock)
        {
            if (_open.Count == 0) return null;
            var r = _open[0];
            var pin = pins.Find() is not null;
            if (pin) r.Quiet = time.GetUtcNow(); // the time the user needs for the PIN does not count
            else if (time.GetUtcNow() - r.Quiet < Patience) return null;
            return new(r.Id, pin, r.Who.Program, r.Who.System, r.Who.User, r.Who.Server, r.What.Kind == SignKind.File);
        }
    }

    /// <summary>Closes the PIN window of the request. gpg-agent then answers with a failure and keeps running.</summary>
    public bool Cancel(long id)
    {
        lock (_lock)
        {
            if (_open.Count == 0 || _open[0].Id != id || pins.Find() is not { } pin) return false;
            _open[0].Cancelled = true;
            pins.Close(pin);
            return true;
        }
    }
}
