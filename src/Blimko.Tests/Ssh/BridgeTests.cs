using System.IO.Pipes;
using Blimko.Activity;
using Blimko.Install;
using Blimko.Link;
using Blimko.Pin;
using Blimko.Repair;
using Blimko.Ssh;
using Blimko;

/// <summary>A real bridge with real pipes under a test name, but with a fake gpg-agent.</summary>
public sealed class TestBridge : IAsyncDisposable, IAgentWindow, IGnuPg, IPinWindow, IProcessTable
{
    public static readonly byte[] OneKey = [0, 0, 0, 5, 12, 0, 0, 0, 1], List = [0, 0, 0, 1, 11];
    public Instance Instance { get; } = Instance.Named("test-" + Guid.NewGuid().ToString("N")[..8]);
    public Func<byte[], byte[]> OnQuery = m => m[4] switch
    {
        11 => OneKey,
        13 => [0, 0, 0, 13, 14, .. "SIGNATURE-01"u8],
        _ => AgentMessage.FailureReply,
    };
    public volatile bool AgentRuns = true, CardOk = true, NoCardProgram;
    public volatile int Pin;
    public System.Collections.Concurrent.ConcurrentDictionary<int, string> PinProcesses = new();
    public Action OnClosePin = () => { };
    public int ClosedPin;
    public bool QuitRemembered;
    public Bridge Bridge { get; }
    public Task<string> Running { get; }

    public TestBridge(bool key = true, Action<Instance>? before = null)
    {
        before?.Invoke(Instance);
        Bridge = new(Instance, Parts, new Log(Instance.LogFile, "test"), key);
        Running = Task.Run(Bridge.RunAsync);
    }

    public BridgeParts Parts => new(this, this, this, this, new SshFiles(Instance.DataFolder), () => QuitRemembered = true) { ProcessName = id => PinProcesses.GetValueOrDefault(id) };
    public NamedPipeClientStream Connect()
    {
        var c = new NamedPipeClientStream(".", Instance.AgentPipe, PipeDirection.InOut, PipeOptions.Asynchronous);
        c.Connect(3000);
        return c;
    }
    public static async Task<byte[]> Ask(Stream s, byte[] message)
    {
        await s.WriteAsync(message);
        return (await AgentMessage.ReadAsync(s).AsTask().WaitAsync(TimeSpan.FromSeconds(20)))!;
    }
    public async Task<BridgeState> State(Func<BridgeState, bool> expected)
    {
        for (var i = 0; ; i++)
        {
            var s = (await ControlClient.GetStateAsync(Instance.ControlPipe, TimeSpan.FromSeconds(5)))!;
            if (expected(s)) return s;
            Assert.True(i < 50, "Unexpected state: " + s);
            await Task.Delay(100);
        }
    }
    public Task<ControlMessage> Send(ControlMessage m) => ControlClient.SendOnceAsync(Instance.ControlPipe, m, TimeSpan.FromSeconds(10));
    public ActivityEntry[] Entries => new History(Instance.HistoryFile).All();

    bool IAgentWindow.Exists => AgentRuns;
    byte[] IAgentWindow.Query(byte[] m) => AgentRuns ? OnQuery(m) : throw new AgentNotFoundException();
    public bool LaunchWorks = true;
    public int Restarts;
    void IGnuPg.LaunchAgent() => AgentRuns |= LaunchWorks;
    public Action OnRestart = () => { };
    void IGnuPg.RestartAgent() { OnRestart(); Interlocked.Increment(ref Restarts); AgentRuns = LaunchWorks; }
    void IGnuPg.RestartScdaemon() { }
    bool IGnuPg.CardPresent() => CardOk;
    bool IGnuPg.CardProgramMissing => NoCardProgram;
    bool IGnuPg.WaitForAgent(TimeSpan t) => AgentRuns;
    int? IPinWindow.Find() => Pin == 0 ? null : Pin;
    void IPinWindow.Close(int process) { (Pin, ClosedPin) = (0, process); OnClosePin(); }
    ProcessEntry? IProcessTable.Find(int id) => new ProcessTable().Find(id);

    public async ValueTask DisposeAsync()
    {
        Bridge.Stop();
        await Running;
        Directory.Delete(Instance.DataFolder, true);
        if (Directory.Exists(Instance.ProgramFolder)) Directory.Delete(Instance.ProgramFolder, true);
    }
}

public class BridgeTests
{
    private static byte[] Login => SignRequestTests.Recorded("20.04")[1];

    [Fact]
    public async Task Pin_program_learns_all_open_requests_and_no_others()
    {
        await using var b = new TestBridge();
        Task<WaitingRequest[]?> Open() => ControlClient.OpenRequestsAsync(b.Instance.ControlPipe, TimeSpan.FromSeconds(5), Environment.ProcessId);
        Assert.Empty((await Open())!);

        using var answer = new ManualResetEventSlim();
        b.OnQuery = m => { answer.Wait(10_000); return AgentMessage.FailureReply; };
        await using var first = b.Connect();
        var one = TestBridge.Ask(first, Login);
        WaitingRequest[] open = [];
        for (var i = 0; i < 50 && open.Length < 1; i++) { open = (await Open())!; await Task.Delay(100); }
        var r = Assert.Single(open);
        Assert.Equal((false, false), (r.Pin, r.FileSignature));
        Assert.NotNull(r.Program);
        Assert.NotNull(r.User);

        await using var second = b.Connect();
        var two = TestBridge.Ask(second, Login);
        for (var i = 0; i < 50 && open.Length < 2; i++) { open = (await Open())!; await Task.Delay(100); }
        Assert.Equal(2, open.Length);
        Assert.True(open[0].Id < open[1].Id);

        answer.Set();
        await Task.WhenAll(one, two);
        Assert.Empty((await Open())!);
    }

    [Fact]
    public async Task Missing_scdaemon_is_known_without_a_login_and_forgotten_once_it_is_there()
    {
        await using var b = new TestBridge { NoCardProgram = true, CardOk = false };
        await b.State(s => s.Problem == Repairer.NoCardProgram);
        Assert.Equal(Repairer.NoCardProgram, (await b.Send(new(ControlMessage.Repair))).Text);
        await b.State(s => s.Problem == Repairer.NoCardProgram);
        b.NoCardProgram = false;
        await b.State(s => s.Problem is null);
    }

    [Fact]
    public async Task Stopped_bridge_does_not_delay_the_pin_window()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Null(await ControlClient.OpenRequestsAsync("blimko-nobody-" + Guid.NewGuid().ToString("N")[..8], TimeSpan.FromMilliseconds(150), Environment.ProcessId));
        Assert.InRange(watch.ElapsedMilliseconds, 0, 1000); // generous, because the tests run in parallel
    }

    [Fact]
    public async Task Bridge_that_does_not_answer_does_not_delay_the_pin_window()
    {
        var name = "blimko-silent-" + Guid.NewGuid().ToString("N")[..8];
        await using var silent = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        Assert.Null(await ControlClient.OpenRequestsAsync(name, TimeSpan.FromMilliseconds(150), Environment.ProcessId).WaitAsync(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task Long_history_does_not_delay_the_pin_window()
    {
        await using var full = new TestBridge(before: i =>
        {
            var history = new History(i.HistoryFile);
            for (var n = 0; n < 500; n++) history.Add(new(EntryKind.Login, DateTimeOffset.UnixEpoch) { Program = "Git", Server = "a-server-with-a-long-name.example.com", User = "git", ProgramFile = new string('x', 100) });
        });
        await ControlClient.OpenRequestsAsync(full.Instance.ControlPipe, TimeSpan.FromSeconds(5), Environment.ProcessId);
        var times = new List<long>();
        for (var i = 0; i < 9; i++)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Assert.NotNull(await ControlClient.OpenRequestsAsync(full.Instance.ControlPipe, TimeSpan.FromSeconds(5), Environment.ProcessId));
            times.Add(watch.ElapsedMilliseconds);
        }
        Assert.InRange(times.Order().ElementAt(4), 0, 150);
    }

    [Fact]
    public async Task Requests_and_answers_pass_unchanged()
    {
        await using var b = new TestBridge();
        byte[] seen = [], other = [0, 0, 0, 3, 99, 1, 2];
        b.OnQuery = m => { seen = m; return [0, 0, 0, 2, 77, 8]; };
        await using var c = b.Connect();
        Assert.Equal([0, 0, 0, 2, 77, 8], await TestBridge.Ask(c, other));
        Assert.Equal(other, seen);
    }

    [Fact]
    public async Task Ten_clients_at_the_same_moment_are_served()
    {
        await using var b = new TestBridge();
        using var gate = new Barrier(10);
        var answers = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Task.Factory.StartNew(() =>
        {
            gate.SignalAndWait();
            // Like ssh: open once, without waiting for a free instance.
            using Stream c = !OperatingSystem.IsWindows() ? b.Connect() : new FileStream(File.OpenHandle(b.Instance.AgentPipePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None, FileOptions.Asynchronous), FileAccess.ReadWrite, 0);
            return TestBridge.Ask(c, TestBridge.List).Result;
        }, TaskCreationOptions.LongRunning)));
        Assert.All(answers, a => Assert.Equal(TestBridge.OneKey, a));
    }

    [Fact]
    public async Task Garbage_closes_only_its_own_connection()
    {
        await using var b = new TestBridge();
        await using var good = b.Connect();
        await using var bad = b.Connect();
        await bad.WriteAsync(new byte[] { 0xff, 0xff, 0xff, 0xff, 1 });
        try { Assert.Equal(0, await bad.ReadAsync(new byte[1]).AsTask().WaitAsync(TimeSpan.FromSeconds(5))); }
        catch (IOException) when (!OperatingSystem.IsWindows()) { } // the rest of what was sent is still unread
        Assert.Equal(TestBridge.OneKey, await TestBridge.Ask(good, TestBridge.List));
    }

    [Fact]
    public async Task Second_bridge_gives_up_and_the_first_still_serves()
    {
        await using var b = new TestBridge();
        Assert.Throws<AlreadyRunningException>(() => new Bridge(b.Instance, b.Parts, new Log(b.Instance.LogFile, "second"), true));
        await using var c = b.Connect();
        Assert.Equal(TestBridge.OneKey, await TestBridge.Ask(c, TestBridge.List));
    }

    [WindowsFact]
    public async Task Only_the_current_user_may_use_the_pipe()
    {
        await using var b = new TestBridge();
        await using var c = b.Connect();
        var me = System.Security.Principal.WindowsIdentity.GetCurrent();
        var rules = c.GetAccessControl().GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier));
        var rule = Assert.Single(rules.Cast<System.IO.Pipes.PipeAccessRule>());
        Assert.Equal(me.Owner, rule.IdentityReference);
        // Windows makes the administrators the owner of what an elevated program creates, as on GitHub's test computers.
        if (!new System.Security.Principal.WindowsPrincipal(me).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator))
            Assert.Equal(me.User, me.Owner);
    }

    [Fact]
    public async Task Missing_gnupg_is_a_failure_answer_and_the_connection_stays()
    {
        await using var b = new TestBridge { LaunchWorks = false, AgentRuns = false };
        await using var c = b.Connect();
        Assert.Equal(AgentMessage.FailureReply, await TestBridge.Ask(c, TestBridge.List));
        Assert.Equal(AgentMessage.FailureReply, await TestBridge.Ask(c, TestBridge.List));
        Assert.Equal(AgentState.NotAnswering, (await b.State(s => s.Problem is not null)).Agent);
    }

    [Fact]
    public async Task Pin_window_shows_the_request_and_cancelling_ends_only_it()
    {
        await using var b = new TestBridge();
        b.OnQuery = m =>
        {
            if (m[4] != 13) return TestBridge.OneKey;
            b.Pin = 4711;
            SpinWait.SpinUntil(() => b.Pin == 0, 10_000);
            return AgentMessage.FailureReply;
        };
        await using var c = b.Connect();
        var answer = TestBridge.Ask(c, Login);
        var waiting = (await b.State(s => s.Waiting is not null)).Waiting!;
        Assert.True(waiting.Pin);
        Assert.Equal("deploy", waiting.User);

        Assert.True((await b.Send(new(ControlMessage.Cancel) { RequestId = waiting.Id })).Ok);
        Assert.Equal(AgentMessage.FailureReply, await answer);
        Assert.Equal(EntryResult.Cancelled, b.Entries.Last(e => e.Kind == EntryKind.Login).Result);
        Assert.Equal(TestBridge.OneKey, await TestBridge.Ask(c, TestBridge.List));
        Assert.Equal(0, b.Restarts);
        Assert.False((await b.Send(new(ControlMessage.Cancel) { RequestId = waiting.Id })).Ok);
    }

    [Fact]
    public async Task Reported_pin_window_shows_the_request_until_it_closes_and_can_be_cancelled()
    {
        await using var b = new TestBridge();
        using var answer = new ManualResetEventSlim();
        b.OnQuery = m => { answer.Wait(10_000); return AgentMessage.FailureReply; };
        b.OnClosePin = answer.Set;
        await using var c = b.Connect();
        var login = TestBridge.Ask(c, Login);
        await b.State(s => s.Waiting is not null); // after two seconds, because no window is known
        b.PinProcesses[4711] = "blimko-pin.exe";
        Assert.Single((await ControlClient.OpenRequestsAsync(b.Instance.ControlPipe, TimeSpan.FromSeconds(5), 4711))!);
        Assert.True((await b.State(s => s.Waiting is { Pin: true })).Waiting!.Pin);

        await ControlClient.PromptClosedAsync(b.Instance.ControlPipe, TimeSpan.FromSeconds(5), 4711);
        await b.State(s => s.Waiting is { Pin: false });
        await ControlClient.OpenRequestsAsync(b.Instance.ControlPipe, TimeSpan.FromSeconds(5), 4711);
        var waiting = (await b.State(s => s.Waiting is { Pin: true })).Waiting!;

        Assert.True((await b.Send(new(ControlMessage.Cancel) { RequestId = waiting.Id })).Ok);
        Assert.Equal(4711, b.ClosedPin);
        await login;
        Assert.Equal(EntryResult.Cancelled, b.Entries.Last(e => e.Kind == EntryKind.Login).Result);
    }

    [Fact]
    public async Task Pin_window_names_the_open_request_and_reports_itself()
    {
        await using var b = new TestBridge();
        b.PinProcesses[Environment.ProcessId] = "blimko-pin.exe";
        using var answer = new ManualResetEventSlim();
        b.OnQuery = m => { answer.Wait(20_000); return AgentMessage.FailureReply; };
        await using var c = b.Connect();
        var login = TestBridge.Ask(c, Login);
        await b.State(s => s.Waiting is not null);

        var (others, fails) = (false, false);
        PromptText? seen = null;
        BridgeState? during = null;
        var window = new PromptReason((_, text, _) =>
        {
            seen = text;
            during = b.State(s => s.Waiting is { Pin: true }).Result;
            return fails ? throw new InvalidOperationException() : new(PromptResult.Cancelled);
        }, b.Instance.ControlPipe, () => others ? throw new IOException() : false);
        var pin = new Prompt { Description = "Please unlock the card", Label = "PIN" };

        Assert.Equal(PromptResult.Cancelled, window.Ask(pin, default).Result);
        Assert.Contains(("Protocol", "SSH"), seen!.Facts);
        Assert.Equal("", seen.Reason);
        Assert.NotNull(seen.Icon);
        window.WaitUntilReported();
        await b.State(s => s.Waiting is { Pin: false });

        others = true; // cannot be found out, so nothing is certain
        window.Ask(pin, default);
        Assert.Equal("Not certain", seen.Reason);
        Assert.Null(seen.Icon);

        fails = true; // a failed window is reported as closed too
        Assert.Throws<InvalidOperationException>(() => window.Ask(pin, default));
        window.WaitUntilReported();
        await b.State(s => s.Waiting is { Pin: false });
        answer.Set();
        await login;
    }

    [Theory]
    [InlineData(PromptResult.Cancelled, PromptKind.Pin, false, EntryResult.Cancelled)]
    [InlineData(PromptResult.TimedOut, PromptKind.Pin, false, EntryResult.Failed)]
    [InlineData(PromptResult.Cancelled, PromptKind.Confirm, false, EntryResult.Failed)] // for example "insert the card"
    [InlineData(PromptResult.Cancelled, PromptKind.Pin, true, EntryResult.Failed)] // the PIN can be for another program
    public async Task Login_cancelled_in_the_pin_window_is_not_a_failure(PromptResult pressed, PromptKind kind, bool others, EntryResult expected)
    {
        await using var b = new TestBridge();
        b.PinProcesses[Environment.ProcessId] = "blimko-pin.exe";
        var window = new PromptReason((_, _, _) => new(pressed), b.Instance.ControlPipe, () => others);
        b.OnQuery = m =>
        {
            if (m[4] != 13) return TestBridge.OneKey;
            window.Ask(new() { Kind = kind, Description = "Please unlock the card", Label = "PIN" }, default);
            return AgentMessage.FailureReply; // at once, as gpg-agent does
        };
        await using var c = b.Connect();
        Assert.Equal(AgentMessage.FailureReply, await TestBridge.Ask(c, Login));
        Assert.Equal(expected, b.Entries.Last(e => e.Kind == EntryKind.Login).Result);
    }

    [Fact]
    public void Report_of_a_crashed_or_foreign_program_does_not_count()
    {
        var names = new Dictionary<int, string> { [1] = "blimko-pin.exe", [2] = "notepad.exe" };
        var pins = new PinWindows(new NoWindow(), id => names.GetValueOrDefault(id));
        pins.Opened(2);
        Assert.Null(pins.Find());
        pins.Opened(1);
        Assert.Equal(1, pins.Find());
        pins.Closed(2);
        Assert.Equal(1, pins.Find());
        names.Remove(1);
        Assert.Null(pins.Find());
    }

    private sealed class NoWindow : IPinWindow
    {
        public int? Find() => null;
        public void Close(int process) { }
    }

    [Fact]
    public async Task Quick_signature_never_shows_as_waiting()
    {
        await using var b = new TestBridge();
        var states = new List<BridgeState>();
        await using var client = new ControlClient(b.Instance.ControlPipe);
        var ready = new TaskCompletionSource();
        client.Received += m => { if (m.Bridge is { } s) lock (states) states.Add(s); ready.TrySetResult(); };
        client.Start();
        await ready.Task;
        b.OnQuery = m => { Thread.Sleep(900); return [0, 0, 0, 1, 14]; };
        await using var c = b.Connect();
        await TestBridge.Ask(c, Login);
        lock (states) Assert.DoesNotContain(states, s => s.Waiting is not null);
    }

    [Fact]
    public async Task Slow_request_waits_after_two_seconds_even_without_a_pin_window()
    {
        await using var b = new TestBridge();
        b.OnQuery = _ => { Thread.Sleep(4000); return [0, 0, 0, 1, 14]; };
        await using var c = b.Connect();
        var answer = TestBridge.Ask(c, Login);
        Assert.False((await b.State(s => s.Waiting is not null)).Waiting!.Pin);
        await answer;
        await b.State(s => s.Waiting is null);
    }

    [Fact]
    public async Task Neither_history_nor_log_contain_signed_data()
    {
        await using var b = new TestBridge();
        await using (var c = b.Connect()) await TestBridge.Ask(c, Login);
        b.OnQuery = _ => throw new IOException("broken"); // failures are logged
        await using (var c = b.Connect()) await TestBridge.Ask(c, Login);
        await b.State(_ => b.Entries.Any(e => e.Kind == EntryKind.Login));
        var text = File.ReadAllText(b.Instance.HistoryFile) + File.ReadAllText(b.Instance.LogFile);
        Assert.Contains("deploy", text);
        var session = Login.AsSpan(4 + 1 + 4 + 51 + 4 + 4, 32).ToArray(); // the session id inside the signed data
        foreach (var secret in new[] { "SIGNATURE"u8.ToArray(), session })
            foreach (var form in new[] { Convert.ToHexString(secret), Convert.ToBase64String(secret)[..8], System.Text.Encoding.Latin1.GetString(secret) })
                Assert.DoesNotContain(form, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Relay_names_the_wsl_system_and_program()
    {
        await using var b = new TestBridge();
        await using var c = b.Connect();
        Assert.Equal(AgentMessage.SuccessReply, await TestBridge.Ask(c, new RemoteOrigin("Debian", "ssh", "/home/me").ToMessage()));
        await TestBridge.Ask(c, Login);
        var e = b.Entries.Last(e => e.Kind == EntryKind.Login);
        Assert.Equal(("Debian", "ssh", "deploy"), (e.System, e.Program, e.User));
    }

    [Fact]
    public async Task Failures_while_the_key_is_missing_are_one_problem_until_it_is_back()
    {
        await using var b = new TestBridge(key: false) { CardOk = false };
        b.OnQuery = m => m[4] == 11 ? TestBridge.OneKey : AgentMessage.FailureReply;
        await using var c = b.Connect();
        for (var i = 0; i < 3; i++)
        {
            await TestBridge.Ask(c, TestBridge.List);
            await TestBridge.Ask(c, Login);
            Assert.NotNull((await b.State(s => s.Repairing is null)).Problem);
        }
        Assert.Equal(1, b.Restarts);
        b.Bridge.KeyChanged(true);
        Assert.Null((await b.State(s => s.KeyPresent)).Problem);
    }

    [Fact]
    public async Task Quit_is_remembered_and_ends_the_bridge()
    {
        await using var b = new TestBridge();
        Assert.True((await b.Send(new(ControlMessage.Quit))).Ok);
        await b.Running.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(b.QuitRemembered);
    }

    [Fact]
    public async Task Client_reconnects_after_the_bridge_was_gone()
    {
        var first = new TestBridge();
        var states = 0; var gone = 0;
        await using var client = new ControlClient(first.Instance.ControlPipe);
        client.Received += m => { if (m.Bridge is not null) Interlocked.Increment(ref states); };
        client.Disconnected += () => Interlocked.Increment(ref gone);
        client.Start();
        Assert.True(SpinWait.SpinUntil(() => states > 0, 5000));
        first.Bridge.Stop();
        await first.Running;
        Assert.True(SpinWait.SpinUntil(() => gone > 0, 5000));
        Assert.False((await client.SendAsync(new(ControlMessage.Repair))).Ok);
        var before = states;
        var second = new Bridge(first.Instance, first.Parts, new Log(first.Instance.LogFile, "second"), true);
        var running = Task.Run(second.RunAsync);
        Assert.True(SpinWait.SpinUntil(() => states > before, 5000));
        second.Stop();
        await running;
        await first.DisposeAsync();
    }

    [Fact]
    public async Task Unknown_protocol_version_is_refused_politely()
    {
        await using var b = new TestBridge();
        await using var pipe = new NamedPipeClientStream(".", b.Instance.ControlPipe, PipeDirection.InOut, PipeOptions.Asynchronous);
        pipe.Connect(3000);
        await pipe.WriteAsync("{\"type\":\"quit\",\"v\":99,\"id\":5}\n"u8.ToArray());
        using var r = new StreamReader(pipe);
        string? line;
        do line = await r.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)); while (line!.Contains("\"id\":5") == false);
        Assert.Contains("unsupported", line);
        Assert.False(b.QuitRemembered);
    }

    [Fact]
    public async Task Client_notices_a_bridge_with_another_version()
    {
        var name = "blimko-control-test-" + Guid.NewGuid().ToString("N")[..8];
        await using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await using var client = new ControlClient(name);
        var noticed = new TaskCompletionSource();
        client.Incompatible += () => noticed.TrySetResult();
        client.Start();
        await server.WaitForConnectionAsync();
        await server.WriteAsync("{\"type\":\"state\",\"v\":99}\n"u8.ToArray());
        await noticed.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Changes_of_the_key_are_published()
    {
        await using var b = new TestBridge();
        b.Bridge.KeyChanged(false);
        Assert.NotNull((await b.State(s => !s.KeyPresent)).KeyLastSeen);
        Assert.Contains(b.Entries, e => e.Kind == EntryKind.KeyRemoved);
    }
}

public sealed class FileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("blimko-test-").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void History_survives_a_restart_and_keeps_the_last_500()
    {
        var file = Path.Combine(_dir, "h.jsonl");
        var h = new History(file);
        for (var i = 0; i < 1100; i++) h.Add(new(EntryKind.Login, DateTimeOffset.UnixEpoch) { User = "u" + i });
        File.AppendAllText(file, "{\"cut");
        var again = new History(file).All();
        Assert.Equal(500, again.Length);
        Assert.Equal("u1099", again[^1].User);
        Assert.True(File.ReadLines(file).Count() <= 1001);
    }

    [Fact]
    public void Cleared_history_stays_empty()
    {
        var file = Path.Combine(_dir, "h.jsonl");
        var h = new History(file);
        h.Add(new(EntryKind.Login, DateTimeOffset.UnixEpoch));
        h.Clear();
        Assert.Empty(new History(file).All());
    }

    [Fact]
    public void Log_stays_small()
    {
        var log = new Log(Path.Combine(_dir, "a.log"), "t", 1000);
        for (var i = 0; i < 200; i++) log.Write("some text " + i);
        Assert.True(new DirectoryInfo(_dir).GetFiles().Sum(f => f.Length) < 2300);
        Assert.Contains("some text 199", File.ReadAllText(Path.Combine(_dir, "a.log")));
    }

    [Fact]
    public void Run_marker_tells_a_kill_from_a_normal_stop()
    {
        var m = new RunMarker(Path.Combine(_dir, "m"));
        Assert.Null(m.Begin("s1"));
        Assert.Contains("killed", m.Begin("s1"));
        Assert.Contains("ended together with the session", m.Begin("s2"));
        m.End();
        Assert.Null(m.Begin("s2"));
    }

    [Fact]
    public void Path_is_the_last_place_to_look_for_gnupg()
    {
        string known = Path.Combine(_dir, "known"), git = Path.Combine(_dir, "git");
        foreach (var d in new[] { known, git }) { Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(d, Here.Exe("gpgconf")), ""); }
        Assert.Equal(known, GnuPg.FindBin([Path.Combine(_dir, "none"), known], git));
        Assert.Equal(git, GnuPg.FindBin([Path.Combine(_dir, "none")], "\"" + git + "\"" + Path.PathSeparator + "x"));
        Assert.Null(GnuPg.FindBin([], ""));
    }

    [Theory]
    [InlineData("Debian", "/home/me", @"\\wsl.localhost\Debian\home\me")]
    [InlineData("..", "/home/me", null)]
    [InlineData(@"a\b", "/home/me", null)]
    [InlineData("Debian", "/home/../../x", null)]
    [InlineData("Debian", "relative", null)]
    public void Home_in_wsl_cannot_lead_elsewhere(string system, string home, string? expected) =>
        Assert.Equal(expected, SshFiles.WslHome(new(system, "ssh", home)));
}
