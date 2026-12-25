using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using System.Windows.Input;
using Blimko.Core;
using Blimko.Core.Activity;
using Blimko.Core.Control;
using Blimko.Core.Presentation;
using Blimko.Core.Setup;

namespace Blimko.App;

/// <param name="failed">Shows an error. Without that it would end the app.</param>
internal sealed class Command(Func<object?, Task> run, Action<string> failed) : ICommand
{
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? parameter) => true;
    public async void Execute(object? parameter)
    {
        try { await run(parameter); }
        catch (Exception e) { failed(e.Message); }
    }
}

internal abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Changed(name);
        return true;
    }

    protected void Changed(string name) => PropertyChanged?.Invoke(this, new(name));
}

/// <summary>A switch on the settings page. While a change is running it cannot be used.</summary>
internal sealed class Switch(string title, string detail, bool on, Func<bool, Task<(bool Ok, string? Text)>> change) : Observable
{
    public const string PinWindow = "Use Blimko for the PIN window";
    public const string LookForUpdates = "Look for updates";
    private bool _on = on, _idle = true;
    private readonly string _usual = detail;
    private string _detail = detail;

    public string Title => title;
    /// <summary>Whether this switches a Linux system in WSL and not something in Windows.</summary>
    public bool Wsl { get; init; }
    public IconRef Icon => Wsl ? new(Symbol.Terminal) { System = title } : new(title switch { "Notify me about problems" => Symbol.Bell, LookForUpdates => Symbol.Update, PinWindow => Symbol.Lock, _ => Symbol.Power });
    public string FullName => Wsl ? $"Use in {title} (WSL)" : title;
    public override string ToString() => FullName;
    public string Detail { get => _detail; private set => Set(ref _detail, value); }
    public bool Idle { get => _idle; private set => Set(ref _idle, value); }
    public bool On { get => _on; set { if (Set(ref _on, value)) _ = ApplyAsync(value); } }
    internal Task Applied { get; private set; } = Task.CompletedTask;

    private Task ApplyAsync(bool value) => Applied = Run();

    private async Task Run()
    {
        var value = _on;
        Idle = false;
        Detail = "One moment…";
        bool ok;
        string? text;
        try { (ok, text) = await change(value); }
        catch (Exception e) { (ok, text) = (false, e.Message); }
        Detail = text ?? _usual;
        if (!ok) { _on = !value; Changed(nameof(On)); }
        Idle = true;
    }
}

internal sealed class MainViewModel : Observable
{
    private readonly Instance _instance;
    private readonly IBackend _backend;
    private readonly TimeProvider _time;
    private Settings _settings;
    private BridgeState? _state;
    private bool _incompatible, _otherAgent;
    private StatusView _view;
    private int _page;
    private bool _showUpdate, _looking;
    private Check[] _steps = [];
    private string _message = "";
    private readonly List<ActivityEntry> _raw = [];
    private DateTime _today;

    public MainViewModel(Instance instance, IBackend backend, IUpdates updates, TimeProvider? time = null)
    {
        (_instance, _backend, _time) = (instance, backend, time ?? TimeProvider.System);
        Update = new(updates, _time, () => _settings!, SaveAsync);
        Update.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(UpdateModel.Offer)) return;
            if (Update.Offer is null) ShowUpdate = false;
            Refresh();
        };
        _settings = Settings.Load(instance);
        _view = StatusView.From(null, _settings.WslSystems);
        void Failed(string text) => Message = text;
        Act = new(p => RunAsync(((ActionButton)p!).Action), Failed);
        OpenLog = new(_ => { _backend.OpenLog(); return Task.CompletedTask; }, Failed);
        CopyDiagnosis = new(async _ =>
        {
            Message = "Looking at your setup…";
            _backend.Copy(await Task.Run(_backend.DiagnosisAsync));
            Message = "Copied, without names or serial numbers.";
        }, Failed);
        ClearHistory = new(async _ => await _backend.SendAsync(new(ControlMessage.ClearHistory)), Failed);
        Switches =
        [
            new("Start with Windows", "", _settings.StartWithWindows, on => ChangeAsync(
                () => _backend.SetAutostart(on), s => s with { StartWithWindows = on })),
            new("Notify me about problems", "", _settings.Notifications, on => ChangeAsync(
                () => null, s => s with { Notifications = on })),
            new(Switch.PinWindow, "", _settings.UsePinWindow, on => ChangeAsync(
                () => _backend.SetPinWindow(on), s => s with { UsePinWindow = on })),
            new(Switch.LookForUpdates, "Once a day, GitHub sees your IP address", _settings.LookForUpdates, on => ChangeAsync(
                () => null, s => s with { LookForUpdates = on })),
        ];
        RefreshSystems();
        EntriesByDay = new ListCollectionView(Entries) { GroupDescriptions = { new PropertyGroupDescription(nameof(EntryView.Day)) } };
    }

    public Command Act { get; }
    public UpdateModel Update { get; }
    /// <summary>The first page shows the new version instead of the status.</summary>
    public bool ShowUpdate { get => _showUpdate; set { if (Set(ref _showUpdate, value)) Changed(nameof(ShowStatus)); } }
    public bool ShowStatus => !ShowUpdate;
    /// <summary>What is missing on this PC before SSH can work.</summary>
    public Check[] Steps { get => _steps; private set { if (Set(ref _steps, value)) Changed(nameof(HasSteps)); } }
    public bool HasSteps => Steps.Length > 0;
    public Command OpenLog { get; }
    public Command CopyDiagnosis { get; }
    public Command ClearHistory { get; }
    public Switch[] Switches { get; private set; }
    public IEnumerable<Switch> WindowsSwitches => Switches.Where(s => !s.Wsl);
    public IEnumerable<Switch> WslSwitches => Switches.Where(s => s.Wsl);
    public bool HasWsl => WslSwitches.Any();
    public ObservableCollection<EntryView> Entries { get; } = [];
    public ListCollectionView EntriesByDay { get; }
    public bool NoEntries => Entries.Count == 0;
    public bool Notifications => _settings.Notifications;

    public StatusView View { get => _view; private set => Set(ref _view, value); }
    public int Page { get => _page; set { if (Set(ref _page, value)) ShowUpdate = false; RefreshDays(); RefreshSystems(); } }
    /// <summary>The result of the last action, shown below the buttons.</summary>
    public string Message { get => _message; private set => Set(ref _message, value); }

    public void Receive(ControlMessage m)
    {
        if (m.Bridge is { } state)
        {
            _state = state;
            _incompatible = false;
            Refresh();
        }
        if (m.Entries is not { } entries) return;
        RefreshDays();
        if (m.Type == ControlMessage.History) { _raw.Clear(); Entries.Clear(); }
        foreach (var e in entries) Add(e);
        Changed(nameof(NoEntries));
    }

    private void Add(ActivityEntry e)
    {
        _raw.Add(e);
        Entries.Insert(0, EntryView.From(e, _time.GetUtcNow()));
        if (_raw.Count <= History.Limit) return;
        _raw.RemoveAt(0);
        Entries.RemoveAt(Entries.Count - 1);
    }

    /// <summary>Things that change outside of Blimko: the installed WSL systems and SSH_AUTH_SOCK.</summary>
    public void RefreshSystems()
    {
        _otherAgent = _backend.SshUsesOtherAgent();
        Refresh();
        // One that is switched on stays, so that it can be switched off after it was removed.
        var names = _backend.WslSystems().Union(_settings.WslSystems).ToArray();
        if (names.SequenceEqual(WslSwitches.Select(s => s.Title))) return;
        var known = WslSwitches.ToDictionary(s => s.Title);
        Switches = [.. WindowsSwitches, .. names.Select(w => known.GetValueOrDefault(w)
            ?? new Switch(w, "", _settings.WslSystems.Contains(w), on => SwitchWslAsync(w, on)) { Wsl = true })];
        foreach (var changed in new[] { nameof(Switches), nameof(WslSwitches), nameof(HasWsl) }) Changed(changed);
    }

    /// <summary>After the first start, and again until nothing is missing any more.</summary>
    public async Task RefreshStepsAsync()
    {
        if (_settings.SetupDone || _looking) return;
        _looking = true;
        try
        {
            Steps = await Task.Run(_backend.OpenStepsAsync);
            if (Steps.Length == 0) await SaveAsync(s => s with { SetupDone = true });
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { } // the next look tries again
        finally { _looking = false; }
    }

    /// <summary>After midnight "Today" is another day, so the list is made again.</summary>
    public void RefreshDays()
    {
        var today = _time.GetUtcNow().ToLocalTime().Date;
        if (today == _today) return;
        _today = today;
        ActivityEntry[] all = [.. _raw];
        _raw.Clear();
        Entries.Clear();
        foreach (var e in all) Add(e);
    }

    public void Disconnected()
    {
        _state = null;
        Refresh();
    }

    public void Incompatible()
    {
        _state = null;
        _incompatible = true;
        Refresh();
    }

    public async Task RunAsync(UserAction action)
    {
        Message = "";
        switch (action)
        {
            case UserAction.ShowLog:
                Page = 1;
                break;
            case UserAction.StartBridge:
                await Task.Run(_backend.StartBridge);
                break;
            case UserAction.CancelRequest when _state?.Waiting is { } waiting:
                await SendAsync(new(ControlMessage.Cancel) { RequestId = waiting.Id });
                break;
            case UserAction.ShowUpdate when Update.Offer is not null:
                Page = 0;
                ShowUpdate = true;
                break;
            case UserAction.UseBlimko:
                await Task.Run(_backend.UseForSsh);
                _settings = Settings.Load(_instance); // it remembers the old agent there
                RefreshSystems();
                Message = "Restart open programs and terminals.";
                break;
            case UserAction.KeepOtherAgent:
                await SaveAsync(s => s with { KeepOtherAgent = true });
                break;
            case UserAction.Repair:
                await SendAsync(new(ControlMessage.Repair));
                break;
        }
    }

    private async Task SendAsync(ControlMessage m)
    {
        var r = await _backend.SendAsync(m);
        Message = r.Text is { } text ? text.TrimEnd('.') + "." : "";
    }

    private void Refresh()
    {
        var view = StatusView.From(_state, _settings.WslSystems, _incompatible, _otherAgent, Update.Offer?.Version, _settings.KeepOtherAgent);
        // Arrays never compare as equal, so without this every update would rebuild the page and lose the focus.
        if (view with { Rows = View.Rows, Buttons = View.Buttons } == View && view.Rows.SequenceEqual(View.Rows) && view.Buttons.SequenceEqual(View.Buttons)) return;
        View = view;
    }

    private async Task<(bool, string?)> ChangeAsync(Func<string?> apply, Func<Settings, Settings> change)
    {
        if (await Task.Run(apply) is { } problem) return (false, problem);
        await SaveAsync(change);
        return (true, null);
    }

    private async Task<(bool, string?)> SwitchWslAsync(string system, bool on)
    {
        var r = await Task.Run(() => _backend.SwitchWsl(system, on));
        if (!r.Ok) return (false, r.Message);
        await SaveAsync(s => s with { WslSystems = on ? [.. s.WslSystems.Union([system])] : [.. s.WslSystems.Except([system])] });
        return (true, !on ? null : r.Warnings.Length == 0 ? r.Message
            : $"Open a new shell. SSH_AUTH_SOCK is also set in {string.Join(" and ", r.Warnings.Select(w => w.Split(": ")[0]))}.");
    }

    private async Task SaveAsync(Func<Settings, Settings> change)
    {
        _settings = await Task.Run(() => Settings.Update(_instance, change)); // the commands may have changed something in the meantime
        Refresh();
        await _backend.SendAsync(new(ControlMessage.ReloadSettings));
    }
}
