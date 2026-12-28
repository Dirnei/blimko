using Blimko.Link;
using Blimko.Repair;

namespace Blimko.Checks;

/// <summary>Decides when to notify: once when a problem begins, and not again until it was solved.</summary>
public sealed class Notifier(Action<string, string> show)
{
    private bool _known;

    /// <param name="state">The new state, or null while the bridge is gone, which does not end a problem.</param>
    public void Update(BridgeState? state, bool enabled)
    {
        if (state is null || state.Repairing is not null) return;
        if (state.Problem is null) { _known = false; return; }
        if (_known) return;
        _known = true;
        if (!enabled) return;
        if (state.Problem == Repairer.NoCardProgram) show("scdaemon is missing", Doctor.GetCardProgram);
        else show(state.KeyPresent ? "SSH cannot use your YubiKey" : "Your YubiKey is missing",
            state.KeyPresent ? "The automatic repair did not help. Open Blimko to fix it." : "A program could not use it for SSH. Plug it in. Then try again.");
    }
}
