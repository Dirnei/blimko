using Blimko.Activity;
using Blimko.Checks;
using Blimko.Link;
using Blimko.Updates;

namespace Blimko.Desktop;

/// <summary>Holds the pages together.</summary>
public sealed class MainModel : Observable
{
    private int _page;
    private bool _showUpdate;

    public MainModel(Instance instance, IBackend backend, IUpdates updates, TimeProvider? time = null)
    {
        Settings = new(instance, backend, updates, time ?? TimeProvider.System);
        Status = new(Settings, backend);
        Activity = new(backend, time ?? TimeProvider.System);
        Update.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(UpdateModel.Offer) && Update.Offer is null) ShowUpdate = false; };
        Status.OpenActivity += () => Page = 1;
        Status.OpenUpdate += () => { Page = 0; ShowUpdate = true; };
    }

    public StatusModel Status { get; }
    public ActivityModel Activity { get; }
    public SettingsModel Settings { get; }
    public UpdateModel Update => Settings.Update;

    public int Page { get => _page; set { if (Set(ref _page, value)) ShowUpdate = false; Refresh(); } }
    /// <summary>The first page shows the new version instead of the status.</summary>
    public bool ShowUpdate { get => _showUpdate; set { if (Set(ref _showUpdate, value)) Changed(nameof(ShowStatus)); } }
    public bool ShowStatus => !ShowUpdate;

    public void Receive(ControlMessage m)
    {
        if (m.Bridge is { } state) Status.Receive(state);
        if (m.Entries is { } entries) Activity.Receive(entries, all: m.Type == ControlMessage.History);
    }

    /// <summary>Things that change outside of Blimko: the day, the installed WSL systems and SSH_AUTH_SOCK.</summary>
    public void Refresh()
    {
        Activity.RefreshDays();
        Settings.RefreshSystems();
        Status.RefreshAgent();
    }
}
