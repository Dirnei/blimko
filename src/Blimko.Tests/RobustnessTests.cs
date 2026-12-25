using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Blimko.Activity;
using Blimko.Checks;
using Blimko.Install;
using Blimko.Link;
using Blimko.Ssh;
using Blimko.Wsl;
using Blimko;

public class UserPipeTests
{
    private static readonly SecurityIdentifier Me = new("S-1-5-21-1-2-3-1001");

    [WindowsTheory]
    [InlineData("S-1-5-21-1-2-3-1001", true)]
    [InlineData("S-1-5-32-544", true)] // our own bridge, started as administrator
    [InlineData("S-1-5-21-1-2-3-1002", false)]
    [InlineData("S-1-1-0", false)]
    public void Only_a_pipe_of_the_same_user_is_trusted(string owner, bool expected) =>
        Assert.Equal(expected, UserPipe.IsTrusted(new SecurityIdentifier(owner), Me));

    [WindowsFact]
    public void Pipe_without_an_owner_is_not_trusted() => Assert.False(UserPipe.IsTrusted(null, Me));
}

public sealed class SettingsTests : IDisposable
{
    private readonly Instance _instance = Instance.Named("set-" + Guid.NewGuid().ToString("N")[..8]);
    public void Dispose()
    {
        if (Directory.Exists(_instance.DataFolder)) Directory.Delete(_instance.DataFolder, true);
        if (Directory.Exists(_instance.ProgramFolder)) Directory.Delete(_instance.ProgramFolder, true);
    }

    [Fact]
    public void Settings_that_an_older_version_did_not_know_get_their_defaults()
    {
        Directory.CreateDirectory(_instance.DataFolder);
        File.WriteAllText(_instance.SettingsFile, """{"notifications":false}""");
        var s = Settings.Read(_instance);
        Assert.Equal((false, true, true, 0), (s.Notifications, s.StartWithWindows, s.LookForUpdates, s.WslSystems.Length));
    }

    [Fact]
    public void Change_while_the_file_is_locked_loses_nothing()
    {
        new Settings { PreviousAuthSock = "old", WslSystems = ["Debian"] }.Save(_instance);
        using (new FileStream(_instance.SettingsFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.ThrowsAny<IOException>(() => Settings.Update(_instance, s => s with { Notifications = false }));
        var s = Settings.Load(_instance);
        Assert.Equal(("old", "Debian", true), (s.PreviousAuthSock, s.WslSystems.Single(), s.Notifications));
        Assert.False(Settings.Update(_instance, s => s with { Notifications = false }).Notifications);
        Assert.Equal("old", Settings.Load(_instance).PreviousAuthSock);
    }

    [Fact]
    public void Short_lock_is_waited_for()
    {
        new Settings { PreviousAuthSock = "old" }.Save(_instance);
        var file = new FileStream(_instance.SettingsFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        new Thread(() => { Thread.Sleep(200); file.Dispose(); }).Start(); // its own thread, because the pool may be busy
        Assert.Equal("old", Settings.Update(_instance, s => s with { Notifications = false }).PreviousAuthSock);
    }

    [Fact]
    public void Broken_file_is_kept_as_a_copy()
    {
        Directory.CreateDirectory(_instance.DataFolder);
        File.WriteAllText(_instance.SettingsFile, "{broken");
        Settings.Update(_instance, s => s with { Notifications = false });
        Assert.Equal("{broken", File.ReadAllText(_instance.SettingsFile + ".broken"));
        Assert.False(Settings.Load(_instance).Notifications);
    }

    [WindowsFact]
    public void Variable_comes_back_with_its_kind()
    {
        var r = new UserRegistry(_instance);
        try
        {
            r.SetUserAuthSock(@"%USERPROFILE%\agent.sock", expands: true);
            Assert.Equal((@"%USERPROFILE%\agent.sock", true), (r.UserAuthSock, r.UserAuthSockExpands));
            r.SetUserAuthSock("x", expands: false);
            Assert.False(r.UserAuthSockExpands);
        }
        finally { r.RemoveAll(); }
    }
}

public sealed class FailureTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("blimko-test-").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void Program_that_does_not_read_its_input_ends_with_the_timeout()
    {
        var t = Stopwatch.StartNew();
        var r = Tool.Run(Path.Combine(Environment.SystemDirectory, "ping.exe"), ["-n", "30", "127.0.0.1"], TimeSpan.FromSeconds(1), new byte[4 << 20]);
        Assert.False(r.Ok);
        Assert.True(t.Elapsed < TimeSpan.FromSeconds(10), t.Elapsed.ToString());
    }

    [Fact]
    public void Failed_copy_keeps_the_old_file()
    {
        string from = Path.Combine(_dir, "from"), to = Path.Combine(_dir, "to");
        Directory.CreateDirectory(from); Directory.CreateDirectory(to);
        File.WriteAllText(Path.Combine(from, "a.exe"), "new");
        File.WriteAllText(Path.Combine(to, "a.exe"), "old");
        using (new FileStream(Path.Combine(from, "a.exe"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => Installer.Copy(from, to));
        Assert.Equal("old", File.ReadAllText(Path.Combine(to, "a.exe")));
    }

    private sealed class NoWsl : IWslHost
    {
        public string[] Systems() => [];
        public ToolResult Run(string system, string script, byte[]? input = null) => new(1, "");
    }

    [Fact]
    public async Task Doctor_without_a_key_does_not_restart_the_agent()
    {
        await using var b = new TestBridge(key: false) { CardOk = false };
        b.OnQuery = _ => [0, 0, 0, 5, 12, 0, 0, 0, 0];
        Assert.Null((await DoctorProbe.CollectAsync(b.Instance, new NoWsl())).Keys);
        Assert.Equal(0, b.Restarts);
        Assert.DoesNotContain(b.Entries, e => e.Kind == EntryKind.Repair);
    }

    [Fact]
    public async Task Entry_is_not_sent_twice_to_a_client_that_connects_at_the_same_moment()
    {
        var entry = new ActivityEntry(EntryKind.Login, DateTimeOffset.UnixEpoch) { User = "once" };
        var history = new List<ActivityEntry>();
        var name = "blimko-control-test-" + Guid.NewGuid().ToString("N")[..8];
        using var stop = new CancellationTokenSource();
        var server = new ControlServer(name, () => [new(ControlMessage.History) { Entries = [.. history] }], m => Task.FromResult(m), _ => { });
        var running = server.RunAsync(stop.Token);
        var seen = 0;
        await using (var client = new ControlClient(name))
        {
            client.Received += m => Interlocked.Add(ref seen, m.Entries?.Length ?? 0);
            server.Publish(() =>
            {
                history.Add(entry);
                client.Start();
                Thread.Sleep(500); // the client connects between the two steps
                return new(ControlMessage.Entry) { Entries = [entry] };
            });
            await Task.Delay(500);
        }
        await stop.CancelAsync();
        await running;
        Assert.Equal(1, seen);
    }

    [Fact]
    public async Task Repair_is_not_shown_as_waiting_for_a_touch()
    {
        await using var b = new TestBridge { CardOk = false };
        using var go = new ManualResetEventSlim();
        b.OnRestart = () => go.Wait(10_000);
        b.OnQuery = _ => AgentMessage.FailureReply;
        await using var c = b.Connect();
        var asking = TestBridge.Ask(c, SignRequestTests.Recorded("20.04")[1]);
        await b.State(s => s.Repairing is not null);
        await Task.Delay(RequestTracker.Patience + TimeSpan.FromMilliseconds(700));
        var state = await b.State(_ => true);
        go.Set();
        await asking;
        Assert.NotNull(state.Repairing);
        Assert.Null(state.Waiting);
    }
}

public sealed class WslServerNameTests : IDisposable
{
    private static readonly byte[] Key = Encoding.ASCII.GetBytes("some server key");
    private readonly string _home = Directory.CreateTempSubdirectory("blimko-test-").FullName;
    public void Dispose() => Directory.Delete(_home, true);

    private SshFiles Files(string name)
    {
        byte[] salt = [1, 2, 3, 4];
        Directory.CreateDirectory(Path.Combine(_home, ".ssh"));
        File.WriteAllText(Path.Combine(_home, ".ssh", "known_hosts"),
            $"|1|{Convert.ToBase64String(salt)}|{Convert.ToBase64String(HMACSHA1.HashData(salt, Encoding.UTF8.GetBytes(name)))} x {Convert.ToBase64String(Key)}\n");
        return new(_home);
    }

    [Fact]
    public void Hashed_name_is_found_with_the_hosts_from_wsl() =>
        Assert.Equal("example.org", Files("example.org").ServerName(Key, null, new("", "ssh", "") { Hosts = "other.org,example.org" }));

    [Fact]
    public void Hashed_name_that_cannot_be_read_is_not_called_unlisted()
    {
        Assert.Null(Files("example.org").ServerName(Key, null, new("", "ssh", "")));
        Assert.Equal(KnownHosts.Fingerprint([1]), Files("example.org").ServerName([1], null, null));
    }

    [Fact]
    public void Hosts_travel_with_the_origin()
    {
        var o = new RemoteOrigin("Debian", "ssh", "/home/me") { Hosts = "[a.org]:22,a.org" };
        Assert.Equal(o, RemoteOrigin.Parse(o.ToMessage()));
    }
}
