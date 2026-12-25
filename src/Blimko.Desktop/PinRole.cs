using Avalonia;
using Avalonia.Threading;
using Blimko.Pin;

namespace Blimko.Desktop;

/// <summary>
/// On Linux and macOS a copy of the app named "blimko-pin" is the program that gpg-agent starts for each prompt. The windows
/// need the first thread, so the talk with gpg-agent has one of its own.
/// </summary>
internal static class PinRole
{
    public static int Run(string[] args, AppBuilder app)
    {
        UseDisplayOf(args);
        using var needed = new ManualResetEventSlim();
        using var end = new CancellationTokenSource();
        var started = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var talk = Task.Factory.StartNew(() =>
        {
            try { return PinProgram.Run(args, test => (prompt, text, stop) => Ask(test, prompt, text, stop)); }
            finally { needed.Set(); end.Cancel(); }
        }, TaskCreationOptions.LongRunning);

        // Only when there is something to show, because often gpg-agent just asks for the version.
        needed.Wait();
        if (!talk.IsCompleted)
        {
            try
            {
                if (OperatingSystem.IsLinux() && string.IsNullOrEmpty(Unix.Variable("DISPLAY"))) throw new InvalidOperationException("There is no display.");
                app.Start((_, _) =>
                {
                    started.SetResult(null);
                    Dispatcher.UIThread.MainLoop(end.Token);
                }, args);
            }
            catch (Exception e) when (!started.Task.IsCompleted) { started.SetResult(e); } // the original program takes over
        }
        return talk.GetAwaiter().GetResult();

        PromptAnswer Ask(bool test, Prompt prompt, PromptText text, CancellationToken stop)
        {
            needed.Set();
            if (started.Task.GetAwaiter().GetResult() is { } problem) throw new InvalidOperationException("No window: " + problem.Message, problem);
            return Dispatcher.UIThread.InvokeAsync(() =>
            {
                var dialog = new PinDialog(prompt, text, Palette.Of(Application.Current!.PlatformSettings), hidden: test);
                if (test) dialog.Opened += (_, _) => dialog.Close();
                return dialog.AskAsync(prompt.Timeout, stop);
            }).GetAwaiter().GetResult();
        }
    }

    /// <summary>gpg-agent names the display in the arguments.</summary>
    private static void UseDisplayOf(string[] args)
    {
        if (!OperatingSystem.IsLinux() || !string.IsNullOrEmpty(Unix.Variable("DISPLAY"))) return;
        for (var i = 0; i < args.Length; i++)
        {
            var display = args[i] == "--display" && i + 1 < args.Length ? args[i + 1] : args[i].StartsWith("--display=", StringComparison.Ordinal) ? args[i][10..] : null;
            if (!string.IsNullOrEmpty(display)) { Unix.setenv("DISPLAY", display, 1); return; }
        }
    }
}
