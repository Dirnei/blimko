namespace Blimko.Updates;

/// <summary>A new version as the window shows it. Its signature was already checked.</summary>
public sealed record Offer(Version Version, string Notes, string Changes);

/// <summary>Finds, downloads and installs updates. Behind an interface for the tests.</summary>
public interface IUpdates
{
    /// <summary>Null when there is nothing newer.</summary>
    Task<Offer?> LookAsync();
    /// <summary>Returns only when the update was not installed. Otherwise the app ends and the new version starts.</summary>
    Task InstallAsync(Offer offer, Action<string> progress);
    void Open(string url);
}

/// <summary>The update page and the daily check.</summary>
public sealed class UpdateModel : Observable
{
    private readonly IUpdates _updates;
    private readonly TimeProvider _time;
    private readonly Func<Settings> _settings;
    private readonly Func<Func<Settings, Settings>, Task> _save;
    private Offer? _offer;
    private string _message = "";
    private bool _busy;

    public UpdateModel(IUpdates updates, TimeProvider time, Func<Settings> settings, Func<Func<Settings, Settings>, Task> save)
    {
        (_updates, _time, _settings, _save) = (updates, time, settings, save);
        void Failed(string text) => Message = text;
        LookNow = new(_ => LookAsync(byUser: true), Failed);
        Install = new(_ => InstallAsync(), Failed);
        OpenChanges = new(_ => { if (Offer is { } o) _updates.Open(o.Changes); return Task.CompletedTask; }, Failed);
        Later = new(_ => LaterAsync(), Failed);
    }

    public Command LookNow { get; }
    public Command Install { get; }
    public Command OpenChanges { get; }
    public Command Later { get; }

    public string Installed => Log.Version;
    public string InstalledText => "Version " + Log.Version;
    public Offer? Offer
    {
        get => _offer;
        private set { if (Set(ref _offer, value)) foreach (var n in new[] { nameof(Title), nameof(Notes) }) Changed(n); }
    }
    public string Title => Offer is { } o ? $"Blimko {o.Version} is here" : "";
    public string Notes => Offer?.Notes ?? "";
    public string Message { get => _message; set => Set(ref _message, value); }
    public bool Busy { get => _busy; private set { if (Set(ref _busy, value)) Changed(nameof(Idle)); } }
    public bool Idle => !Busy;

    /// <summary>Called often. Looks only when a day has passed, and says nothing when that fails.</summary>
    public async Task TickAsync()
    {
        if (Busy || !UpdateSchedule.IsDue(_settings(), _time.GetUtcNow())) return;
        await LookAsync(byUser: false);
    }

    private async Task LookAsync(bool byUser)
    {
        if (Busy) return;
        Busy = true;
        if (byUser) Message = "Looking…";
        try
        {
            var offer = await _updates.LookAsync();
            var now = _time.GetUtcNow();
            await _save(s => s with { LastUpdateCheck = now });
            if (offer is not null && !byUser && UpdateSchedule.IsHidden(_settings(), offer.Version, now)) offer = null;
            Offer = offer;
            Message = byUser && offer is null ? "Up to date" : "";
        }
        // A release that is not signed correctly is worth a message. Without a network there is nothing to say.
        catch (UpdateException e) { if (byUser || e.Message == Release.NotVerified) Message = e.Message; }
        finally { Busy = false; }
    }

    private async Task InstallAsync()
    {
        if (Busy || Offer is not { } offer) return;
        Busy = true;
        Message = "Downloading…";
        try { await _updates.InstallAsync(offer, text => Message = text); }
        catch (UpdateException e) { Message = e.Message; }
        finally { Busy = false; }
    }

    private async Task LaterAsync()
    {
        if (Busy || Offer is not { } offer) return;
        var now = _time.GetUtcNow();
        await _save(s => UpdateSchedule.Later(s, offer.Version, now));
        Offer = null;
        Message = "";
    }
}
