using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using System.Windows;
using Blimko.Checks;
using Blimko.Install;
using Blimko.Link;
using Blimko.Pin;
using Blimko.Ssh;
using Blimko.Updates;
using Blimko.Wsl;

namespace Blimko.App;

/// <summary>Holds the tray icon, the window and the connection to the bridge together.</summary>
internal sealed class Shell : IDisposable
{
    private readonly Application _app;
    private readonly Instance _instance;
    private readonly ControlClient _client;
    private readonly MainViewModel _model;
    private readonly TrayIcon _tray;
    private readonly Notifier _notifier;
    private readonly Log _log;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(10) };
    private MainWindow? _window;

    public Shell(Application app, Instance instance, Log log)
    {
        (_app, _instance) = (app, instance);
        _client = new(instance.ControlPipe);
        _model = new(instance, new Backend(instance, _client, log), new Updates(instance, app, log));
        _log = log;
        _tray = new();
        _notifier = new((title, text) => _tray.Notify(title, text));
        _tray.Open += ShowStatus;
        _tray.OpenActivity += () => Show(1);
        _tray.OpenSettings += () => Show(2);
        _tray.OpenUpdate += OpenUpdate;
        _tray.Repair += () => _ = _model.RunAsync(UserAction.Repair);
        _tray.Quit += Quit;
        _model.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.View)) _tray.Update(_model.View); };
        _tray.Update(_model.View);

        _client.Received += m => app.Dispatcher.BeginInvoke(() =>
        {
            _model.Receive(m);
            if (m.Bridge is { } state) _notifier.Update(state, _model.Notifications);
        });
        _client.Disconnected += () => app.Dispatcher.BeginInvoke(_model.Disconnected);
        _client.Incompatible += () => app.Dispatcher.BeginInvoke(_model.Incompatible);
    }

    public void Start(bool byUser)
    {
        _client.Start();
        _timer.Tick += async (_, _) => { await _model.Update.TickAsync(); await UpdateProgramsAsync(); };
        _timer.Start();
        if (byUser) ShowStatus();
        _ = StartAsync(byUser);
    }

    private async Task StartAsync(bool byUser)
    {
        await UpdateProgramsAsync(); // first, because it starts the bridge too
        _ = _model.Update.TickAsync();
        if (!byUser) return;
        await Task.Run(async () =>
        {
            if (File.Exists(_instance.BridgeExe) && await ControlClient.GetStateAsync(_instance.ControlPipe, TimeSpan.FromSeconds(2)) is null)
                Starter.StartBridge(_instance);
        });
    }

    /// <summary>After an update of the app, the other programs follow. When a login was open for too long, the timer tries again.</summary>
    private async Task UpdateProgramsAsync()
    {
        if (_updating || Instance.OfSetupApp(Environment.ProcessPath!) != _instance) return;
        _updating = true;
        try
        {
            var result = await Task.Run(() =>
            {
                new Installer(_instance, _log.Write, _ => null).RemoveOwnApp();
                return new ProgramUpdate(_instance, SetupHooks.Programs, _log.Write, new WslHost()).RunAsync();
            });
            if (result == _told) return;
            _told = result;
            if (result == ProgramUpdateResult.Done) _tray.Notify("Blimko was updated", "Version " + Log.Version);
            if (result == ProgramUpdateResult.Postponed) _tray.Notify("Update postponed", "A login is still open.");
            if (result == ProgramUpdateResult.Undone) _tray.Notify("The new bridge did not start", "The previous one runs again.");
        }
        catch (Exception e) { _log.Write("updating the programs failed: " + e); }
        finally { _updating = false; }
    }

    private ProgramUpdateResult _told;
    private bool _updating;

    /// <summary>For tests, which cannot press the button.</summary>
    public async void UpdateNow()
    {
        await _model.Update.TickAsync();
        _model.Update.Install.Execute(null);
    }

    private void OpenUpdate()
    {
        Show(0);
        _ = _model.RunAsync(UserAction.ShowUpdate);
    }

    public void ShowStatus() => Show(0);

    private void Show(int page)
    {
        if (_window is null)
        {
            _window = new(_model);
            _window.Closed += (_, _) => _window = null; // the tray icon stays
        }
        _model.Page = page;
        _ = _model.RefreshStepsAsync();
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private async void Quit()
    {
        // Also without a bridge, so that the scheduled task does not start one again.
        new QuitMarker(_instance, QuitMarker.CurrentSession()).Set();
        await _client.SendAsync(new(ControlMessage.Quit), TimeSpan.FromSeconds(3));
        _app.Shutdown();
    }

    public void Dispose()
    {
        _timer.Stop();
        _tray.Dispose();
        _window?.Close();
        _client.DisposeAsync().AsTask().Wait(1000);
    }
}

/// <summary>What the window can cause outside of itself. Behind an interface for the tests.</summary>
internal interface IBackend
{
    Task<ControlMessage> SendAsync(ControlMessage message);
    void StartBridge();
    string? SetAutostart(bool on);
    string? SetPinWindow(bool on);
    string[] WslSystems();
    bool SshUsesOtherAgent();
    WslResult SwitchWsl(string system, bool on);
    Task<string> DiagnosisAsync();
    Task<Check[]> OpenStepsAsync();
    void UseForSsh();
    void OpenLog();
    void Copy(string text);
}

internal sealed class Backend(Instance instance, ControlClient client, Log log) : IBackend
{
    private readonly WslHost _wsl = new();

    public Task<ControlMessage> SendAsync(ControlMessage message) => client.SendAsync(message);
    public void StartBridge() => Starter.StartBridge(instance);
    public string? SetAutostart(bool on) => new UserRegistry(instance).SetAutostart(on);
    public string? SetPinWindow(bool on)
    {
        var setup = PinSetup.For(instance);
        var problem = on ? setup.SwitchOn() : setup.SwitchOff();
        log.Write($"PIN window switched {(on ? "on" : "off")}: {problem ?? "ok"}");
        return problem;
    }

    public string[] WslSystems() => _wsl.Systems();
    public bool SshUsesOtherAgent() => new UserRegistry(instance).EffectiveAuthSock != instance.AgentPipePath;

    public WslResult SwitchWsl(string system, bool on)
    {
        var setup = new WslSetup(instance, _wsl);
        var r = on ? setup.SwitchOn(system) : setup.SwitchOff(system);
        log.Write($"{system} switched {(on ? "on" : "off")}: {(r.Ok ? "ok" : r.Message)}");
        return r;
    }

    public async Task<string> DiagnosisAsync()
    {
        var facts = await DoctorProbe.CollectAsync(instance, _wsl);
        return Doctor.Diagnosis(Doctor.Judge(facts), facts.Bridge);
    }

    public async Task<Check[]> OpenStepsAsync() => Doctor.OpenSteps(await DoctorProbe.CollectAsync(instance, _wsl));
    public void UseForSsh() => new Installer(instance, log.Write, _ => true).UseForSsh();

    public void OpenLog()
    {
        if (!File.Exists(instance.LogFile)) log.Write("log opened");
        using var p = Process.Start(new ProcessStartInfo(instance.LogFile) { UseShellExecute = true });
    }

    public void Copy(string text) => Clipboard.SetDataObject(text, copy: true);
}
