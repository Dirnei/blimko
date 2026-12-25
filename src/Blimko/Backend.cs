using System.Diagnostics;
using Blimko.Checks;
using Blimko.Install;
using Blimko.Link;
using Blimko.Pin;
using Blimko.Wsl;

namespace Blimko;

/// <summary>What the window can cause outside of itself. Behind an interface for the tests.</summary>
public interface IBackend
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
    Task CopyAsync(string text);
}

public sealed class Backend(Instance instance, ControlClient client, Log log, Func<string, Task> copy) : IBackend
{
    private readonly WslHost _wsl = new();

    public Task<ControlMessage> SendAsync(ControlMessage message) => client.SendAsync(message);
    public void StartBridge() => Starter.StartBridge(instance);
    public string? SetAutostart(bool on) => Registration.Of(instance).SetAutostart(on);
    public string? SetPinWindow(bool on)
    {
        var setup = PinSetup.For(instance);
        var problem = on ? setup.SwitchOn() : setup.SwitchOff();
        log.Write($"PIN window switched {(on ? "on" : "off")}: {problem ?? "ok"}");
        return problem;
    }

    public string[] WslSystems() => OperatingSystem.IsWindows() ? _wsl.Systems() : [];
    public bool SshUsesOtherAgent() => Registration.Of(instance).AuthSock != instance.AgentPipePath;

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

    public Task CopyAsync(string text) => copy(text);
}
