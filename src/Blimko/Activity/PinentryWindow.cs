using System.Diagnostics;

namespace Blimko.Activity;

/// <summary>pinentry, or Blimko's own program in its place, shows gpg-agent's PIN window. It only runs while the window is open.</summary>
public sealed class PinentryWindow : IPinWindow
{
    private static bool IsPinProgram(string name) =>
        name.StartsWith("pinentry", StringComparison.OrdinalIgnoreCase) || name.StartsWith(PinWindows.Program, StringComparison.OrdinalIgnoreCase);

    public int? Find()
    {
        var all = ProcessTable.Snapshot();
        foreach (var p in all.Where(p => IsPinProgram(p.Name)))
        {
            // Some versions of pinentry start another one, so gpg-agent may be its grandparent.
            var parent = p.Parent;
            for (var depth = 0; depth < 3; depth++)
            {
                var found = all.Find(x => x.Id == parent);
                if (found.Name is null) break;
                if (found.Name.StartsWith("gpg-agent", StringComparison.OrdinalIgnoreCase)) return p.Id;
                parent = found.Parent;
            }
        }
        return null;
    }

    public void Close(int process)
    {
        try
        {
            using var p = Process.GetProcessById(process);
            if (IsPinProgram(p.ProcessName)) p.Kill(); // Blimko's takes the original one, if that is open, with it
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { } // already closed
    }
}
