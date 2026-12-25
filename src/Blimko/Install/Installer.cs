using System.Diagnostics;
using Blimko.Activity;
using Blimko.Link;
using Blimko.Pin;
using Blimko.Updates;
using Blimko.Wsl;

namespace Blimko.Install;

/// <summary>Asks a yes or no question. Returns null when nobody can be asked.</summary>
public delegate bool? Ask(string question);

public sealed class Installer(Instance instance, Action<string> say, Ask ask)
{
    private readonly IRegistration _registration = Registration.Of(instance);

    /// <param name="source">A folder with "bin" and "app", as the build script creates it.</param>
    public async Task<bool> InstallAsync(string source, IWslHost wsl)
    {
        var isHere = string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(source)), instance.ProgramFolder, StringComparison.OrdinalIgnoreCase);
        if (_registration.Obstacle is { } obstacle) { say(obstacle); return false; }
        if (instance.HasSetup && !isHere)
        {
            say("Blimko was installed with its setup program. Uninstall it first, or use the setup program of the other version.");
            return false;
        }
        string[] needed = [.. new[] { "blimko", "blimko-bridge", "blimko-pin" }.Select(f => Path.Combine("bin", Here.Exe(f))), .. instance.HasSetup ? Array.Empty<string>() : [Path.Combine("app", Here.Exe("BlimkoApp"))]];
        foreach (var f in needed)
            if (!File.Exists(Path.Combine(source, f)))
            {
                say($"{Path.Combine(source, f)} is missing. Run install from the complete Blimko folder.");
                return false;
            }

        var settings = Settings.Read(instance);
        if (!isHere)
            await ReplaceProgramsAsync(source, settings).ConfigureAwait(false);
        say("Installed to " + instance.ProgramFolder);

        settings = TakeOverAuthSock(settings);

        if (_registration.SetAutostart(settings.StartWithWindows) is { } problem)
        {
            say(problem);
            return false;
        }

        Starter.StartBridge(instance);
        if (await ControlClient.GetStateAsync(instance.ControlPipe, TimeSpan.FromSeconds(10)).ConfigureAwait(false) is null)
        {
            say($"The bridge did not start. The reason may be in {instance.LogFile}");
            return false;
        }
        Starter.StartApp(instance);

        foreach (var name in settings.WslSystems)
            say(new WslSetup(instance, wsl).SwitchOn(name) is { Ok: false } r ? $"{name}: {r.Message}" : $"{name} was updated.");

        say("Blimko is running. Run \"blimko doctor\" if SSH does not work.");
        return true;
    }

    /// <summary>
    /// The part of the installation that the setup program does. It asks nothing and leaves everything that takes long,
    /// or that would interrupt SSH, to the app. An existing bridge is updated by the app too.
    /// </summary>
    /// <param name="bin">The folder with the programs inside of the package.</param>
    public async Task InstallFromSetupAsync(string bin)
    {
        AppSignal.Send(instance, AppSignal.Quit); // the app of an earlier build
        for (var i = 0; i < 30 && AppSignal.IsRunning(instance); i++) await Task.Delay(100).ConfigureAwait(false);
        if (!File.Exists(instance.BridgeExe)) Copy(bin, instance.BinFolder);
        else
        {
            // Only the commands, for the start below. Nothing is interrupted by that.
            if (FileSwap.SetAside(instance.CliExe) is { } old) FileSwap.TryDelete(old);
            File.Copy(Path.Combine(bin, Path.GetFileName(instance.CliExe)), instance.CliExe);
        }
        var settings = TakeOverAuthSock(Settings.Read(instance));
        if (_registration.SetAutostart(settings.StartWithWindows) is { } problem) say(problem);
        Starter.StartBridge(instance);

        // When this returns, Velopack ends every program in its folder. So a program outside of it starts the app later.
        var setup = ProcessTable.Snapshot().Find(p => p.Id == Environment.ProcessId).Parent;
        using var p = Process.Start(new ProcessStartInfo(instance.CliExe, $"start --after {setup} {instance.Arguments}".TrimEnd())
            { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = instance.BinFolder });
    }

    /// <summary>
    /// What the setup program does in Windows, the app does when its package starts for the first time on Linux or macOS. It
    /// asks nothing, so an SSH_AUTH_SOCK that is set stays.
    /// </summary>
    /// <param name="bin">The folder with the programs inside of the package.</param>
    /// <param name="app">The package.</param>
    public async Task InstallFromPackageAsync(string bin, string app)
    {
        if (_registration.Obstacle is { } obstacle) { say(obstacle); return; }
        LinkApp(app);
        if (File.Exists(instance.BridgeExe)) return;
        Copy(bin, instance.BinFolder);
        var settings = TakeOverAuthSock(Settings.Read(instance));
        if (_registration.SetAutostart(settings.StartWithWindows) is { } problem) say(problem);
        Starter.StartBridge(instance);
        if (await ControlClient.GetStateAsync(instance.ControlPipe, TimeSpan.FromSeconds(10)).ConfigureAwait(false) is null) say("the bridge did not start");
    }

    /// <summary>Remembers where the package is. The user may have moved it.</summary>
    private void LinkApp(string app)
    {
        if (new FileInfo(instance.OwnApp).LinkTarget == app) return;
        if (Directory.Exists(instance.AppFolder)) Directory.Delete(instance.AppFolder, true);
        Here.CreateFolder(instance.ProgramFolder);
        Directory.CreateDirectory(instance.AppFolder);
        File.CreateSymbolicLink(instance.OwnApp, app);
        if (File.Exists(instance.BridgeExe)) _registration.SetAutostart(Settings.Load(instance).StartWithWindows);
    }

    /// <summary>Lets SSH use Blimko instead of the agent it uses now.</summary>
    public void UseForSsh() => TakeOverAuthSock(Settings.Read(instance));

    /// <summary>Removes the app of an earlier build after the setup program brought its own.</summary>
    public void RemoveOwnApp()
    {
        if (!instance.HasSetup || !Directory.Exists(instance.AppFolder)) return;
        try { Directory.Delete(instance.AppFolder, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { say(e.Message); } // the next start tries again
    }

    private async Task ReplaceProgramsAsync(string source, Settings settings)
    {
        Here.CreateFolder(instance.ProgramFolder);
        // Everything that can fail easily, such as a full disk, happens while the old version still runs.
        var staging = Path.Combine(instance.ProgramFolder, "new");
        var isUpdate = File.Exists(instance.BridgeExe);
        try
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            foreach (var part in new[] { "bin", "app" }) Copy(Path.Combine(source, part), Path.Combine(staging, part));
            _registration.ReleaseBridge(); // it would start the old bridge again while the files are replaced
            await Starter.StopAsync(instance).ConfigureAwait(false);
            Copy(Path.Combine(staging, "bin"), instance.BinFolder, move: true);
            Copy(Path.Combine(staging, "app"), instance.AppFolder, move: true);
        }
        catch when (isUpdate)
        {
            say("The update failed, so the version that was there is started again.");
            _registration.SetAutostart(settings.StartWithWindows);
            Starter.StartBridge(instance);
            Starter.StartApp(instance);
            throw;
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private Settings TakeOverAuthSock(Settings settings)
    {
        var now = _registration.AuthSock;
        if (now == instance.AgentPipePath)
        {
            settings.Save(instance);
            return settings;
        }
        if (OperatingSystem.IsWindows() && now == instance.OldAgentPipePath)
        {
            settings = _registration.UseForSsh(settings);
            say("Blimko's address for SSH has changed. Programs that are already open have to be restarted, terminals too.");
            return settings;
        }
        if (!string.IsNullOrEmpty(now))
        {
            var yes = ask($"SSH_AUTH_SOCK is set to {now}, so SSH uses another agent.\nLet SSH use Blimko instead? \"blimko uninstall\" brings the old value back.");
            if (yes != true)
            {
                say($"""
                    SSH_AUTH_SOCK stays as it is, so SSH does not use Blimko by itself. There are two ways to use it:
                      {(OperatingSystem.IsWindows() ? $"In one PowerShell window:  $env:SSH_AUTH_SOCK = '{instance.AgentPipePath}'" : $"In one terminal:  export SSH_AUTH_SOCK='{instance.AgentPipePath}'")}
                      For one server, in {(OperatingSystem.IsWindows() ? @".ssh\config" : "~/.ssh/config")}:  IdentityAgent {(instance.AgentPipePath.Contains(' ') ? $"\"{instance.AgentPipePath}\"" : instance.AgentPipePath)}
                    """);
                if (yes is null) say("To switch without a question, run: blimko install --replace-ssh-auth-sock");
                settings.Save(instance);
                return settings;
            }
        }
        settings = _registration.UseForSsh(settings);
        say("SSH uses Blimko now. Programs that are already open have to be restarted, terminals too.");
        return settings;
    }

    /// <param name="app">Also remove the app that the setup program installed. Not when Windows is doing that already.</param>
    public async Task<bool> UninstallAsync(IWslHost wsl, bool app = true)
    {
        var settings = Settings.Read(instance);
        var ok = true;

        foreach (var name in settings.WslSystems)
        {
            var r = new WslSetup(instance, wsl).SwitchOff(name);
            say(r.Ok ? $"Removed from {name}." : $"{name}: {r.Message}");
            ok &= r.Ok;
        }

        // First, because gpg-agent could not ask for the PIN any more without the program.
        if (PinSetup.For(instance).SwitchOff() is { } pin) { say(pin); ok = false; }

        if (_registration.SetAutostart(false) is { } problem) { say(problem); ok = false; }
        await Starter.StopAsync(instance, app).ConfigureAwait(false); // Windows runs this from the app, which must not be ended then

        if (_registration.GiveBack(settings) is { } back) say(back);
        _registration.RemoveAll();

        if (!ok)
        {
            say("The files stay, so that you can run uninstall again.");
            return false;
        }
        if (Directory.Exists(instance.DataFolder)) Directory.Delete(instance.DataFolder, true);
        if (app && instance.HasSetup)
        {
            // Finds no data folder any more, so it does not come back here.
            var r = Tool.Run(Path.Combine(instance.SetupFolder, "Update.exe"), ["--silent", "uninstall"], TimeSpan.FromSeconds(60));
            if (!r.Ok) { say("The app could not be removed. Uninstall Blimko in the Windows settings. " + r.Output); return false; }
        }
        var package = OperatingSystem.IsWindows() || new FileInfo(instance.OwnApp).LinkTarget is null ? null : instance.AppExe;
        RemovePrograms();
        say("Blimko was removed." + (package is null ? "" : $" You can delete {Package.FileOf(package)} now."));
        return true;
    }

    /// <summary>A running program cannot delete itself, so a command does the rest a moment later.</summary>
    private void RemovePrograms()
    {
        if (!Directory.Exists(instance.ProgramFolder)) return;
        try { Directory.Delete(instance.ProgramFolder, true); }
        catch (Exception e) when (OperatingSystem.IsWindows() && e is IOException or UnauthorizedAccessException)
        {
            using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                $"/d /c \"for /l %i in (1,1,10) do if exist \"{instance.ProgramFolder}\" (ping -n 2 127.0.0.1 >nul & rmdir /s /q \"{instance.ProgramFolder}\")\"")
            { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
        }
    }

    /// <summary>
    /// Makes the target the same as the source. A program that is in use, such as blimko.exe serving WSL,
    /// cannot be overwritten, but it can be renamed.
    /// </summary>
    internal static void Copy(string source, string target, bool move = false)
    {
        Directory.CreateDirectory(target);
        foreach (var left in Directory.GetFiles(target, "*.old-*", SearchOption.AllDirectories)) FileSwap.TryDelete(left);
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(target, Path.GetRelativePath(source, file));
            keep.Add(to);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            var old = FileSwap.SetAside(to);
            try
            {
                if (move) File.Move(file, to);
                else File.Copy(file, to);
            }
            catch when (old is not null)
            {
                FileSwap.TryDelete(to); // may be half a file
                File.Move(old, to);
                throw;
            }
            if (old is not null) FileSwap.TryDelete(old);
        }
        foreach (var file in Directory.GetFiles(target, "*", SearchOption.AllDirectories))
            if (!keep.Contains(file) && !file.Contains(".old-") && FileSwap.SetAside(file) is { } gone) FileSwap.TryDelete(gone);
    }
}
