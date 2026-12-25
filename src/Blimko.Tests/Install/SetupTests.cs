using System.Xml.Linq;
using Blimko.Checks;
using Blimko.Install;
using Blimko.Link;
using Blimko.Pin;
using Blimko.Repair;
using Blimko.Ssh;
using Blimko.Wsl;
using Blimko;

public class TaskTests
{
    private static readonly XDocument Xml = XDocument.Parse(BridgeTask.Xml(Instance.Named("t"), @"PC\Me & You"));
    private static string Value(string name) => Xml.Descendants().Single(e => e.Name.LocalName == name).Value;

    [Theory]
    [InlineData("ExecutionTimeLimit", "PT0S")]
    [InlineData("DisallowStartIfOnBatteries", "false")]
    [InlineData("StopIfGoingOnBatteries", "false")]
    [InlineData("MultipleInstancesPolicy", "IgnoreNew")]
    [InlineData("Priority", "5")]
    [InlineData("Interval", "PT1M")]
    [InlineData("RunLevel", "LeastPrivilege")]
    [InlineData("LogonType", "InteractiveToken")]
    [InlineData("Arguments", "--instance t --task")]
    public void Setting(string name, string expected) => Assert.Equal(expected, Value(name));

    [Fact]
    public void Starts_at_sign_in_of_this_user_only()
    {
        var logon = Xml.Descendants().Single(e => e.Name.LocalName == "LogonTrigger");
        Assert.Equal(@"PC\Me & You", logon.Elements().Single(e => e.Name.LocalName == "UserId").Value);
    }
}

public sealed class RegistryTests : IDisposable
{
    private readonly Instance _instance = Instance.Named("reg-" + Guid.NewGuid().ToString("N")[..8]);
    public void Dispose() => new UserRegistry(_instance).RemoveAll();

    [Fact]
    public void Quit_counts_in_the_same_session_only()
    {
        new QuitMarker(_instance, "a").Set();
        Assert.True(new QuitMarker(_instance, "a").IsSet);
        Assert.False(new QuitMarker(_instance, "b").IsSet);
        new QuitMarker(_instance, "a").Clear();
        Assert.False(new QuitMarker(_instance, "a").IsSet);
    }

    [Fact]
    public void Session_id_is_known_and_stable()
    {
        Assert.NotEqual("unknown", QuitMarker.CurrentSession());
        Assert.Equal(QuitMarker.CurrentSession(), QuitMarker.CurrentSession());
    }

    [Fact]
    public void Variable_and_autostart_can_be_set_and_removed()
    {
        var r = new UserRegistry(_instance);
        Assert.Null(r.UserAuthSock);
        r.UserAuthSock = "x";
        Assert.Equal("x", r.EffectiveAuthSock);
        r.UserAuthSock = null;
        Assert.Null(r.UserAuthSock);
        r.AppAutostart = "y";
        Assert.Equal("y", r.AppAutostart);
    }
}

public sealed class CopyTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("blimko-test-").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void Files_in_use_are_replaced_and_old_ones_removed()
    {
        string from = Path.Combine(_dir, "from"), to = Path.Combine(_dir, "to");
        Directory.CreateDirectory(from); Directory.CreateDirectory(to);
        File.WriteAllText(Path.Combine(from, "a.exe"), "new");
        File.WriteAllText(Path.Combine(to, "a.exe"), "old");
        File.WriteAllText(Path.Combine(to, "gone.dll"), "old");
        using (new FileStream(Path.Combine(to, "a.exe"), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            Installer.Copy(from, to);
        Assert.Equal("new", File.ReadAllText(Path.Combine(to, "a.exe")));
        Installer.Copy(from, to);
        Assert.Equal(["a.exe"], Directory.GetFiles(to).Select(Path.GetFileName));
    }
}

public class ShellBlockTests
{
    private const string Body = "export X=1\n";

    [Theory]
    [InlineData("")]
    [InlineData("a\nb\n")]
    [InlineData("no line break at the end")]
    [InlineData("windows\r\nlines\r\n")]
    [InlineData("\n\n")]
    [InlineData("bytes \u00ff\u00e4\u0000\n")]
    public void Adding_and_removing_restores_every_byte(string content)
    {
        var added = ShellBlock.Add(content, Body);
        Assert.StartsWith(content, added);
        Assert.Contains("\n" + Body, added);
        Assert.Equal(content, ShellBlock.Remove(added));
    }

    [Theory]
    [InlineData("a\n")]
    [InlineData("a")]
    [InlineData(null)]
    public void Adding_twice_changes_only_the_block(string? content)
    {
        var twice = ShellBlock.Add(ShellBlock.Add(content, "old\n"), Body);
        Assert.Equal(ShellBlock.Add(content, Body), twice);
        Assert.Equal(content, ShellBlock.Remove(twice));
    }

    [Fact]
    public void Text_the_user_added_below_stays()
    {
        Assert.Equal("a\nmine\n", ShellBlock.Remove(ShellBlock.Add("a", Body) + "mine\n"));
        Assert.Equal("mine\n", ShellBlock.Remove(ShellBlock.Add(null, Body) + "mine\n"));
        Assert.Equal("a\nmine\n", ShellBlock.Remove(ShellBlock.Add(ShellBlock.Add("a\n", "old\n") + "mine\n", Body)));
    }

    [Fact]
    public void Own_setup_is_found_with_its_line()
    {
        const string own = "# export SSH_AUTH_SOCK=no\nalias a=b\nexport SSH_AUTH_SOCK=\"$HOME/.ssh/agent.sock\"\n  echo $SSH_AUTH_SOCK\n";
        var found = ShellBlock.OtherSetup(ShellBlock.Add(own, "export SSH_AUTH_SOCK=blimko\n") + "SSH_AUTH_SOCK=x\n").ToArray();
        Assert.Equal((3, "export SSH_AUTH_SOCK=\"$HOME/.ssh/agent.sock\""), found[0]);
        Assert.Equal("SSH_AUTH_SOCK=x", found[1].Text);
        Assert.Equal(2, found.Length);
    }
}

public class DoctorTests
{
    private const string Pipe = @"\\.\pipe\blimko-ssh";
    private static readonly DoctorFacts Good = new()
    {
        PipePath = Pipe, Installed = true, StartWithWindows = true, TaskExists = true, Bridge = new() { KeyPresent = true },
        SavedAuthSock = Pipe, TerminalAuthSock = Pipe, GnuPg = new(2, 2, 27), AgentConf = @"C:\g\gpg-agent.conf", PuttySupport = true,
        Keys = 1, GitInstalled = true, GitSsh = "C:/Windows/System32/OpenSSH/ssh.exe", GitHasOwnSsh = true, Touch = Touch.On,
        Wsl = [("Debian", new(true, "", []))],
    };
    private static Check Get(DoctorFacts f, string name) => Doctor.Judge(f).Single(c => c.Name == name);

    [Fact]
    public void Pin_window_is_only_mentioned_when_it_is_used()
    {
        Assert.DoesNotContain(Doctor.Judge(Good with { PinProgram = @"C:\other\pinentry.exe" }), c => c.Name == "PIN window");
        Assert.Equal(Verdict.Good, Get(Good with { UsePinWindow = true, PinProgram = @"C:\b\blimko-pin.exe" }, "PIN window").Verdict);
    }

    [Fact]
    public void Everything_is_good() => Assert.All(Doctor.Judge(Good), c => { Assert.Equal(Verdict.Good, c.Verdict); Assert.Null(c.NextStep); });

    public static TheoryData<string, DoctorFacts, Verdict, string> Bad => new()
    {
        { "Installation", Good with { Installed = false }, Verdict.Problem, "blimko install" },
        { "Installation", Good with { TaskExists = false }, Verdict.Problem, "blimko install" },
        { "Installation", Good with { StartWithWindows = false, TaskExists = false }, Verdict.Note, "Start with Windows" },
        { "Bridge", Good with { Bridge = null }, Verdict.Problem, "blimko start" },
        { "PIN window", Good with { UsePinWindow = true, PinProgram = @"C:\b\blimko-pin.exe", PinProblem = "It did not start." }, Verdict.Problem,
            "remove the line \"pinentry-program C:\\b\\blimko-pin.exe\" from C:\\g\\gpg-agent.conf and run: gpgconf --reload gpg-agent" },
        { "PIN window", Good with { UsePinWindow = false, PinProgram = @"C:\b\BLIMKO~1.EXE", PinProblem = "It did not start." }, Verdict.Problem, "blimko install" },
        { "PIN window", Good with { UsePinWindow = true, PinProgram = @"C:\other\pinentry.exe" }, Verdict.Note, "off in Blimko's settings" },
        { "PIN window", Good with { UsePinWindow = true }, Verdict.Note, "off in Blimko's settings" },
        { "SSH_AUTH_SOCK", Good with { SavedAuthSock = null }, Verdict.Problem, "--replace-ssh-auth-sock" },
        { "SSH_AUTH_SOCK", Good with { SavedAuthSock = @"\\.\pipe\other" }, Verdict.Problem, "--replace-ssh-auth-sock" },
        { "SSH_AUTH_SOCK", Good with { TerminalAuthSock = @"\\.\pipe\other" }, Verdict.Problem, "new terminal" },
        { "GnuPG", Good with { GnuPg = null }, Verdict.Problem, "gpg4win" },
        { "GnuPG", Good with { GnuPg = new(2, 0, 30) }, Verdict.Problem, "gpg4win" },
        { "gpg-agent setting", Good with { PuttySupport = false }, Verdict.Problem, @"""enable-putty-support"" to C:\g\gpg-agent.conf" },
        { "Key", Good with { Bridge = null }, Verdict.Note, "Start Blimko" },
        { "Key", Good with { Bridge = new() }, Verdict.Problem, "Plug it in" },
        { "Key", Good with { Keys = null }, Verdict.Problem, "Restart GPG agent" },
        { "Key", Good with { Keys = 0 }, Verdict.Problem, "authentication key" },
        { "Touch", Good with { Touch = Touch.Off }, Verdict.Note, "YubiKey Manager" },
        { "Touch", Good with { Touch = Touch.Unknown }, Verdict.Note, "Plug in" },
        { "Git", Good with { GitSsh = null }, Verdict.Problem, "core.sshCommand C:/Windows" },
        { "Git", Good with { GitSsh = "ssh -v" }, Verdict.Problem, "core.sshCommand" },
        { "Git", Good with { GitSsh = @"""C:\Program Files\Git\usr\bin\ssh.exe""" }, Verdict.Problem, "core.sshCommand" },
        { "Git", Good with { GitSsh = "plink -agent" }, Verdict.Note, "core.sshCommand" },
        { "WSL Debian", Good with { Wsl = [("Debian", new(false, "Lines are missing.", []))] }, Verdict.Problem, "off and on again" },
        { "WSL Debian", Good with { Wsl = [("Debian", new(true, "", ["~/.bashrc line 3: export"]))] }, Verdict.Note, "Remove those lines" },
    };

    [Theory, MemberData(nameof(Bad))]
    public void Problem_comes_with_a_next_step(string name, DoctorFacts f, Verdict verdict, string next)
    {
        var c = Get(f, name);
        Assert.Equal(verdict, c.Verdict);
        Assert.Contains(next, c.NextStep);
    }

    [Fact]
    public void Touch_off_explains_what_that_means() => Assert.Contains("without a tap", Get(Good with { Touch = Touch.Off }, "Touch").Text);

    [Fact]
    public void Git_without_an_ssh_of_its_own_is_good() => Assert.Equal(Verdict.Good, Get(Good with { GitSsh = null, GitHasOwnSsh = false }, "Git").Verdict);

    [Theory]
    [InlineData("D[0000]  00 20 90 00       . ..", Touch.Off)]
    [InlineData("S SERIALNO D27\nOK\nD[0000]  01 20 90 00", Touch.On)]
    [InlineData("D[0000]  04 20 90 00", Touch.Cached)]
    [InlineData("D[0000]  6A 88", Touch.Unknown)]
    [InlineData("ERR 100696144 No such device <SCD>", Touch.Unknown)]
    public void Touch_answers(string output, Touch expected) => Assert.Equal(expected, DoctorProbe.ParseTouch(output));

    [Fact]
    public void Version_is_read() => Assert.Equal(new Version(2, 2, 27), DoctorProbe.ParseVersion("gpgconf (GnuPG) 2.2.27\nCopyright"));

    [Fact]
    public void Commented_setting_does_not_count()
    {
        var f = Path.GetTempFileName();
        try
        {
            File.WriteAllText(f, "# enable-putty-support\n");
            Assert.False(DoctorProbe.HasPuttySupport(f));
            File.WriteAllText(f, "x\n  enable-putty-support # yes\n");
            Assert.True(DoctorProbe.HasPuttySupport(f));
            Assert.False(DoctorProbe.HasPuttySupport(f + ".none"));
        }
        finally { File.Delete(f); }
    }

    [Fact]
    public void Diagnosis_leaves_out_private_details()
    {
        var waiting = new WaitingRequest(1, true, "Git", "Debian", "secretuser", "secret.example.org");
        var state = new BridgeState { KeyPresent = true, Waiting = waiting };
        var facts = Good with { Bridge = state, SavedAuthSock = @"C:\Users\secretuser\x", PuttySupport = false, AgentConf = @"C:\Users\secretuser\gpg-agent.conf",
            GitSsh = "ssh -i C:/Users/secretuser/key", Wsl = [("Debian", new(true, "", ["~/.bashrc line 1: SSH_AUTH_SOCK=/home/secretuser/x"])), ("Ubuntu", new(false, "sh: /home/secretuser/x: not found", []))] };
        var text = Doctor.Diagnosis(Doctor.Judge(facts), state);
        Assert.DoesNotContain("secret", text);
        Assert.Contains("GnuPG: Version 2.2.27", text);
    }
}
