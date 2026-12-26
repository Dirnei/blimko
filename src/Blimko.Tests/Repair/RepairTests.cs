using Blimko.Repair;
using Blimko;

/// <summary>The cases of gpgheal_test.go, plus the ones the specs add.</summary>
public class RepairTests
{
    private static readonly byte[] Identities = [0, 0, 0, 1, 11], Sign = [0, 0, 0, 1, 13];
    private static readonly byte[] NoKeys = [0, 0, 0, 5, 12, 0, 0, 0, 0], OneKey = [0, 0, 0, 5, 12, 0, 0, 0, 1];
    private static readonly byte[] Failure = [0, 0, 0, 1, 5], Signed = [0, 0, 0, 1, 14];

    private sealed class FakeGpg : IGnuPg
    {
        public List<string> Calls = [];
        public bool AgentUp, LaunchWorks;
        public bool[] CardOk = [true]; // successive answers, the last one repeats
        public void LaunchAgent() { Calls.Add("launch"); if (LaunchWorks) AgentUp = true; }
        public void RestartAgent() { Calls.Add("restart-agent"); LaunchAgent(); }
        public void RestartScdaemon() => Calls.Add("restart-scd");
        public bool CardPresent()
        {
            Calls.Add("probe");
            var ok = CardOk[0];
            if (CardOk.Length > 1) CardOk = CardOk[1..];
            return ok;
        }
        public bool CardProgramMissing { get; set; }
        public bool WaitForAgent(TimeSpan timeout) => AgentUp;
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly FakeGpg _gpg = new();
    private readonly Clock _clock = new();
    private int _queries;

    /// <summary>Answers successive requests from the list, the last one repeats. Null means that no agent was found.</summary>
    private Repairer Create(params byte[]?[] replies) => new(_ =>
    {
        var r = replies[Math.Min(_queries, replies.Length - 1)];
        _queries++;
        return r ?? throw new AgentNotFoundException();
    }, _gpg, _clock, _ => { });

    [Fact]
    public void Missing_agent_is_launched_and_request_repeated()
    {
        _gpg.LaunchWorks = true;
        Assert.Equal(OneKey, Create(null, OneKey).Query(Identities));
        Assert.Equal(2, _queries);
        Assert.Equal(["launch"], _gpg.Calls);
    }

    [Fact]
    public void Agent_that_will_not_start_reports_the_original_error()
    {
        _gpg.CardOk = [false];
        var r = Create([null]);
        Assert.Throws<AgentNotFoundException>(() => r.Query(Identities));
        Assert.Equal(1, _queries);
    }

    [Fact]
    public void Empty_key_list_restarts_scdaemon_and_repeats()
    {
        _gpg.AgentUp = true; _gpg.CardOk = [false, false, true];
        Assert.Equal(OneKey, Create(NoKeys, OneKey).Query(Identities));
        Assert.Equal(2, _queries);
        Assert.Equal(["probe", "probe", "restart-scd", "probe"], _gpg.Calls);
    }

    [Fact]
    public void Falls_back_to_restarting_the_agent()
    {
        _gpg.AgentUp = _gpg.LaunchWorks = true; _gpg.CardOk = [false, false, false, false, true];
        Assert.Equal(OneKey, Create(NoKeys, OneKey).Query(Identities));
        Assert.Equal(["probe", "probe", "restart-scd", "probe", "probe", "restart-agent", "launch", "probe"], _gpg.Calls);
    }

    [Fact]
    public void Missing_card_fails_once_and_then_cools_down()
    {
        _gpg.AgentUp = _gpg.LaunchWorks = true; _gpg.CardOk = [false];
        var r = Create([NoKeys]);
        Assert.Equal(NoKeys, r.Query(Identities));
        Assert.Equal(1, _queries);

        _gpg.Calls.Clear();
        _clock.Now += TimeSpan.FromSeconds(5);
        r.Query(Identities);
        Assert.Empty(_gpg.Calls);

        _clock.Now += TimeSpan.FromSeconds(10);
        r.Query(Identities);
        Assert.NotEmpty(_gpg.Calls);
    }

    [Fact]
    public void Without_scdaemon_nothing_is_restarted()
    {
        _gpg.AgentUp = _gpg.CardProgramMissing = true; _gpg.CardOk = [false];
        var r = Create(NoKeys);
        var said = new List<RepairResult>();
        r.Finished += said.Add;
        Assert.Equal(NoKeys, r.Query(Identities));
        Assert.Equal(["probe"], _gpg.Calls);
        Assert.Equal([new(false, Repairer.NoCardProgram)], said);
    }

    [Theory]
    [InlineData("gpg:OpenPGP:/usr/bin/gpg\nscdaemon:Smartcards:/usr/lib/gnupg/scdaemon\n", "/usr/lib/gnupg/scdaemon")]
    [InlineData("scdaemon:Smartcards:C%3a\\Program Files (x86)\\GnuPG\\bin\\scdaemon.exe\r\n", @"C:\Program Files (x86)\GnuPG\bin\scdaemon.exe")]
    [InlineData("gpg:OpenPGP:/usr/bin/gpg", null)]
    [InlineData("", null)]
    public void Path_of_scdaemon_is_read(string components, string? path) => Assert.Equal(path, GnuPg.CardProgramIn(components));

    [Fact]
    public void Failed_signature_with_answering_card_is_not_repeated()
    {
        _gpg.AgentUp = true;
        Assert.Equal(Failure, Create(Failure, Signed).Query(Sign));
        Assert.Equal(1, _queries);
        Assert.Equal(["probe"], _gpg.Calls);
    }

    [Fact]
    public void Failed_signature_with_lost_card_is_repaired_and_repeated()
    {
        _gpg.AgentUp = true; _gpg.CardOk = [false, true];
        Assert.Equal(Signed, Create(Failure, Signed).Query(Sign));
        Assert.Equal(2, _queries);
    }

    [Fact]
    public void Listing_right_after_a_repair_repeats_without_another_repair()
    {
        _gpg.AgentUp = true; _gpg.CardOk = [false, true];
        var r = Create(NoKeys, OneKey, NoKeys, OneKey);
        r.Query(Identities);
        _gpg.Calls.Clear();
        _clock.Now += TimeSpan.FromSeconds(1);
        Assert.Equal(OneKey, r.Query(Identities));
        Assert.Empty(_gpg.Calls);
    }

    [Fact]
    public void Prompt_declined_right_after_a_repair_is_not_repeated()
    {
        _gpg.AgentUp = true; _gpg.CardOk = [false, true];
        var r = Create(NoKeys, OneKey, Failure, Signed);
        r.Query(Identities);
        _clock.Now += TimeSpan.FromSeconds(1);
        Assert.Equal(Failure, r.Query(Sign));
        Assert.Equal(3, _queries);
    }

    [Fact]
    public void Healthy_requests_are_untouched()
    {
        _gpg.AgentUp = true;
        Create([OneKey]).Query(Identities);
        Assert.Equal(1, _queries);
        Assert.Empty(_gpg.Calls);
    }

    [Fact]
    public void Card_is_checked_right_after_the_agent_was_launched()
    {
        _gpg.LaunchWorks = true; _gpg.CardOk = [false, true];
        var r = Create(null, OneKey, NoKeys, OneKey);
        r.Query(Identities);
        _gpg.Calls.Clear();
        _clock.Now += TimeSpan.FromSeconds(1);
        Assert.Equal(OneKey, r.Query(Identities));
        Assert.Equal(["probe", "probe"], _gpg.Calls);
    }

    [Fact]
    public void Second_look_after_scdaemon_restart_avoids_restarting_the_agent()
    {
        _gpg.AgentUp = true; _gpg.CardOk = [false, false, false, true];
        Assert.Equal(OneKey, Create(NoKeys, OneKey).Query(Identities));
        Assert.Equal(["probe", "probe", "restart-scd", "probe", "probe"], _gpg.Calls);
    }

    [Fact]
    public void Broken_pipe_cleared_by_the_second_look_needs_no_restart()
    {
        _gpg.AgentUp = true; _gpg.CardOk = [false, true];
        Assert.Equal(OneKey, Create(NoKeys, OneKey).Query(Identities));
        Assert.Equal(["probe", "probe"], _gpg.Calls);
    }

    [Fact]
    public async Task Five_clients_without_a_key_cause_one_repair()
    {
        _gpg.AgentUp = _gpg.LaunchWorks = true; _gpg.CardOk = [false];
        var r = Create([NoKeys]);
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Task.Run(() => r.Query(Identities))));
        Assert.Single(_gpg.Calls, "restart-scd");
        Assert.Single(_gpg.Calls, "restart-agent");
    }

    [Fact]
    public void Repair_on_demand_ignores_the_waiting_time()
    {
        _gpg.AgentUp = _gpg.LaunchWorks = true; _gpg.CardOk = [false];
        var r = Create([NoKeys]);
        r.Query(Identities);
        _gpg.Calls.Clear();
        _gpg.CardOk = [true];
        Assert.True(r.RestartNow().Ok);
        Assert.Contains("restart-agent", _gpg.Calls);
    }

    [Fact]
    public void Cancelled_request_is_never_repeated()
    {
        _gpg.AgentUp = true; _gpg.CardOk = [false, true];
        Assert.Equal(Failure, Create(Failure, Signed).Query(Sign, () => true));
        Assert.Equal(1, _queries);
        Assert.Empty(_gpg.Calls);
    }
}
