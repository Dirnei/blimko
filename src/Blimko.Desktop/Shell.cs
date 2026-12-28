using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Blimko.Checks;
using Blimko.Install;
using Blimko.Link;
using Blimko.Pin;
using Blimko.Repair;
using Blimko.Ssh;
using Blimko.Updates;
using Blimko.Wsl;

namespace Blimko.Desktop;

/// <summary>Holds the tray icon, the window and the connection to the bridge together.</summary>
internal sealed class Shell : IDisposable
{
    private readonly Action _quit;
    private readonly Instance _instance;
    private readonly ControlClient _client;
    private readonly MainModel _model;
    private readonly Tray _tray;
    private readonly Notifier _notifier;
    private readonly Log _log;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(10) };
    private MainWindow? _window;

    public Shell(Action quit, Instance instance, Log log)
    {
        (_quit, _instance) = (quit, instance);
        _client = new(instance.ControlPipe);
        _model = new(instance, new Backend(instance, _client, log, CopyAsync), new AppUpdates(instance, quit, log));
        _log = log;
        _tray = OperatingSystem.IsWindows() ? new TrayIcon() : new SystemTray();
        _notifier = new((title, text) => _tray.Notify(title, text));
        _tray.Open += ShowStatus;
        _tray.OpenActivity += () => Show(1);
        _tray.OpenSettings += () => Show(2);
        _tray.OpenUpdate += OpenUpdate;
        _tray.Repair += () => _ = _model.Status.RunAsync(UserAction.Repair);
        _tray.Quit += Quit;
        _model.Status.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(StatusModel.View)) _tray.Update(_model.Status.View); };
        _tray.Update(_model.Status.View);

        _client.Received += m => Dispatcher.UIThread.Post(() =>
        {
            _model.Receive(m);
            if (m.Bridge is { } state) _notifier.Update(state, _model.Settings.Current.Notifications);
        });
        _client.Disconnected += () => Dispatcher.UIThread.Post(_model.Status.Disconnected);
        _client.Incompatible += () => Dispatcher.UIThread.Post(_model.Status.Incompatible);
    }

    public void Start(bool byUser)
    {
        _client.Start();
        if (OperatingSystem.IsLinux()) _ = Task.Run(() => new GnuPg(GnuPg.FindBin(), _log.Write).UseThisDesktop());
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
        var package = OperatingSystem.IsWindows() ? null : Package.This;
        if (_updating || package is null && Instance.OfSetupApp(Environment.ProcessPath!) != _instance) return;
        _updating = true;
        try
        {
            var result = await Task.Run(async () =>
            {
                var installer = new Installer(_instance, _log.Write, _ => null);
                if (package is null) installer.RemoveOwnApp();
                else await installer.InstallFromPackageAsync(SetupHooks.Programs, package);
                return await new ProgramUpdate(_instance, SetupHooks.Programs, _log.Write, new WslHost()).RunAsync();
            });
            if (result == _told) return;
            _told = result;
            if (result == ProgramUpdateResult.Done) _tray.Notify("Blimko is updated", "Version " + Log.Version);
            if (result == ProgramUpdateResult.Postponed) _tray.Notify("Update postponed", "A login is still open.");
            if (result == ProgramUpdateResult.Undone) _tray.Notify("The new bridge did not start", "The previous bridge runs again.");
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
        _ = _model.Status.RunAsync(UserAction.ShowUpdate);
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
        _ = _model.Status.RefreshStepsAsync();
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private Task CopyAsync(string text) => _window?.Clipboard?.SetTextAsync(text) ?? Task.CompletedTask;

    private async void Quit()
    {
        // Also without a bridge, so that the scheduled task does not start one again.
        if (OperatingSystem.IsWindows()) new QuitMarker(_instance, QuitMarker.CurrentSession()).Set();
        await _client.SendAsync(new(ControlMessage.Quit), TimeSpan.FromSeconds(3));
        _quit();
    }

    public void Dispose()
    {
        _timer.Stop();
        _tray.Dispose();
        _window?.Close();
        _client.DisposeAsync().AsTask().Wait(1000);
    }
}
