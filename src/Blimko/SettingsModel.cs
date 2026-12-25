using Blimko.Checks;
using Blimko.Link;
using Blimko.Updates;

namespace Blimko;

/// <summary>A switch on the settings page. While a change is running it cannot be used.</summary>
public sealed class Switch(string title, string detail, bool on, Func<bool, Task<(bool Ok, string? Text)>> change) : Observable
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
    public bool On { get => _on; set { if (Set(ref _on, value)) Applied = ApplyAsync(); } }
    internal Task Applied { get; private set; } = Task.CompletedTask;

    private async Task ApplyAsync()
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

/// <summary>The settings page, and the settings that the other pages read.</summary>
public sealed class SettingsModel : Observable
{
    private static string StartName => OperatingSystem.IsWindows() ? "Start with Windows" : "Start at sign-in";
    private readonly Instance _instance;
    private readonly IBackend _backend;

    public SettingsModel(Instance instance, IBackend backend, IUpdates updates, TimeProvider time)
    {
        (_instance, _backend) = (instance, backend);
        Current = Settings.Load(instance);
        Update = new(updates, time, () => Current, SaveAsync);
        Switches =
        [
            new(StartName, "", Current.StartWithWindows, on => ChangeAsync(() => _backend.SetAutostart(on), s => s with { StartWithWindows = on })),
            new("Notify me about problems", "", Current.Notifications, on => ChangeAsync(() => null, s => s with { Notifications = on })),
            new(Switch.PinWindow, "", Current.UsePinWindow, on => ChangeAsync(() => _backend.SetPinWindow(on), s => s with { UsePinWindow = on })),
            new(Switch.LookForUpdates, "Once a day, GitHub sees your IP address", Current.LookForUpdates, on => ChangeAsync(() => null, s => s with { LookForUpdates = on })),
        ];
        RefreshSystems();
    }

    public Settings Current { get; private set; }
    /// <summary>After <see cref="Current"/> has changed.</summary>
    public event Action? Saved;

    public UpdateModel Update { get; }
    public Switch[] Switches { get; private set; }
    public IEnumerable<Switch> OwnSwitches => Switches.Where(s => !s.Wsl);
    public IEnumerable<Switch> WslSwitches => Switches.Where(s => s.Wsl);
    public bool HasWsl => WslSwitches.Any();

    /// <summary>WSL systems are installed and removed outside of Blimko.</summary>
    public void RefreshSystems()
    {
        // One that is switched on stays, so that it can be switched off after it was removed.
        var names = _backend.WslSystems().Union(Current.WslSystems).ToArray();
        if (names.SequenceEqual(WslSwitches.Select(s => s.Title))) return;
        var known = WslSwitches.ToDictionary(s => s.Title);
        Switches = [.. OwnSwitches, .. names.Select(w => known.GetValueOrDefault(w)
            ?? new Switch(w, "", Current.WslSystems.Contains(w), on => SwitchWslAsync(w, on)) { Wsl = true })];
        foreach (var changed in new[] { nameof(Switches), nameof(WslSwitches), nameof(HasWsl) }) Changed(changed);
    }

    /// <summary>After something else than this page has changed them.</summary>
    public void Reload()
    {
        Current = Settings.Load(_instance);
        Saved?.Invoke();
    }

    public async Task SaveAsync(Func<Settings, Settings> change)
    {
        Current = await Task.Run(() => Settings.Update(_instance, change)); // the commands may have changed something in the meantime
        Saved?.Invoke();
        await _backend.SendAsync(new(ControlMessage.ReloadSettings));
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
}
