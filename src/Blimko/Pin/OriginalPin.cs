using System.Diagnostics;

namespace Blimko.Pin;

public interface IPinProgram : IDisposable
{
    Stream Input { get; }
    Stream Output { get; }
}

/// <summary>
/// The PIN program that was set before Blimko. It never outlives this process: gpg-agent ends its PIN program
/// when it gives up, and the original's window must not stay open then.
/// </summary>
public sealed unsafe class OriginalPin : IPinProgram
{
    private readonly Process _process;
    private readonly nint _job;
    private int _disposed;

    private OriginalPin(Process process)
    {
        _process = process;
        ProcessId = process.Id;
        if (!OperatingSystem.IsWindows()) return;
        Native.AllowSetForegroundWindow((uint)process.Id); // gpg gave this right to us, but its window is the one to come up
        _job = Native.CreateJobObjectW(0, 0);
        var limits = new Native.JobLimits { Flags = Native.KillOnJobClose };
        if (_job != 0 && Native.SetInformationJobObject(_job, Native.ExtendedLimits, &limits, (uint)sizeof(Native.JobLimits)))
            Native.AssignProcessToJobObject(_job, process.Handle);
    }

    public int ProcessId { get; }
    public Stream Input => _process.StandardInput.BaseStream;
    public Stream Output => _process.StandardOutput.BaseStream;

    /// <summary>The program that GnuPG uses when gpg-agent.conf names none.</summary>
    public static string? FindDefault(string? gnuPgBin) => gnuPgBin is null ? null
        : !OperatingSystem.IsWindows() ? Tool.Run(Path.Combine(gnuPgBin, "gpgconf"), ["--list-components"]).Output.Split('\n').Select(l => l.Trim().Split(':'))
            .Where(p => p is ["pinentry", _, _, ..]).Select(p => Uri.UnescapeDataString(p[2])).FirstOrDefault(File.Exists)
        : new[] { "pinentry.exe", @"..\..\Gpg4win\bin\pinentry.exe", "pinentry-basic.exe" }.Select(f => Path.GetFullPath(Path.Combine(gnuPgBin, f))).FirstOrDefault(File.Exists);

    /// <summary>Returns null when it cannot be started.</summary>
    public static OriginalPin? Start(string file, Action<string> log, params string[] args)
    {
        try
        {
            var info = new ProcessStartInfo(file) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true };
            foreach (var a in args) info.ArgumentList.Add(a);
            return Process.Start(info) is { } p ? new(p) : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            log("PIN: the original PIN program did not start: " + e.Message);
            return null;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        try { if (!_process.HasExited) _process.Kill(); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        if (_job != 0) Native.CloseHandle(_job);
        _process.Dispose();
    }
}
