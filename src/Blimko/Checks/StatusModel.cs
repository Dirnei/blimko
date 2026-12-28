using Blimko.Link;
using Blimko.Ssh;
using Blimko.Updates;

namespace Blimko.Checks;

/// <summary>The status page.</summary>
public sealed class StatusModel : Observable
{
    private readonly SettingsModel _settings;
    private readonly IBackend _backend;
    private BridgeState? _state;
    private bool _incompatible, _otherAgent, _looking;
    private StatusView _view;
    private Check[] _steps = [];
    private string _message = "";

    public StatusModel(SettingsModel settings, IBackend backend)
    {
        (_settings, _backend) = (settings, backend);
        _view = StatusView.From(null, settings.Current.WslSystems);
        settings.Saved += Refresh;
        settings.Update.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(UpdateModel.Offer)) Refresh(); };
        Act = new(p => RunAsync(((ActionButton)p!).Action), text => Message = text);
        RefreshAgent();
    }

    /// <summary>These buttons lead to another page.</summary>
    public event Action? OpenActivity, OpenUpdate;

    public Command Act { get; }
    public StatusView View { get => _view; private set => Set(ref _view, value); }
    /// <summary>What is missing on this PC before SSH can work.</summary>
    public Check[] Steps { get => _steps; private set { if (Set(ref _steps, value)) Changed(nameof(HasSteps)); } }
    public bool HasSteps => Steps.Length > 0;
    /// <summary>The result of the last action, shown below the buttons.</summary>
    public string Message { get => _message; private set => Set(ref _message, value); }

    public void Receive(BridgeState state)
    {
        (_state, _incompatible) = (state, false);
        Refresh();
    }

    public void Disconnected()
    {
        _state = null;
        Refresh();
    }

    public void Incompatible()
    {
        (_state, _incompatible) = (null, true);
        Refresh();
    }

    /// <summary>SSH_AUTH_SOCK can change outside of Blimko.</summary>
    public void RefreshAgent()
    {
        _otherAgent = _backend.SshUsesOtherAgent();
        Refresh();
    }

    /// <summary>After the first start, and again until nothing is missing any more.</summary>
    public async Task RefreshStepsAsync()
    {
        if (_settings.Current.SetupDone || _looking) return;
        _looking = true;
        try
        {
            Steps = await Task.Run(_backend.OpenStepsAsync);
            if (Steps.Length == 0) await _settings.SaveAsync(s => s with { SetupDone = true });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // the next look tries again
        finally { _looking = false; }
    }

    public async Task RunAsync(UserAction action)
    {
        Message = "";
        switch (action)
        {
            case UserAction.ShowLog:
                OpenActivity?.Invoke();
                break;
            case UserAction.StartBridge:
                await Task.Run(_backend.StartBridge);
                break;
            case UserAction.CancelRequest when _state?.Waiting is { } waiting:
                await SendAsync(new(ControlMessage.Cancel) { RequestId = waiting.Id });
                break;
            case UserAction.ShowUpdate when _settings.Update.Offer is not null:
                OpenUpdate?.Invoke();
                break;
            case UserAction.UseBlimko:
                await Task.Run(_backend.UseForSsh);
                _settings.Reload(); // it remembers the old agent there
                RefreshAgent();
                Message = "Restart all open programs and terminals.";
                break;
            case UserAction.KeepOtherAgent:
                await _settings.SaveAsync(s => s with { KeepOtherAgent = true });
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
        var s = _settings.Current;
        var view = StatusView.From(_state, s.WslSystems, _incompatible, _otherAgent, _settings.Update.Offer?.Version, s.KeepOtherAgent);
        // Arrays never compare as equal, so without this every update would rebuild the page and lose the focus.
        if (view with { Rows = View.Rows, Buttons = View.Buttons } == View && view.Rows.SequenceEqual(View.Rows) && view.Buttons.SequenceEqual(View.Buttons)) return;
        View = view;
    }
}
