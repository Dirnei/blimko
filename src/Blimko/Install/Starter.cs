using System.Diagnostics;
using Blimko.Link;

namespace Blimko.Install;

/// <summary>Starts and stops the installed bridge and app.</summary>
public static class Starter
{
    /// <summary>Starts the bridge because the user wants it, so an earlier Quit no longer counts.</summary>
    public static void StartBridge(Instance instance)
    {
        if (OperatingSystem.IsWindows()) new QuitMarker(instance, QuitMarker.CurrentSession()).Clear();
        // Through the system if possible, so that the bridge does not depend on the program that started it.
        if (Registration.Of(instance).StartBridge()) return;
        Launch(instance.BridgeExe, instance.Arguments);
    }

    public static void StartApp(Instance instance)
    {
        if (HasDesktop) Launch(instance.AppExe, ("--background " + instance.Arguments).Trim());
    }

    /// <summary>On Linux the commands can also run without one, for example through SSH.</summary>
    private static bool HasDesktop => !OperatingSystem.IsLinux() || new[] { "DISPLAY", "WAYLAND_DISPLAY" }.Any(n => Environment.GetEnvironmentVariable(n) is { Length: > 0 });

    /// <summary>Stops the bridge, and the app too unless it is the one that asks, and waits until they are gone.</summary>
    public static async Task StopAsync(Instance instance, bool app = true)
    {
        string[] programs = app ? [instance.BridgeExe, instance.SetupApp, instance.OwnApp] : [instance.BridgeExe];
        if (app) AppSignal.Send(instance, AppSignal.Quit);
        await ControlClient.SendOnceAsync(instance.ControlPipe, new(ControlMessage.Quit), TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        if (!OperatingSystem.IsWindows()) Registration.Of(instance).ReleaseBridge();
        for (var i = 0; i < 30 && Running(programs).Count > 0; i++) await Task.Delay(100).ConfigureAwait(false);
        foreach (var id in Running(programs))
        {
            try
            {
                using var p = Process.GetProcessById(id);
                p.Kill();
                p.WaitForExit(3000);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
    }

    private static List<int> Running(string[] programs)
    {
        var result = new List<int>();
        foreach (var exe in programs)
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
                using (p)
                {
                    try { if (string.Equals(p.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase) && p.Id != Environment.ProcessId) result.Add(p.Id); }
                    catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                }
        return result;
    }

    private static void Launch(string exe, string arguments)
    {
        if (!OperatingSystem.IsWindows())
        {
            // It must not end with the terminal or write into it.
            Tool.Run("/bin/sh", ["-c", "trap '' HUP; \"$@\" </dev/null >/dev/null 2>&1 &", "sh", exe, .. arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries)]);
            return;
        }
        using var p = Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) });
    }
}
