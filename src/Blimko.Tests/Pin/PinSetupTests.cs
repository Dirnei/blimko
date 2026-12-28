using System.Text;
using Blimko.Pin;
using Blimko.Ssh;
using Blimko;

public sealed class PinSetupTests : IDisposable
{
    private readonly Instance _instance = Instance.Named("test-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string _folder = Directory.CreateTempSubdirectory("blimko-pin-").FullName;
    private readonly string _original;
    private string? _problem;
    private bool _noDefault;
    private int _reloads;
    private readonly List<string> _tested = [];

    public PinSetupTests()
    {
        Directory.CreateDirectory(_instance.BinFolder);
        File.WriteAllText(_instance.PinExe, "");
        File.WriteAllText(_original = Path.Combine(_folder, "pinentry.exe"), "");
    }

    public void Dispose()
    {
        Directory.Delete(_folder, true);
        Directory.Delete(_instance.ProgramFolder, true);
        if (Directory.Exists(_instance.DataFolder)) Directory.Delete(_instance.DataFolder, true);
    }

    private string Conf => Path.Combine(_folder, "gpg-agent.conf");
    private Settings Settings => Settings.Load(_instance);
    private PinSetup Setup => new(_instance, () => Conf, () => _noDefault ? null : _original, p => { _tested.Add(p); return _problem; }, () => _reloads++);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("# mine\r\nenable-putty-support\r\n")]
    [InlineData("enable-putty-support\ndefault-cache-ttl 600")]
    [InlineData("pinentry-program C:\\elsewhere\\pinentry-qt.exe\n# J\u00fcrgen\n")]
    [InlineData("  pinentry-program \"C:\\a b\\p.exe\"  \r\nmax-cache-ttl 1")]
    public void Switching_on_and_off_brings_the_same_file_back(string? before)
    {
        if (before is not null) File.WriteAllText(Conf, before, Encoding.Latin1);
        Assert.False(Settings.UsePinWindow);
        Assert.Null(Setup.SwitchOn());
        Assert.Equal(_instance.PinExe, new AgentConf(Conf).Program);
        Assert.Equal((true, _original, 1), (Settings.UsePinWindow, Settings.OriginalPin, _reloads));
        Assert.Equal([_instance.PinExe], _tested);

        Assert.Null(Setup.SwitchOn()); // twice changes nothing
        Assert.Null(Setup.SwitchOff());
        Assert.Equal(before, File.Exists(Conf) ? File.ReadAllText(Conf, Encoding.Latin1) : null);
        Assert.Equal((false, null, null, 3), (Settings.UsePinWindow, Settings.OriginalPin, Settings.PinChange, _reloads));
    }

    [Fact]
    public void Program_that_was_set_before_becomes_the_fallback()
    {
        var mine = Path.Combine(_folder, "my-pinentry.exe");
        File.WriteAllText(mine, "");
        File.WriteAllText(Conf, "pinentry-program " + mine);
        Assert.Null(Setup.SwitchOn());
        Assert.Equal(mine, Settings.OriginalPin);
        Assert.Null(Setup.SwitchOn());
        Assert.Equal(mine, Settings.OriginalPin);
    }

    [Fact]
    public void Nothing_changes_when_the_self_test_fails_or_there_is_no_fallback()
    {
        File.WriteAllText(Conf, "enable-putty-support\n");
        _problem = "It did not start.";
        Assert.Contains("Blimko changed nothing. It did not start.", Setup.SwitchOn());
        (_problem, _noDefault) = (null, true);
        Assert.Contains("did not find the PIN window of GnuPG", Setup.SwitchOn());
        File.Delete(_instance.PinExe);
        Assert.Contains("missing", Setup.SwitchOn());
        Assert.Equal("enable-putty-support\n", File.ReadAllText(Conf));
        Assert.Equal((false, 0), (Settings.UsePinWindow, _reloads));
    }

    [Fact]
    public void Another_program_set_since_then_stays()
    {
        Assert.Null(Setup.SwitchOn());
        File.WriteAllText(Conf, "pinentry-program C:\\new.exe\n");
        Assert.Null(Setup.SwitchOff());
        Assert.Equal("pinentry-program C:\\new.exe\n", File.ReadAllText(Conf));
        Assert.Equal((false, 1), (Settings.UsePinWindow, _reloads));
    }

    [Fact]
    public void Removing_the_line_by_hand_is_enough()
    {
        File.WriteAllText(Conf, "enable-putty-support\n");
        Assert.Null(Setup.SwitchOn());
        File.WriteAllLines(Conf, File.ReadAllLines(Conf).Where(l => !l.StartsWith("pinentry-program")));
        Assert.Null(new AgentConf(Conf).Program);
        Assert.Null(Setup.SwitchOff());
        Assert.Equal(["enable-putty-support"], File.ReadAllLines(Conf));
    }

    [Fact]
    public void Locked_file_is_a_problem_and_the_setting_stays_off()
    {
        File.WriteAllText(Conf, "# mine\n");
        using (File.Open(Conf, FileMode.Open, FileAccess.Read, FileShare.None)) Assert.NotNull(Setup.SwitchOn());
        Assert.False(Settings.UsePinWindow);
    }

    [WindowsFact]
    public void Program_in_a_folder_with_special_letters_gets_its_short_name_or_a_clear_answer()
    {
        var special = Path.Combine(_folder, "J\u00fcrgen \u65e5");
        Directory.CreateDirectory(special);
        var s = PinSetup.ShortPath(special);
        Assert.NotNull(s); // the same path when Windows makes no short names on this drive
        Assert.True(s == special || s.All(char.IsAscii));
        Assert.True(PinSetup.IsOurs(@"C:\x\BLIMKO~1.EXE"));
        Assert.False(PinSetup.IsOurs(@"C:\x\pinentry.exe"));
        Assert.False(PinSetup.IsOurs(null));
    }

    /// <summary>Without this, a test could change the settings of the gpg-agent that is in use.</summary>
    [Fact]
    public void Test_instance_never_touches_the_usual_GnuPG_folder()
    {
        if (Environment.GetEnvironmentVariable("GNUPGHOME") is { Length: > 0 }) return;
        Assert.Contains("did not find the settings of GnuPG", PinSetup.For(_instance).SwitchOn());
        Assert.Null(PinSetup.For(_instance).SwitchOff());
    }

    [Fact]
    public void Program_that_is_no_pin_program_fails_the_self_test()
    {
        Assert.StartsWith("It did not start", PinSetup.SelfTest(_original));
        Assert.Equal("It could not open its window.", PinSetup.SelfTest(OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "where.exe") : "/bin/cat"));
    }

    /// <summary>The program may end before the test wrote its questions. That must not look like a failed start.</summary>
    [UnixFact]
    public void Program_that_ends_at_once_fails_the_self_test_the_same_way()
    {
        for (var i = 0; i < 20; i++)
            Assert.Equal("It could not open its window.", PinSetup.SelfTest("/usr/bin/true"));
    }
}
