using System.Text;
using Blimko.Activity;
using Blimko.Checks;
using Blimko.Ssh;
using Blimko.Wsl;
using Blimko;

/// <summary>
/// Uses the real WSL systems, but a home folder of its own in /tmp and a fake gpg-agent. Needs the result of
/// build.ps1 and is skipped without it.
/// </summary>
public sealed class WslFactAttribute : TheoryAttribute
{
    public static readonly string Bin = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "publish", "bin"));
    public WslFactAttribute()
    {
        if (!File.Exists(Path.Combine(Bin, "blimko-wsl"))) Skip = "Run build.ps1 first.";
        else if (new WslHost().Systems().Length == 0) Skip = "No WSL system is installed.";
    }
}

public class WslTests
{
    public static TheoryData<string> Systems => [.. new WslHost().Systems().DefaultIfEmpty("none")];

    private sealed class Setup : IAsyncDisposable
    {
        public readonly TestBridge Bridge = new();
        public readonly string Home, System;
        public readonly WslHost Host;
        public readonly WslSetup Wsl;
        public Setup(string system)
        {
            System = system;
            Home = "/tmp/blimko-home-" + Guid.NewGuid().ToString("N")[..8];
            Host = new(Home);
            Assert.True(new WslHost().Run(system, $"mkdir -m 755 {Home}").Ok);
            Directory.CreateDirectory(Bridge.Instance.BinFolder);
            foreach (var f in new[] { "blimko.exe", "blimko-wsl" }) File.Copy(Path.Combine(WslFactAttribute.Bin, f), Path.Combine(Bridge.Instance.BinFolder, f));
            Wsl = new(Bridge.Instance, Host);
        }
        public string Sh(string script)
        {
            var r = Host.Run(System, script);
            Assert.True(r.Ok, r.Output);
            return r.Output.Replace("\r", "");
        }
        /// <summary>Runs a command in a new shell that reads .bashrc, as a new terminal does.</summary>
        public string Shell(string command) => Host.Run(System, $"env -u SSH_AUTH_SOCK bash --rcfile \"$HOME/.bashrc\" -ic '{command}' 2>&1").Output;
        public string Folder => $"{Home}/.local/share/blimko{Bridge.Instance.Suffix}";
        public async ValueTask DisposeAsync()
        {
            Wsl.SwitchOff(System);
            new WslHost().Run(System, $"rm -rf {Home}");
            await Bridge.DisposeAsync();
            for (var i = 0; i < 20; i++)
                try { Directory.Delete(Bridge.Instance.ProgramFolder, true); break; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Task.Delay(100); }
        }
    }

    [WslFact, MemberData(nameof(Systems))]
    public async Task Requests_reach_the_bridge_and_name_system_and_program(string system)
    {
        await using var s = new Setup(system);
        byte[] key = [0, 0, 0, 11, .. "ssh-ed25519"u8, 0, 0, 0, 32, .. new byte[32]];
        s.Bridge.OnQuery = m => m[4] == 11 ? [0, 0, 0, (byte)(1 + 4 + 4 + key.Length + 4 + 4), 12, 0, 0, 0, 1, 0, 0, 0, (byte)key.Length, .. key, 0, 0, 0, 4, .. "test"u8] : [0, 0, 0, 1, 5];
        s.Sh("echo '# mine' > ~/.bashrc");
        Assert.Equal((true, 0), s.Wsl.SwitchOn(system) is var r ? (r.Ok, r.Warnings.Length) : default);
        Assert.True(s.Wsl.Check(system).Ok);

        Assert.Contains("ED25519", s.Shell("ssh-add -l"));
        Assert.Contains("ED25519", s.Shell("ssh-add -l")); // the helper outlives the shell that started it

        s.Shell("echo x > ~/f; ssh-add -L > ~/k.pub; ssh-keygen -Y sign -n file -f ~/k.pub ~/f");
        var e = s.Bridge.Entries.Last(e => e.Kind == EntryKind.FileSignature);
        Assert.Equal((system, "ssh-keygen"), (e.System, e.Program));
    }

    [WslFact, MemberData(nameof(Systems))]
    public async Task Works_again_after_bridge_and_helper_were_gone(string system)
    {
        await using var s = new Setup(system);
        s.Wsl.SwitchOn(system);
        Assert.DoesNotContain("Error", s.Shell("ssh-add -l"));
        s.Bridge.Bridge.Stop();
        await s.Bridge.Running;
        s.Shell("ssh-add -l"); // fails, and must not break anything
        s.Sh($"kill -9 $(cat {s.Folder}/pid)"); // as wsl --shutdown does: the socket file stays, the helper is gone
        var second = new Bridge(s.Bridge.Instance, s.Bridge.Parts, new Log(s.Bridge.Instance.LogFile, "second"), true);
        var running = Task.Run(second.RunAsync);
        var output = s.Shell("ssh-add -l");
        second.Stop();
        await running;
        Assert.DoesNotContain("Could not", output);
        Assert.DoesNotContain("Error", output);
    }

    [WslFact, MemberData(nameof(Systems))]
    public async Task Socket_and_folder_are_private(string system)
    {
        await using var s = new Setup(system);
        s.Wsl.SwitchOn(system);
        Assert.All(s.Sh($"stat -c %a {s.Folder}/agent.sock; stat -c %a {s.Folder}").Split((char)10), mode => Assert.EndsWith("00", mode)); // nothing for others
    }

    [WslFact, MemberData(nameof(Systems))]
    public async Task Switching_on_and_off_leaves_shell_files_as_they_were(string system)
    {
        await using var s = new Setup(system);
        s.Sh("""printf 'a=\344\n\r\nexport SSH_AUTH_SOCK="$HOME/.ssh/agent.sock"' > ~/.bashrc; echo 'x' > ~/.zshrc; chmod 640 ~/.zshrc; cp -p ~/.bashrc ~/b; cp -p ~/.zshrc ~/z""");
        var r = s.Wsl.SwitchOn(system);
        Assert.True(r.Ok, r.Message);
        Assert.Contains("~/.bashrc line 3: export SSH_AUTH_SOCK=", Assert.Single(r.Warnings));
        s.Sh("head -c $(stat -c %s ~/b) ~/.bashrc | cmp - ~/b"); // everything above the line is the same
        Assert.Contains("blimko", s.Shell("echo $SSH_AUTH_SOCK")); // and Blimko still wins
        s.Wsl.SwitchOn(system);
        s.Sh("[ $(grep -c blimko ~/.bashrc) = 1 ] && [ $(grep -c blimko ~/.zshrc) = 1 ]");

        Assert.True(s.Wsl.SwitchOff(system).Ok);
        s.Sh("cmp ~/.bashrc ~/b && cmp ~/.zshrc ~/z && [ $(stat -c %a ~/.zshrc) = 640 ]");
        s.Sh($"[ ! -e {s.Folder} ]");
    }

    [WslFact, MemberData(nameof(Systems))]
    public async Task Block_of_an_earlier_version_becomes_one_line(string system)
    {
        await using var s = new Setup(system);
        s.Sh($"printf 'a\\n# >>> blimko >>>\\nif [ -x \"{s.Folder}/blimko-wsl\" ]; then\\n  export SSH_AUTH_SOCK=old\\nfi\\n# <<< blimko <<<\\nb\\n' > ~/.bashrc");
        Assert.Empty(s.Wsl.SwitchOn(system).Warnings);
        s.Sh("[ $(wc -l < ~/.bashrc) = 3 ] && [ $(sed -n 2p ~/.bashrc | grep -c env.sh) = 1 ]");
        Assert.Contains("agent.sock", s.Shell("echo $SSH_AUTH_SOCK"));
        Assert.True(s.Wsl.SwitchOff(system).Ok);
        s.Sh("[ \"$(cat ~/.bashrc)\" = \"$(printf 'a\\nb')\" ]");
    }

    [WslFact, MemberData(nameof(Systems))]
    public async Task Works_when_the_home_folder_is_a_link(string system)
    {
        await using var s = new Setup(system);
        s.Sh("mkdir ~/real; ln -s ~/real ~/link");
        var linked = new WslSetup(s.Bridge.Instance, new WslHost(s.Home + "/link"));
        Assert.True(linked.SwitchOn(system).Ok);
        Assert.Contains("blimko", new WslHost(s.Home + "/link").Run(system, "env -u SSH_AUTH_SOCK bash --rcfile ~/.bashrc -ic 'echo $SSH_AUTH_SOCK' 2>&1").Output);
        linked.SwitchOff(system);
    }

    [WslFact, MemberData(nameof(Systems))]
    public async Task Failed_switch_on_leaves_nothing_behind(string system)
    {
        await using var s = new Setup(system);
        // As with home-manager: a link into a folder that cannot be written.
        s.Sh("echo x > ~/.bashrc; mkdir ~/ro; echo z > ~/ro/zshrc; ln -s ~/ro/zshrc ~/.zshrc; chmod 400 ~/ro/zshrc; chmod 500 ~/ro");
        try
        {
            Assert.False(s.Wsl.SwitchOn(system).Ok);
            s.Sh($"[ \"$(cat ~/.bashrc)\" = x ] && [ ! -e {s.Folder} ]");
        }
        finally { s.Sh("chmod 700 ~/ro"); }
    }

    [WslFact, MemberData(nameof(Systems))]
    public async Task Linked_shell_file_stays_a_link(string system)
    {
        await using var s = new Setup(system);
        s.Sh("mkdir ~/dot; echo x > ~/dot/bashrc; chmod 640 ~/dot/bashrc; ln -s dot/bashrc ~/.bashrc");
        Assert.True(s.Wsl.SwitchOn(system).Ok);
        s.Sh("[ -L ~/.bashrc ] && grep -q blimko ~/dot/bashrc && [ $(stat -c %a ~/dot/bashrc) = 640 ] && [ $(ls -A ~/dot | wc -l) = 1 ]");
    }

    [WslFact, MemberData(nameof(Systems))]
    public async Task Missing_shell_file_is_created_and_removed_again(string system)
    {
        await using var s = new Setup(system);
        s.Wsl.SwitchOn(system);
        s.Sh("[ -e ~/.bashrc ]");
        s.Wsl.SwitchOff(system);
        s.Sh("[ ! -e ~/.bashrc ]");
    }
}
