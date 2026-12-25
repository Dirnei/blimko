using System.Xml.Linq;
using Blimko.Activity;
using Blimko.Install;
using Blimko.Pin;
using Blimko.Repair;
using Blimko;

public sealed class UnixTests : IDisposable
{
    private readonly Instance _instance = Instance.Named("unix-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string _folder = Directory.CreateTempSubdirectory("blimko-unix-").FullName;
    public void Dispose()
    {
        Directory.Delete(_folder, true);
        if (!OperatingSystem.IsWindows() && Directory.Exists(_instance.ProgramFolder)) Directory.Delete(_instance.ProgramFolder, true);
    }

    [Fact]
    public void Shell_files_come_back_exactly()
    {
        string usual = Path.Combine(_folder, OperatingSystem.IsMacOS() ? ".zshrc" : ".bashrc"), other = Path.Combine(_folder, OperatingSystem.IsMacOS() ? ".bashrc" : ".zshrc");
        File.WriteAllText(other, "alias x=y"); // no line break at the end
        var own = Path.Combine(_folder, "Application Support", "Blimko");
        ShellFiles.Add(_folder, own, "export A='b'\n");
        ShellFiles.Add(_folder, own, "export A='c'\n");
        Assert.True(ShellFiles.Has(_folder, own));
        Assert.False(ShellFiles.Has(_folder, own + "-t"));
        Assert.Equal("export A='c'\n", File.ReadAllText(Path.Combine(own, "env.sh")));
        Assert.Contains(". \"$HOME/Application Support/Blimko/env.sh\"", File.ReadAllText(other));
        ShellFiles.Remove(_folder, own);
        Assert.False(File.Exists(Path.Combine(own, "env.sh")));
        Assert.False(File.Exists(usual)); // it did not exist before
        Assert.Equal("alias x=y", File.ReadAllText(other));
    }

    [UnixFact]
    public void Shell_file_that_is_a_link_stays_one()
    {
        string real = Path.Combine(_folder, "dotfiles"), link = Path.Combine(_folder, OperatingSystem.IsMacOS() ? ".zshrc" : ".bashrc");
        File.WriteAllText(real, "a\n");
        File.SetUnixFileMode(real, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.CreateSymbolicLink(link, real);
        ShellFiles.Add(_folder, Path.Combine(_folder, "blimko"), "b\n");
        Assert.Contains("$HOME/blimko/env.sh", File.ReadAllText(real));
        Assert.Equal(real, new FileInfo(link).LinkTarget);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(real));
    }

    [Fact]
    public void Launchd_gets_valid_files_that_keep_the_bridge_running()
    {
        var mac = new MacRegistration(_instance);
        var keep = XDocument.Parse(mac.Plist("bridge", ["/Users/a & b/<x>/blimko-bridge", "--instance", "t"], keep: true)).Root!.Element("dict")!;
        Assert.Equal(["/Users/a & b/<x>/blimko-bridge", "--instance", "t"], keep.Element("array")!.Elements().Select(e => e.Value));
        Assert.Contains(keep.Elements("key"), k => k.Value == "KeepAlive");
        Assert.DoesNotContain("KeepAlive", mac.Plist("app", ["x"], keep: false));
    }

    [UnixFact]
    public void Systemd_and_the_desktop_get_quoted_paths()
    {
        var linux = new LinuxRegistration(_instance);
        Assert.Contains($"ExecStart=\"{_instance.BridgeExe}\" \"--instance\" \"{_instance.Suffix[1..]}\"", linux.UnitText);
        Assert.Contains("RestartPreventExitStatus=0", linux.UnitText);
        Assert.Contains($"Exec=\"{_instance.AppExe}\" \"--autostart\" ", linux.DesktopEntry("--autostart"));
    }

    [UnixFact]
    public void Second_app_reaches_the_first_one()
    {
        var heard = new System.Collections.Concurrent.BlockingCollection<string>();
        Assert.False(AppSignal.Send(_instance, AppSignal.Show));
        using (var first = AppSignal.Claim(_instance)!)
        {
            Assert.Null(AppSignal.Claim(_instance));
            Assert.True(AppSignal.Send(_instance, AppSignal.Show)); // also before it listens
            first.Listen(heard.Add);
            Assert.True(AppSignal.Send(_instance, AppSignal.Quit));
            Assert.True(heard.TryTake(out var a, 5000) && heard.TryTake(out var b, 5000) && new[] { a, b }.Order().SequenceEqual(["quit", "show"]));
            Assert.True(AppSignal.IsRunning(_instance));
        }
        Assert.False(AppSignal.IsRunning(_instance));
        using var next = AppSignal.Claim(_instance);
        Assert.NotNull(next);
    }

    /// <summary>A signal that comes while the app quits must not leave a socket that still answers.</summary>
    [UnixFact]
    public void App_that_quits_does_not_answer_any_more()
    {
        for (var i = 0; i < 200; i++)
        {
            using (var app = AppSignal.Claim(_instance)!)
            {
                app.Listen(_ => { });
                Assert.True(AppSignal.IsRunning(_instance));
            }
            Assert.False(AppSignal.IsRunning(_instance), $"Still answers after {i} times.");
        }
    }

    [UnixFact]
    public async Task Socket_left_by_a_killed_bridge_is_replaced_and_only_for_the_user()
    {
        Here.CreateFolder(Path.GetDirectoryName(_instance.AgentPipe)!);
        using (var left = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.Unix, System.Net.Sockets.SocketType.Stream, 0))
            left.Bind(new System.Net.Sockets.UnixDomainSocketEndPoint(_instance.AgentPipe));
        File.WriteAllText(_instance.AgentPipe + ".lock", "");
        await using var bridge = new TestBridge(before: i =>
        {
            Here.CreateFolder(Path.GetDirectoryName(i.AgentPipe)!);
            File.WriteAllText(i.AgentPipe, "left over");
        });
        await using var c = bridge.Connect();
        Assert.Equal(TestBridge.OneKey, await TestBridge.Ask(c, TestBridge.List));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(bridge.Instance.ProgramFolder));
        Assert.Equal(Environment.ProcessId, Unix.ClientOf(c.SafePipeHandle)); // both ends are this process
    }

    [Fact]
    public void Programs_have_a_parent_and_a_command_line()
    {
        var me = new ProcessTable().Find(Environment.ProcessId)!;
        Assert.Equal(ProcessTable.NameOf(Environment.ProcessId), me.Name);
        Assert.NotEmpty(me.CommandLine!);
        Assert.NotNull(new ProcessTable().Find(me.ParentId));
        Assert.Null(new ProcessTable().Find(int.MaxValue));
        Assert.Equal(Environment.ProcessPath, me.File, ignoreCase: true);
    }

    [UnixFact]
    public void YubiKey_is_found_by_its_manufacturer()
    {
        void Device(string name, string vendor) { Directory.CreateDirectory(Path.Combine(_folder, name)); File.WriteAllText(Path.Combine(_folder, name, "idVendor"), vendor + "\n"); }
        Device("1-1", "046d");
        Directory.CreateDirectory(Path.Combine(_folder, "1-1:1.0")); // a part of a device has none
        Assert.False(ReaderWatch.IsKeyPresent(_folder));
        Device("2-1", "1050");
        Assert.True(ReaderWatch.IsKeyPresent(_folder));
        Assert.False(ReaderWatch.IsKeyPresent(Path.Combine(_folder, "missing")));
    }

    [Theory]
    [InlineData(false, "S.gpg-agent.ssh")]
    [InlineData(true, "S.gpg-agent.ssh", "S.gpg-agent.ssh")]
    [InlineData(true, "S.gpg-agent")]
    [InlineData(true, "S.gpg-agent.extra", "S.gpg-agent.ssh")]
    [InlineData(false, "S.scdaemon")]
    [InlineData(false)]
    public void Others_that_use_gpg_agent_are_seen(bool expected, params string[] connected) => Assert.Equal(expected, GnuPgUse.LinuxHasClient(
    [
        "Num       RefCount Protocol Flags    Type St Inode Path",
        "0000000000000000: 00000002 00000000 00010000 0001 01 1234 /run/user/1000/gnupg/S.gpg-agent", // only listens
        "0000000000000000: 00000003 00000000 00000000 0001 03 1235",
        "0000000000000000: 00000003 00000000 00000000 0001 03 1236 /run/user/1001/gnupg/S.gpg-agent",
        .. connected.Select(s => "0000000000000000: 00000003 00000000 00000000 0001 03 1237 /run/user/1000/gnupg/" + s),
    ], "/run/user/1000/gnupg"));
}
