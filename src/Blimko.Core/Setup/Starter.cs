using System.Diagnostics;
using Blimko.Core.Control;
using Blimko.Core.Windows;

namespace Blimko.Core.Setup;

/// <summary>Starts and stops the installed bridge and app.</summary>
public static class Starter
{
    /// <summary>Starts the bridge because the user wants it, so an earlier Quit no longer counts.</summary>
    public static void StartBridge(Instance instance)
    {
        new QuitMarker(instance, QuitMarker.CurrentSession()).Clear();
        // Through the task if there is one, so that the bridge does not depend on the program that started it.
        if (BridgeTask.Exists(instance) && BridgeTask.Run(instance).Ok) return;
        Launch(instance.BridgeExe, instance.Arguments);
    }

    public static void StartApp(Instance instance) => Launch(instance.AppExe, ("--background " + instance.Arguments).Trim());

    /// <summary>Stops the bridge, and the app too unless it is the one that asks, and waits until they are gone.</summary>
    public static async Task StopAsync(Instance instance, bool app = true)
    {
        string[] programs = app ? [instance.BridgeExe, instance.SetupApp, instance.OwnApp] : [instance.BridgeExe];
        if (app) AppSignal.Send(instance, AppSignal.Quit);
        await ControlClient.SendOnceAsync(instance.ControlPipe, new(ControlMessage.Quit), TimeSpan.FromSeconds(5)).ConfigureAwait(false);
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
        using var p = Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) });
    }
}
