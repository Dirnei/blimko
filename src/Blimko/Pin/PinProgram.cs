using Blimko.Activity;
using Blimko.Repair;

namespace Blimko.Pin;

/// <summary>gpg-agent starts this for each prompt and talks to it over standard input and output.
/// With --self-test the prompt is answered without a window and cancelled.</summary>
public static class PinProgram
{
    /// <param name="show">Makes the window.</param>
    public static int Run(string[] args, Func<Prompt, PromptText, CancellationToken, PromptAnswer> show)
    {
        var program = Environment.ProcessPath!;
        var instance = Instance.OfProgram(program);
        var test = args.Contains("--self-test");
        Action<string> log = instance is null ? _ => { } : new Log(instance.LogFile, "pin").Write;
        var agent = new ProcessTable().Find(Environment.ProcessId)?.ParentId ?? 0;
        var reason = Window(test, show, instance?.ControlPipe, () => GnuPgUse.ByOthers(agent));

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

    /// <summary>The self-test gets no window, because even one that never shows pushes the windows of others back.</summary>
    internal static PromptReason Window(bool test, Func<Prompt, PromptText, CancellationToken, PromptAnswer> show, string? controlPipe, Func<bool> othersUseGnuPg) =>
        new(test ? CancelTest : show, test ? null : controlPipe, othersUseGnuPg);

    private static PromptAnswer CancelTest(Prompt prompt, PromptText text, CancellationToken stop) =>
        OperatingSystem.IsLinux() && string.IsNullOrEmpty(Unix.Variable("DISPLAY"))
            ? throw new InvalidOperationException("There is no display.")
            : new(PromptResult.Cancelled);

    /// <summary>Blimko's window for Windows.</summary>
    /// <param name="picture">Reads an icon by its name.</param>
    public static int RunWindows(string[] args, Func<string, byte[]> picture) =>
        Run(args, new PinWindow(picture("pin-face.ico"), picture("tray-touch.ico")).Show);
}
