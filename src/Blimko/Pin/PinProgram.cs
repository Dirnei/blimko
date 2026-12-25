using System.Reflection;
using Blimko.Activity;
using Blimko.Repair;

namespace Blimko.Pin;

/// <summary>gpg-agent starts this for each prompt and talks to it over standard input and output.
/// With --self-test the window opens far outside the screen and cancels itself.</summary>
public static class PinProgram
{
    public static int Run(string[] args, Func<string, byte[]> picture)
    {
        var program = Environment.ProcessPath!;
        var instance = Instance.OfProgram(program);
        var test = args.Contains("--self-test");
        Action<string> log = instance is null ? _ => { } : new Log(instance.LogFile, "pin").Write;
        var agent = new ProcessTable().Find(Environment.ProcessId)?.ParentId ?? 0;

        PinWindow? window = null;
        window = new PinWindow(picture("pin-face.ico"), picture("tray-touch.ico")) { Hidden = test, Ready = w => { if (test) window!.Cancel(); } };
        var reason = new PromptReason(window.Show, test ? null : instance?.ControlPipe, () => GnuPgUse.ByOthers(agent));

        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        try { new PinSession(input, output, reason, test ? () => null : StartOriginal, log).Run(); }
        catch (IOException) { } // gpg-agent is gone
        reason.WaitUntilReported();
        return 0;

        IPinProgram? StartOriginal()
        {
            var saved = instance is null ? null : Settings.Load(instance).OriginalPin;
            var original = saved is not null && File.Exists(saved) && !string.Equals(Path.GetFileName(saved), Path.GetFileName(program), StringComparison.OrdinalIgnoreCase)
                ? saved : OriginalPin.FindDefault(GnuPg.FindBin());
            return original is null ? null : OriginalPin.Start(original, log, args);
        }
    }
}
