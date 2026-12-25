using Blimko.Activity;
using Blimko.Repair;

namespace Blimko.Pin;

/// <summary>gpg-agent starts this for each prompt and talks to it over standard input and output.
/// With --self-test the window opens far outside the screen and cancels itself.</summary>
public static class PinProgram
{
    /// <param name="show">Makes the window. The value says whether it is only for the self-test.</param>
    public static int Run(string[] args, Func<bool, Func<Prompt, PromptText, CancellationToken, PromptAnswer>> show)
    {
        var program = Environment.ProcessPath!;
        var instance = Instance.OfProgram(program);
        var test = args.Contains("--self-test");
        Action<string> log = instance is null ? _ => { } : new Log(instance.LogFile, "pin").Write;
        var agent = new ProcessTable().Find(Environment.ProcessId)?.ParentId ?? 0;
        var reason = new PromptReason(show(test), test ? null : instance?.ControlPipe, () => GnuPgUse.ByOthers(agent));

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

    /// <summary>Blimko's window for Windows.</summary>
    /// <param name="picture">Reads an icon by its name.</param>
    public static int RunWindows(string[] args, Func<string, byte[]> picture) => Run(args, test =>
    {
        PinWindow? window = null;
        window = new PinWindow(picture("pin-face.ico"), picture("tray-touch.ico")) { Hidden = test, Ready = _ => { if (test) window!.Cancel(); } };
        return window.Show;
    });
}
