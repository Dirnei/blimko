using System.Net;
using System.Text;

namespace Blimko.Install;

/// <summary>What Linux and macOS have in common: SSH_AUTH_SOCK is set by the shell.</summary>
public abstract class UnixRegistration(Instance instance) : IRegistration
{
    protected static string Folder(params string[] parts) => Path.Combine([Here.Home, .. parts]);
    protected string Name => "blimko" + instance.Suffix;
    protected string[] Command(string program, params string[] arguments) => [program, .. arguments, .. instance.Arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries)];

    public abstract string? Obstacle { get; }
    public string? AuthSock => ShellFiles.Has(Here.Home, instance.ProgramFolder) ? instance.AgentPipePath : Environment.GetEnvironmentVariable(UserRegistry.AuthSock) is { Length: > 0 } now && now != instance.AgentPipePath ? now : null;

    public Settings UseForSsh(Settings settings)
    {
        settings.Save(instance);
        // Who signs in from another PC may have brought an agent along.
        ShellFiles.Add(Here.Home, instance.ProgramFolder, $"""
            if [ -z "$SSH_CONNECTION" ]; then
              export SSH_AUTH_SOCK='{instance.AgentPipePath.Replace("'", "'\\''")}'
            fi

            """);
        SetForDesktop(instance.AgentPipePath);
        return settings;
    }

    public string? GiveBack(Settings settings)
    {
        var used = ShellFiles.Has(Here.Home, instance.ProgramFolder);
        ShellFiles.Remove(Here.Home, instance.ProgramFolder); // also a line that is left without its file
        if (!used) return null;
        SetForDesktop(null);
        return "SSH_AUTH_SOCK was removed from the shell files.";
    }

    /// <summary>For programs that are not started by a shell.</summary>
    protected abstract void SetForDesktop(string? authSock);

    public abstract string? SetAutostart(bool on);
    public bool Watches => true;
    public abstract bool StartBridge();
    public abstract void ReleaseBridge();
    public abstract void RemoveAll();

    protected static void Delete(string file)
    {
        if (File.Exists(file)) File.Delete(file); // File.Delete alone fails when the folder does not exist
    }

    protected static void Write(string file, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content.Replace("\r", "")); // this source file may have Windows line breaks
    }
}

/// <summary>systemd keeps the bridge running, and the desktop starts the app.</summary>
public sealed class LinuxRegistration(Instance instance) : UnixRegistration(instance)
{
    private readonly Instance _instance = instance;
    private static string Config => Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } c ? c : Folder(".config");
    private string Unit => Path.Combine(Config, "systemd", "user", Name + ".service");
    private string Autostart => Path.Combine(Config, "autostart", Name + ".desktop");
    private string DesktopEnvironment => Path.Combine(Config, "environment.d", Name + ".conf");
    private string MenuEntry => Path.Combine(Path.GetDirectoryName(_instance.ProgramFolder)!, "applications", Name + ".desktop");
    private string Picture => Path.Combine(_instance.ProgramFolder, "blimko.svg");

    private static ToolResult Systemd(params string[] arguments) => Tool.Run("systemctl", ["--user", .. arguments]);

    public override string? Obstacle => !Systemd("show-environment").Ok ? "Blimko needs systemd, which does not run here for your user."
        : File.Exists(Path.Combine(_instance.ProgramFolder, "relay")) ? "Blimko on Windows already serves this system. Switch it off there first." : null;

    internal string UnitText => $"""
        [Unit]
        Description=Blimko's SSH bridge
        StartLimitIntervalSec=0

        [Service]
        ExecStart={string.Join(' ', Command(_instance.BridgeExe).Select(QuoteUnit))}
        Restart=always
        RestartSec=2
        # It ends with 0 when the user chose Quit.
        RestartPreventExitStatus=0

        [Install]
        WantedBy=default.target

        """;

    private static string QuoteUnit(string s) => $"\"{s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("%", "%%").Replace("$", "$$")}\"";

    internal string DesktopEntry(params string[] arguments) => $"""
        [Desktop Entry]
        Type=Application
        Name={(_instance.IsDefault ? "Blimko" : _instance.PackageId)}
        Comment=Your YubiKey for SSH
        Exec={string.Join(' ', Command(_instance.AppExe, arguments).Select(QuoteEntry))}
        Icon={Picture}
        Terminal=false
        Categories=Utility;Security;

        """;

    private static string QuoteEntry(string s)
    {
        var b = new StringBuilder("\"");
        foreach (var c in s) b.Append(c switch { '"' or '`' or '$' => "\\\\" + c, '\\' => @"\\\\", '%' => "%%", _ => c.ToString() });
        return b.Append('"').ToString();
    }

    protected override void SetForDesktop(string? authSock)
    {
        if (authSock is null) Delete(DesktopEnvironment);
        else Write(DesktopEnvironment, $"{UserRegistry.AuthSock}=\"{authSock.Replace("$", "$$")}\"\n");
    }

    public override string? SetAutostart(bool on)
    {
        Write(Unit, UnitText);
        using (var s = typeof(Registration).Assembly.GetManifestResourceStream("blimko-ready.svg")!)
        using (var f = File.Create(Picture)) s.CopyTo(f);
        Write(MenuEntry, DesktopEntry());
        if (on) Write(Autostart, DesktopEntry("--autostart"));
        else Delete(Autostart);
        Systemd("daemon-reload");
        var r = Systemd(on ? "enable" : "disable", Name + ".service");
        return r.Ok ? null : "systemd does not start Blimko: " + r.Output;
    }

    public override bool StartBridge()
    {
        if (!File.Exists(Unit)) SetAutostart(Settings.Load(_instance).StartWithWindows);
        return Systemd("start", Name + ".service").Ok;
    }

    public override void ReleaseBridge() => Systemd("stop", Name + ".service");

    public override void RemoveAll()
    {
        Systemd("disable", "--now", Name + ".service");
        foreach (var f in new[] { Unit, Autostart, DesktopEnvironment, MenuEntry }) Delete(f);
        Systemd("daemon-reload");
    }
}

/// <summary>launchd starts bridge and app.</summary>
public sealed class MacRegistration(Instance instance) : UnixRegistration(instance)
{
    private readonly Instance _instance = instance;
    private string Label(string part) => $"io.github.dirnei.{Name}.{part}";
    private static string Target => "gui/" + Unix.geteuid();
    private string AtSignIn(string part) => Folder("Library", "LaunchAgents", Label(part) + ".plist");
    /// <summary>launchd starts everything in LaunchAgents at sign-in, so the bridge has a file that is always there.</summary>
    private string BridgeFile => Path.Combine(_instance.ProgramFolder, Label("bridge") + ".plist");

    private static ToolResult Launchd(params string[] arguments) => Tool.Run("/bin/launchctl", arguments);

    public override string? Obstacle => null;

    internal string Plist(string part, string[] command, bool keep) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
          <key>Label</key><string>{Label(part)}</string>
          <key>ProgramArguments</key><array>{string.Concat(command.Select(c => $"<string>{WebUtility.HtmlEncode(c)}</string>"))}</array>
          <key>RunAtLoad</key><true/>
          <key>ProcessType</key><string>Interactive</string>
          <key>LimitLoadToSessionType</key><string>Aqua</string>
          {(keep ? "<key>KeepAlive</key><dict><key>SuccessfulExit</key><false/></dict><key>ThrottleInterval</key><integer>2</integer>" : "")}
        </dict>
        </plist>

        """;

    protected override void SetForDesktop(string? authSock)
    {
        if (authSock is null) Launchd("unsetenv", UserRegistry.AuthSock);
        else Launchd("setenv", UserRegistry.AuthSock, authSock);
    }

    /// <summary>launchd forgets it at each sign-out, so the bridge does it again when it starts.</summary>
    public void SetForDesktopAgain()
    {
        if (AuthSock == _instance.AgentPipePath) SetForDesktop(_instance.AgentPipePath);
    }

    public override string? SetAutostart(bool on)
    {
        var bridge = Plist("bridge", Command(_instance.BridgeExe), keep: true);
        Write(BridgeFile, bridge);
        if (on)
        {
            Write(AtSignIn("bridge"), bridge);
            Write(AtSignIn("app"), Plist("app", Command(_instance.AppExe, "--autostart"), keep: false));
        }
        else foreach (var part in new[] { "bridge", "app" }) Delete(AtSignIn(part));
        return null;
    }

    public override bool StartBridge()
    {
        if (!File.Exists(BridgeFile)) SetAutostart(Settings.Load(_instance).StartWithWindows);
        Launchd("bootstrap", Target, BridgeFile); // fails when launchd knows it already
        return Launchd("kickstart", $"{Target}/{Label("bridge")}").Ok;
    }

    public override void ReleaseBridge() => Launchd("bootout", $"{Target}/{Label("bridge")}");

    public override void RemoveAll()
    {
        ReleaseBridge();
        foreach (var f in new[] { BridgeFile, AtSignIn("bridge"), AtSignIn("app") }) Delete(f);
    }
}
