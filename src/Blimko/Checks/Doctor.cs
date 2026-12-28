using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Text;
using Blimko.Install;
using Blimko.Link;
using Blimko.Pin;
using Blimko.Repair;
using Blimko.Ssh;
using Blimko.Wsl;

namespace Blimko.Checks;

public enum Verdict { Good, Note, Problem }

/// <param name="Text">What was found.</param>
/// <param name="NextStep">What to do, for everything that is not good.</param>
/// <param name="Private">Contains names or keys, so the text is left out of a shared diagnosis.</param>
public sealed record Check(string Name, Verdict Verdict, string Text, string? NextStep = null, bool Private = false);

public enum Touch { Unknown, Off, On, Cached }

/// <summary>What doctor looks at. Collected first and judged afterwards, so the judging can be tested.</summary>
public sealed record DoctorFacts
{
    public required string PipePath { get; init; }
    public bool Installed { get; init; }
    public bool StartWithWindows { get; init; }
    public bool TaskExists { get; init; }
    public BridgeState? Bridge { get; init; }
    public string? SavedAuthSock { get; init; }
    public string? TerminalAuthSock { get; init; }
    public Version? GnuPg { get; init; }
    public string AgentConf { get; init; } = "";
    /// <summary>gpg-agent can be reached by Blimko. In Windows that needs its support for PuTTY.</summary>
    public bool SshSupport { get; init; }
    /// <summary>GnuPG has no scdaemon, which it needs for a YubiKey.</summary>
    public bool CardProgramMissing { get; init; }
    public bool UsePinWindow { get; init; }
    /// <summary>The PIN program in gpg-agent.conf, or null when there is none.</summary>
    public string? PinProgram { get; init; }
    /// <summary>What is wrong with it, if it is Blimko's.</summary>
    public string? PinProblem { get; init; }
    /// <summary>Number of keys Blimko offers, or null when it did not answer.</summary>
    public int? Keys { get; init; }
    public bool GitInstalled { get; init; }
    /// <summary>The program Git is set to use, or null when it uses its default.</summary>
    public string? GitSsh { get; init; }
    public bool GitHasOwnSsh { get; init; }
    public Touch Touch { get; init; }
    public (string System, WslResult Result)[] Wsl { get; init; } = [];
}

public static partial class Doctor
{
    private const string NewGitSsh = "Run: git config --global core.sshCommand C:/Windows/System32/OpenSSH/ssh.exe";

    public static IEnumerable<Check> Judge(DoctorFacts f)
    {
        yield return !f.Installed ? new("Installation", Verdict.Problem, "The installation of Blimko is not complete.", "Run: blimko install")
            : OperatingSystem.IsWindows() && f.StartWithWindows && !f.TaskExists ? new("Installation", Verdict.Problem, "The scheduled task that keeps Blimko running is missing.", "Run: blimko install")
            : f.StartWithWindows ? new("Installation", Verdict.Good, OperatingSystem.IsWindows() ? "Installed, and it starts with Windows." : "Installed, and it starts when you sign in.")
            : OperatingSystem.IsWindows() ? new("Installation", Verdict.Note, "Blimko does not start with Windows. It also does not restart after a crash.", "Switch on \"Start with Windows\" in Blimko's settings if you want this.")
            : new("Installation", Verdict.Note, "Blimko does not start when you sign in.", "Switch on \"Start at sign-in\" in Blimko's settings if you want this.");

        yield return f.Bridge is null
            ? new("Bridge", Verdict.Problem, "The bridge is not running. SSH cannot use your YubiKey.", "Run: blimko start")
            : new("Bridge", Verdict.Good, $"Running, version {f.Bridge.Version}.");

        if (f.SavedAuthSock != f.PipePath)
            yield return new("SSH_AUTH_SOCK", Verdict.Problem,
                f.SavedAuthSock is null ? "It is not set. SSH cannot find Blimko." : $"It is set to {f.SavedAuthSock}. SSH uses another agent.",
                "Run: blimko install --replace-ssh-auth-sock", Private: f.SavedAuthSock is not null);
        else if (f.TerminalAuthSock != f.PipePath)
            yield return new("SSH_AUTH_SOCK", Verdict.Problem, "This terminal still has an old value.", $"Open a new terminal. If this does not help, sign out of {Here.Name}. Then sign in again.");
        else
            yield return new("SSH_AUTH_SOCK", Verdict.Good, "SSH uses Blimko.");

        yield return f.GnuPg is null ? new("GnuPG", Verdict.Problem, "Blimko did not find GnuPG.", GetGnuPg("Install"))
            : f.GnuPg < new Version(2, 2) ? new("GnuPG", Verdict.Problem, $"Version {f.GnuPg} is too old.", GetGnuPg("Update"))
            : new("GnuPG", Verdict.Good, $"Version {f.GnuPg}.");

        if (f.GnuPg is not null)
            yield return !OperatingSystem.IsWindows()
                ? f.SshSupport ? new("gpg-agent setting", Verdict.Good, "Support for SSH is on.")
                    : new("gpg-agent setting", Verdict.Problem, "Support for SSH is off in gpg-agent. Blimko needs it.",
                        $"Add the line \"enable-ssh-support\" to {f.AgentConf}. Then choose \"Restart GPG agent\" in Blimko.", Private: true)
                : f.SshSupport ? new("gpg-agent setting", Verdict.Good, "Support for PuTTY is on. Blimko uses it to reach gpg-agent.")
                : new("gpg-agent setting", Verdict.Problem, "Support for PuTTY is off in gpg-agent. Blimko needs it.",
                    $"Add the line \"enable-putty-support\" to {f.AgentConf}. Then choose \"Restart GPG agent\" in Blimko.", Private: true);

        if (f.CardProgramMissing)
            yield return new("scdaemon", Verdict.Problem, "scdaemon is missing. GnuPG needs it to use a YubiKey.", GetCardProgram);

        if (PinSetup.IsOurs(f.PinProgram))
            yield return f.PinProblem is null ? new("PIN window", Verdict.Good, "Blimko asks for the PIN.")
                : new("PIN window", Verdict.Problem, "gpg-agent uses Blimko's PIN window, but the window does not work. " + f.PinProblem,
                    $"Run: blimko install. To use the old PIN window again, remove the line \"pinentry-program {f.PinProgram}\" from {f.AgentConf}. Then run: gpgconf --reload gpg-agent", Private: true);
        else if (f.UsePinWindow)
            yield return new("PIN window", Verdict.Note, "Blimko's PIN window is on, but it is not in gpg-agent.conf.", "Switch \"Use Blimko for the PIN window\" off in Blimko's settings. If you want the window, switch it on again.");

        yield return f.Bridge is null ? new("Key", Verdict.Note, "Blimko did not check this, because the bridge is not running.", "Start Blimko first.")
            : !f.Bridge.KeyPresent ? new("Key", Verdict.Problem, "The YubiKey is not plugged in.", "Plug it in.")
            : f.CardProgramMissing && f.Keys is null or 0 ? new("Key", Verdict.Note, "Blimko did not check this, because scdaemon is missing.", GetCardProgram)
            : f.Keys is null ? new("Key", Verdict.Problem, "gpg-agent does not answer.", "Choose \"Restart GPG agent\" in Blimko.")
            : f.Keys == 0 ? new("Key", Verdict.Problem, "gpg-agent has no key for SSH.", "Choose \"Restart GPG agent\" in Blimko. If this does not help, look for an authentication key with: gpg --card-status")
            : new("Key", Verdict.Good, f.Keys == 1 ? "One SSH key is available." : $"{f.Keys} SSH keys are available.");

        if (!f.CardProgramMissing) yield return f.Touch switch
        {
            Touch.Off => new("Touch", Verdict.Note, "Touch is off for SSH. After you enter the PIN, programs on this PC can use the YubiKey without a touch.",
                "To confirm each login, switch on touch for the authentication key. You can use YubiKey Manager for this."),
            Touch.On => new("Touch", Verdict.Good, "Each login needs a touch on the YubiKey."),
            Touch.Cached => new("Touch", Verdict.Good, "Logins need a touch on the YubiKey. One touch is sufficient for 15 seconds."),
            _ => new("Touch", Verdict.Note, "Blimko cannot find out if the YubiKey needs a touch.", "Plug in the YubiKey. Then try again."),
        };

        if (f.GitInstalled) yield return Git(f);

        foreach (var (system, r) in f.Wsl)
        {
            if (!r.Ok) yield return new($"WSL {system}", Verdict.Problem, r.Message == "" ? "Blimko does not work there." : r.Message, $"Switch {system} off and on again in Blimko's settings.", Private: true);
            else if (r.Warnings.Length > 0)
                yield return new($"WSL {system}", Verdict.Note, "Other lines also set SSH_AUTH_SOCK: " + string.Join("; ", r.Warnings), "If you do not need these lines, remove them.", Private: true);
            else yield return new($"WSL {system}", Verdict.Good, "Set up.");
        }
    }

    /// <summary>What the user has to install or set before SSH can work. The status page shows everything else.</summary>
    public static Check[] OpenSteps(DoctorFacts f) => [.. Judge(f).Where(c => c.Verdict == Verdict.Problem && c.Name is ("GnuPG" or "gpg-agent setting" or "Git"))];

    /// <summary>Fedora and its relatives have another name for the package than Debian and Ubuntu.</summary>
    internal static string GetCardProgram => !OperatingSystem.IsLinux() ? "Install GnuPG again."
        : File.Exists("/usr/bin/dnf") ? "Install the package gnupg2-scdaemon." : "Install the package scdaemon.";

    private static string GetGnuPg(string what) =>
        OperatingSystem.IsWindows() ? $"{(what == "Install" ? "Install" : "Install a current")} Gpg4win from https://www.gpg4win.org"
        : OperatingSystem.IsMacOS() ? $"{what} GnuPG, for example with: brew install gnupg" : $"{what} the package gnupg of your Linux system.";

    private static Check Git(DoctorFacts f)
    {
        var ssh = f.GitSsh;
        if (ssh is null)
            return f.GitHasOwnSsh
                ? new("Git", Verdict.Problem, "Git uses its own SSH program. This program cannot use Blimko.", NewGitSsh)
                : new("Git", Verdict.Good, "Git uses the SSH program of Windows.");
        if (ssh.Contains("plink", StringComparison.OrdinalIgnoreCase))
            return new("Git", Verdict.Note, "Git uses plink. Plink does not use Blimko, so Blimko cannot show or repair these logins.", NewGitSsh);
        // The bundled ssh lies in Git's own folder and understands only sockets, not pipes.
        if (GitsOwnSsh().IsMatch(ssh))
            return new("Git", Verdict.Problem, "The settings of Git name its own SSH program. This program cannot use Blimko.", NewGitSsh);
        if (f.GitHasOwnSsh && BareSsh().IsMatch(ssh))
            return new("Git", Verdict.Problem, "The settings of Git name \"ssh\", and Git finds its own SSH program first. This program cannot use Blimko.", NewGitSsh);
        return new("Git", Verdict.Good, "Git uses an SSH program that can use Blimko.");
    }

    [GeneratedRegex(@"[\\/]Git[\\/].*ssh|^/usr/bin/ssh", RegexOptions.IgnoreCase)]
    private static partial Regex GitsOwnSsh();

    [GeneratedRegex(@"^\W*ssh(\.exe)?\b", RegexOptions.IgnoreCase)]
    private static partial Regex BareSsh();

    /// <summary>The result as text for a bug report, without servers, users, serial numbers or keys.</summary>
    public static string Diagnosis(IEnumerable<Check> checks, BridgeState? bridge)
    {
        var s = new StringBuilder();
        s.AppendLine($"Blimko {Log.Version}, {Here.Name} {Environment.OSVersion.Version}");
        s.AppendLine(bridge is null ? "Bridge: not running"
            : $"Bridge: {bridge.Version}, agent {bridge.Agent}, YubiKey {(bridge.KeyPresent ? "plugged in" : "missing")}, problem: {bridge.Problem ?? "none"}");
        foreach (var c in checks)
            s.AppendLine($"[{c.Verdict}] {c.Name}: {(c.Private ? "(details left out)" : c.Text)}");
        return s.ToString();
    }
}

/// <summary>Collects the facts. Changes nothing and never causes a PIN prompt.</summary>
public static partial class DoctorProbe
{
    public static async Task<DoctorFacts> CollectAsync(Instance instance, IWslHost wsl)
    {
        var registration = Registration.Of(instance);
        var settings = Settings.Load(instance);
        var bridge = ControlClient.GetStateAsync(instance.ControlPipe, TimeSpan.FromSeconds(3));
        var bin = GnuPg.FindBin();
        var gnuPg = new GnuPg(bin, _ => { });

        // These wait for other programs, so they run at the same time.
        var systems = settings.WslSystems.Select(s => Task.Run(() => (s, new WslSetup(instance, wsl).Check(s)))).ToArray();
        var git = Task.Run(GitFacts);
        var home = Task.Run(() => gnuPg.Folder("homedir") ?? "");
        var version = Task.Run(() => ParseVersion(gnuPg.Run("gpgconf", "--version").Output));
        // Without the YubiKey, asking for keys would make the bridge repair gpg-agent.
        var keys = await bridge.ConfigureAwait(false) is not { KeyPresent: true } ? null : await CountKeysAsync(instance).ConfigureAwait(false);
        var (gitInstalled, gitSsh, ownSsh) = await git.ConfigureAwait(false);
        var conf = Path.Combine(await home.ConfigureAwait(false), "gpg-agent.conf");

        var pin = PinProgramIn(conf);
        return new()
        {
            PipePath = instance.AgentPipePath,
            Installed = File.Exists(instance.BridgeExe) && File.Exists(instance.AppExe) && File.Exists(instance.CliExe),
            StartWithWindows = settings.StartWithWindows,
            TaskExists = registration.Watches,
            Bridge = await bridge.ConfigureAwait(false),
            SavedAuthSock = registration.AuthSock,
            TerminalAuthSock = Environment.GetEnvironmentVariable(UserRegistry.AuthSock),
            GnuPg = bin is null ? null : await version.ConfigureAwait(false),
            AgentConf = conf,
            SshSupport = OperatingSystem.IsWindows() ? HasPuttySupport(conf) : bin is not null && HasSshSocket(gnuPg),
            CardProgramMissing = gnuPg.CardProgramMissing,
            UsePinWindow = settings.UsePinWindow,
            PinProgram = pin,
            PinProblem = PinSetup.IsOurs(pin) ? PinSetup.SelfTest(pin!) : null,
            Keys = keys,
            GitInstalled = gitInstalled, GitSsh = gitSsh, GitHasOwnSsh = ownSsh,
            // gpg-connect-agent would start gpg-agent, and that is a change.
            Touch = gnuPg.AgentProcess is null ? Touch.Unknown
                : ParseTouch(gnuPg.Run("gpg-connect-agent", "--hex", "scd serialno", "scd apdu 00 CA 00 D8 00", "/bye").Output),
            Wsl = await Task.WhenAll(systems).ConfigureAwait(false),
        };
    }

    internal static Version? ParseVersion(string output) =>
        VersionNumber().Match(output) is { Success: true } m ? Version.Parse(m.Value) : null;

    /// <summary>The answer to reading data object D8: the setting, 20 for the button, and 90 00 for success.</summary>
    internal static Touch ParseTouch(string output) =>
        TouchAnswer().Match(output) is not { Success: true } m ? Touch.Unknown : m.Groups[1].Value switch
        {
            "00" => Touch.Off, "01" or "02" => Touch.On, "03" or "04" => Touch.Cached, _ => Touch.Unknown,
        };

    /// <summary>The setting is not enough to look at, because systemd can offer the socket without it.</summary>
    private static bool HasSshSocket(GnuPg gnuPg) => gnuPg.AgentProcess is null || File.Exists(gnuPg.Folder("agent-ssh-socket"));

    internal static bool HasPuttySupport(string conf)
    {
        try { return File.Exists(conf) && File.ReadLines(conf).Any(l => l.Split('#')[0].Trim().TrimStart('-') == "enable-putty-support"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static string? PinProgramIn(string conf)
    {
        try { return new AgentConf(conf).Program; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static async Task<int?> CountKeysAsync(Instance instance)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await using var pipe = await UserPipe.ConnectAsync(instance.AgentPipe, 2000, timeout.Token).ConfigureAwait(false);
            await pipe.WriteAsync(new byte[] { 0, 0, 0, 1, AgentMessage.RequestIdentities }, timeout.Token).ConfigureAwait(false);
            var reply = await AgentMessage.ReadAsync(pipe, timeout.Token).ConfigureAwait(false);
            return reply is { Length: >= 9 } && reply[4] == AgentMessage.IdentitiesAnswer
                ? System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(reply.AsSpan(5)) : null;
        }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or InvalidDataException or UnauthorizedAccessException) { return null; }
    }

    private static (bool Installed, string? Ssh, bool OwnSsh) GitFacts()
    {
        if (!OperatingSystem.IsWindows()) return (false, null, false); // every Git there uses an ssh that can reach Blimko
        var path = Tool.Run("git", ["--exec-path"]);
        if (!path.Ok) return (false, null, false);
        // The same order in which Git looks.
        var ssh = NullIfEmpty(Environment.GetEnvironmentVariable("GIT_SSH_COMMAND"))
            ?? NullIfEmpty(Tool.Run("git", ["config", "--global", "--get", "core.sshCommand"]).Output)
            ?? NullIfEmpty(Tool.Run("git", ["config", "--system", "--get", "core.sshCommand"]).Output)
            ?? NullIfEmpty(Environment.GetEnvironmentVariable("GIT_SSH"));
        // <Git>/mingw64/libexec/git-core
        var root = Path.GetFullPath(Path.Combine(path.Output.Trim(), "..", "..", ".."));
        return (true, ssh, File.Exists(Path.Combine(root, "usr", "bin", "ssh.exe")));
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    [GeneratedRegex(@"\d+\.\d+\.\d+")]
    private static partial Regex VersionNumber();

    [GeneratedRegex(@"D\[0000\]\s+([0-9A-Fa-f]{2}) 20\s+90 00")]
    private static partial Regex TouchAnswer();
}
