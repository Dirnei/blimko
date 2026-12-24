using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Blimko.Core;
using Blimko.Core.Activity;
using Blimko.Core.Control;
using Blimko.Core.Presentation;

namespace Blimko.App;

internal sealed class Command(Func<object?, Task> run) : ICommand
{
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? parameter) => true;
    public async void Execute(object? parameter) => await run(parameter);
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
    private bool _on = on, _idle = true;
    private readonly string _usual = detail;
    private string _detail = detail;

    public string Title => title;
    public override string ToString() => title;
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
        var (ok, text) = await change(value);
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
    private bool _incompatible;
    private StatusView _view;
    private int _page;
    private string _message = "";

    public MainViewModel(Instance instance, IBackend backend, TimeProvider? time = null)
    {
        (_instance, _backend, _time) = (instance, backend, time ?? TimeProvider.System);
        _settings = Settings.Load(instance);
        _view = StatusView.From(null, _settings.WslSystems);
        Act = new(p => RunAsync(((ActionButton)p!).Action));
        OpenLog = new(_ => { _backend.OpenLog(); return Task.CompletedTask; });
        CopyDiagnosis = new(async _ =>
        {
            Message = "Looking at your setup…";
            _backend.Copy(await Task.Run(_backend.DiagnosisAsync));
            Message = "Copied. It contains no server names, users or serial numbers.";
        });
        ClearHistory = new(async _ => await _backend.SendAsync(new(ControlMessage.ClearHistory)));
        Switches =
        [
            new("Start with Windows", "Also restarts Blimko if it crashes", _settings.StartWithWindows, on => ChangeAsync(
                () => _backend.SetAutostart(on), s => s with { StartWithWindows = on })),
            new("Notify me", "When a login fails because the YubiKey is missing or a repair did not help", _settings.Notifications, on => ChangeAsync(
                () => null, s => s with { Notifications = on })),
            .. _backend.WslSystems().Union(_settings.WslSystems).Select(w =>
                new Switch("Use in " + w, "Sets up SSH in this WSL system", _settings.WslSystems.Contains(w), on => SwitchWslAsync(w, on))),
        ];
    }

    public Command Act { get; }
    public Command OpenLog { get; }
    public Command CopyDiagnosis { get; }
    public Command ClearHistory { get; }
    public Switch[] Switches { get; }
    public ObservableCollection<EntryView> Entries { get; } = [];
    public bool NoEntries => Entries.Count == 0;
    public bool Notifications => _settings.Notifications;

    public StatusView View { get => _view; private set => Set(ref _view, value); }
    public int Page { get => _page; set => Set(ref _page, value); }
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
        if (m.Type == ControlMessage.History) Entries.Clear();
        foreach (var e in entries)
        {
            Entries.Insert(0, EntryView.From(e, _time.GetUtcNow()));
            if (Entries.Count > History.Limit) Entries.RemoveAt(Entries.Count - 1);
        }
        Changed(nameof(NoEntries));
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
        var view = StatusView.From(_state, _settings.WslSystems, _incompatible);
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
            : $"{r.Message} There is also another setup for SSH_AUTH_SOCK. Blimko left it as it is: {string.Join("; ", r.Warnings)}");
    }

    private async Task SaveAsync(Func<Settings, Settings> change)
    {
        _settings = change(Settings.Load(_instance)); // the commands may have changed something in the meantime
        _settings.Save(_instance);
        Refresh();
        await _backend.SendAsync(new(ControlMessage.ReloadSettings));
    }
}
