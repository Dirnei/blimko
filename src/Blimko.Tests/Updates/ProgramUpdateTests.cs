using System.Diagnostics;
using Blimko.Install;
using Blimko.Link;
using Blimko.Ssh;
using Blimko.Updates;
using Blimko.Wsl;
using Blimko;

/// <summary>Replaces the programs of a test instance. The bridge is the real program, built for debugging.</summary>
public sealed class ProgramUpdateTests : IDisposable
{
    private readonly Instance _instance = Instance.Named("upd-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string _source = Directory.CreateTempSubdirectory("blimko-new-").FullName;
    private readonly List<string> _log = [];
    private readonly NoWsl _wsl = new();

    private sealed class NoWsl : IWslHost
    {
        public List<string> Used = [];
        public string[] Systems() => ["Debian"];
        public ToolResult Run(string system, string script, byte[]? input = null) { Used.Add(system); return new(0, ""); }
    }

    public ProgramUpdateTests()
    {
        Directory.CreateDirectory(_instance.BinFolder);
        new Settings { StartWithWindows = false }.Save(_instance); // no scheduled task for a test
    }

    public void Dispose()
    {
        Starter.StopAsync(_instance, app: false).Wait();
        new UserRegistry(_instance).RemoveAll();
        foreach (var d in new[] { _instance.ProgramFolder, _instance.DataFolder, _source })
            for (var i = 0; Directory.Exists(d); i++)
            {
                try { Directory.Delete(d, true); }
                catch (Exception e) when (i < 20 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
            }
    }

    private static void RealBridge(string folder)
    {
        var configuration = AppContext.BaseDirectory.Contains(@"\Release\") ? "Release" : "Debug";
        var from = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, @"..\..\..\..\Blimko.Desktop\bin", configuration, "net10.0"));
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(folder, Path.GetFileName(f).Replace("Blimko.Desktop.exe", "blimko-bridge.exe")));
    }

    /// <summary>A program of Windows that ends at once.</summary>
    private static void BrokenBridge(string folder) => File.Copy(Path.Combine(Environment.SystemDirectory, "whoami.exe"), Path.Combine(folder, "blimko-bridge.exe"));

    private ProgramUpdate Update(int seconds = 10) => new(_instance, _source, _log.Add, _wsl) { Patience = TimeSpan.FromSeconds(1), AnswerWithin = TimeSpan.FromSeconds(seconds) };
    private Task<BridgeState?> State() => ControlClient.GetStateAsync(_instance.ControlPipe, TimeSpan.FromSeconds(5));
    private string[] Left => [.. Directory.GetFiles(_instance.BinFolder, "*.old-*").Select(Path.GetFileName)!];

    [Fact]
    public async Task New_bridge_runs_and_a_running_relay_stays()
    {
        BrokenBridge(_instance.BinFolder);
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), _instance.CliExe);
        using var relay = Process.Start(new ProcessStartInfo(_instance.CliExe, "-n 60 127.0.0.1") { CreateNoWindow = true })!;
        try
        {
            RealBridge(_source);
            File.WriteAllText(Path.Combine(_source, "blimko.exe"), "new");
            Settings.Update(_instance, s => s with { WslSystems = ["Debian"] });
            File.WriteAllText(Path.Combine(_source, "blimko-wsl"), "helper");

            Assert.Equal(ProgramUpdateResult.Done, await Update().RunAsync());
            Assert.NotNull(await State());
            Assert.Equal("new", File.ReadAllText(_instance.CliExe));
            Assert.False(relay.HasExited);
            Assert.Contains("Debian", _wsl.Used);
            Assert.Single(Left); // the relay is still in use
            Assert.Equal(ProgramUpdateResult.NotNeeded, await Update().RunAsync());
        }
        finally { relay.Kill(); relay.WaitForExit(); }
        await Update().RunAsync();
        Assert.Empty(Left);
    }

    [Fact]
    public async Task Bridge_that_does_not_start_is_undone_and_not_tried_again()
    {
        RealBridge(_instance.BinFolder);
        Starter.StartBridge(_instance);
        Assert.NotNull(await State());
        var before = File.ReadAllBytes(_instance.BridgeExe);
        BrokenBridge(_source);

        Assert.Equal(ProgramUpdateResult.Undone, await Update(3).RunAsync());
        Assert.NotNull(await State());
        Assert.Equal(before, File.ReadAllBytes(_instance.BridgeExe));
        Assert.Empty(_wsl.Used);
        var tries = _log.Count;
        Assert.Equal(ProgramUpdateResult.Undone, await Update().RunAsync());
        Assert.Equal(tries, _log.Count);
    }

    [Fact]
    public async Task Open_request_is_not_interrupted()
    {
        await using var old = new TestBridge();
        var answer = new ManualResetEventSlim();
        var usual = old.OnQuery;
        old.OnQuery = m => { if (m[4] == AgentMessage.SignRequest) answer.Wait(10_000); return usual(m); };
        await using var client = old.Connect();
        var signature = TestBridge.Ask(client, [0, 0, 0, 17, 13, 0, 0, 0, 1, 1, 0, 0, 0, 3, 1, 2, 3, 0, 0, 0, 0]);

        await old.State(s => s.Waiting is not null);
        var watch = Stopwatch.StartNew();
        Assert.False(await ProgramUpdate.WaitUntilIdleAsync(old.Instance, TimeSpan.FromSeconds(1)));
        Assert.True(watch.Elapsed > TimeSpan.FromSeconds(0.9));

        var idle = ProgramUpdate.WaitUntilIdleAsync(old.Instance, TimeSpan.FromSeconds(10));
        answer.Set();
        Assert.Equal(14, (await signature)[4]);
        Assert.True(await idle);
    }

    [Fact]
    public async Task Without_a_bridge_nothing_is_waited_for() => Assert.True(await ProgramUpdate.WaitUntilIdleAsync(_instance, TimeSpan.FromSeconds(1)));

    [Fact]
    public void Undo_brings_every_file_back()
    {
        File.WriteAllText(Path.Combine(_instance.BinFolder, "a"), "old");
        File.WriteAllText(Path.Combine(_source, "a"), "new");
        File.WriteAllText(Path.Combine(_source, "b"), "new");
        FileSwap.MoveAll(_source, _instance.BinFolder).Undo();
        Assert.Equal(["a"], Directory.GetFiles(_instance.BinFolder).Select(Path.GetFileName));
        Assert.Equal("old", File.ReadAllText(Path.Combine(_instance.BinFolder, "a")));
    }
}
