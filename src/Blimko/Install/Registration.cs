namespace Blimko.Install;

/// <summary>What Blimko sets up in the user's account: the start at sign-in and SSH_AUTH_SOCK.</summary>
public interface IRegistration
{
    /// <summary>Why Blimko cannot be installed here, or null.</summary>
    string? Obstacle { get; }

    /// <summary>The SSH_AUTH_SOCK that new programs get.</summary>
    string? AuthSock { get; }

    /// <summary>Lets SSH use Blimko. What is needed to undo it is saved in the settings before.</summary>
    Settings UseForSsh(Settings settings);

    /// <summary>Undoes that. Returns what to tell the user, or null when SSH did not use Blimko.</summary>
    string? GiveBack(Settings settings);

    /// <summary>Starts bridge and app at sign-in, or not any more. Returns the problem, or null.</summary>
    string? SetAutostart(bool on);

    /// <summary>Whether the system starts the bridge again after a crash.</summary>
    bool Watches { get; }

    /// <summary>Lets the system start the bridge, so that it does not depend on this program. Returns false when it cannot.</summary>
    bool StartBridge();

    /// <summary>The system does not start the bridge again until <see cref="SetAutostart"/> or <see cref="StartBridge"/>.</summary>
    void ReleaseBridge();

    void RemoveAll();
}

public static class Registration
{
    public static IRegistration Of(Instance instance) =>
        OperatingSystem.IsWindows() ? new WindowsRegistration(instance) : OperatingSystem.IsMacOS() ? new MacRegistration(instance) : new LinuxRegistration(instance);
}
