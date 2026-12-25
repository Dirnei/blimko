using System.Diagnostics;
using System.Text;
using Blimko.Ssh;

namespace Blimko;

public sealed record ToolResult(int ExitCode, string Output)
{
    public bool Ok => ExitCode == 0;
}

/// <summary>Runs a command line program without a window.</summary>
public static class Tool
{
    /// <summary>Never throws; a program that cannot be started or takes too long has the exit code -1.</summary>
    public static ToolResult Run(string file, IEnumerable<string> args, TimeSpan? timeout = null, byte[]? input = null, Encoding? encoding = null,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        try
        {
            var info = new ProcessStartInfo(file)
            {
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = encoding ?? Encoding.UTF8, StandardErrorEncoding = encoding ?? Encoding.UTF8,
            };
            foreach (var a in args) info.ArgumentList.Add(a);
            foreach (var (k, v) in environment ?? new Dictionary<string, string>()) info.Environment[k] = v;
            using var p = Process.Start(info)!;
            // Read by events: a program such as gpgconf leaves gpg-agent behind, which keeps the pipes open.
            var output = new StringBuilder();
            void Add(object _, DataReceivedEventArgs e) { if (e.Data is { } line) lock (output) output.AppendLine(line); }
            p.OutputDataReceived += Add;
            p.ErrorDataReceived += Add;
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            // On the side, because a program that hangs does not read, and then the write never ends.
            var stdin = p.StandardInput;
            _ = Task.Run(() =>
            {
                try
                {
                    if (input is not null) stdin.BaseStream.Write(input);
                    stdin.Close();
                }
                catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { } // the program did not want it all
            });
            if (!p.WaitForExit(timeout ?? TimeSpan.FromSeconds(15)))
            {
                p.Kill();
                return new(-1, $"{Path.GetFileName(file)} did not finish in time.");
            }
            p.WaitForExit(TimeSpan.FromMilliseconds(100));
            Task.WaitAny(Task.Run(p.WaitForExit), Task.Delay(500)); // the rest of the output, if it ends at all
            lock (output) return new(p.ExitCode, output.ToString().Trim());
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return new(-1, e.Message);
        }
    }
}
