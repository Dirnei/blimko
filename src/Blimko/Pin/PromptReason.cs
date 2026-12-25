using Blimko.Install;
using Blimko.Link;

namespace Blimko.Pin;

/// <summary>Finds out for the PIN window why it is there, and tells the bridge that it opened and closed.</summary>
/// <param name="show">Shows the window with these texts.</param>
/// <param name="controlPipe">The bridge's pipe, or null when Blimko is not installed around this program.</param>
/// <param name="othersUseGnuPg">See <see cref="Windows.GnuPgUse"/>.</param>
public sealed class PromptReason(Func<Prompt, PromptText, CancellationToken, PromptAnswer> show, string? controlPipe, Func<bool> othersUseGnuPg) : IPromptWindow
{
    /// <summary>The user should not have to wait for the window.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(150);

    private Task _closing = Task.CompletedTask;

    public PromptAnswer Ask(Prompt prompt, CancellationToken stop)
    {
        // A report that the previous window closed must not arrive after this one opened.
        WaitUntilReported();
        try { return show(prompt, Explain(prompt), stop); }
        finally
        {
            // gpg-agent should not have to wait for the bridge.
            if (controlPipe is not null) _closing = Task.Run(() => ControlClient.PromptClosedAsync(controlPipe, Limit, Environment.ProcessId));
        }
    }

    public void WaitUntilReported() => _closing.Wait(2 * Limit);

    private PromptText Explain(Prompt prompt)
    {
        var others = Task.Run(() =>
        {
            try { return othersUseGnuPg(); }
            catch (Exception) { return true; } // not known, so nothing is certain
        });
        var requests = controlPipe is null ? null : ControlClient.OpenRequestsAsync(controlPipe, Limit, Environment.ProcessId).GetAwaiter().GetResult();
        return PromptText.From(prompt, requests, !others.Wait(Limit) || others.Result);
    }
}
