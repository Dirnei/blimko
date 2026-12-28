using System.Buffers.Binary;
using Blimko.Ssh;

namespace Blimko.Repair;

/// <summary>gpg-agent's window does not exist, so it is not running.</summary>
public sealed class AgentNotFoundException() : Exception("gpg-agent is not running.");

/// <summary>What a repair may do. Behind an interface so the rules can be tested without gpg or a YubiKey.</summary>
public interface IGnuPg
{
    void LaunchAgent();
    void RestartAgent();
    void RestartScdaemon();
    bool CardPresent();
    /// <summary>GnuPG has no scdaemon, so no repair can reach the key.</summary>
    bool CardProgramMissing { get; }
    bool WaitForAgent(TimeSpan timeout);
}

public sealed record RepairResult(bool Ok, string Message);

/// <summary>
/// Passes requests to gpg-agent. When a request fails in a way that points at gpg-agent or scdaemon,
/// it repairs them and repeats the request once.
/// </summary>
public sealed class Repairer(Func<byte[], byte[]> query, IGnuPg gpg, TimeProvider time, Action<TimeSpan> sleep)
{
    public const string KeyNotFound = "Blimko did not find the YubiKey. Plug it in. Then try again.";
    public const string NoCardProgram = "scdaemon is missing.";
    public const string AgentNotStarted = "gpg-agent did not start.";

    /// <summary>Time without another attempt after a failed repair, so a missing key does not cause a restart per connection.</summary>
    private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(10);
    /// <summary>Requests that waited for a repair trust one that finished this recently.</summary>
    private static readonly TimeSpan Freshness = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan AgentWait = TimeSpan.FromSeconds(5);

    private readonly Lock _lock = new();
    private DateTimeOffset _lastFailure = DateTimeOffset.MinValue, _lastCardRepair = DateTimeOffset.MinValue;

    /// <summary>A repair starts. The text says what is being done.</summary>
    public event Action<string>? Started;
    public event Action<RepairResult>? Finished;

    public byte[] Query(byte[] message, Func<bool>? cancelled = null)
    {
        var begin = time.GetUtcNow();
        byte[] reply;
        try
        {
            reply = query(message);
        }
        catch (AgentNotFoundException) when (StartAgent())
        {
            reply = query(message);
        }

        if (cancelled?.Invoke() == true) return reply;

        var failed = AgentMessage.Type(reply) == AgentMessage.Failure;
        var repeat = AgentMessage.Type(message) switch
        {
            AgentMessage.RequestIdentities => (failed || HasNoKeys(reply)) && RepairCard(begin, signing: false),
            AgentMessage.SignRequest => failed && RepairCard(begin, signing: true),
            _ => false,
        };
        return repeat ? query(message) : reply;
    }

    /// <summary>Restarts gpg-agent and scdaemon in any case.</summary>
    public RepairResult RestartNow()
    {
        lock (_lock)
        {
            Started?.Invoke("Restarting gpg-agent");
            return RestartAgent();
        }
    }

    private static bool HasNoKeys(byte[] reply) =>
        AgentMessage.Type(reply) == AgentMessage.IdentitiesAnswer && reply.Length >= 9
        && BinaryPrimitives.ReadUInt32BigEndian(reply.AsSpan(5)) == 0;

    private bool StartAgent()
    {
        lock (_lock)
        {
            if (gpg.WaitForAgent(TimeSpan.Zero)) return true; // another request already started it
            if (CoolingDown) return false;
            Started?.Invoke("gpg-agent is not running, starting it");
            gpg.LaunchAgent();
            return gpg.WaitForAgent(AgentWait)
                ? Done("gpg-agent was started", cardChecked: false).Ok
                : Failed(AgentNotStarted).Ok;
        }
    }

    /// <summary>
    /// Reconnects scdaemon to the key and says whether to repeat the request. A failed signature with an
    /// answering key is most likely a declined PIN prompt, so repeating it would only ask again.
    /// </summary>
    private bool RepairCard(DateTimeOffset requestBegin, bool signing)
    {
        lock (_lock)
        {
            var fresh = time.GetUtcNow() - _lastCardRepair < Freshness;
            if (fresh && (!signing || requestBegin < _lastCardRepair)) return true;
            if (CoolingDown) return false;

            if (gpg.CardPresent()) return !signing;
            if (gpg.CardProgramMissing) return Failed(NoCardProgram).Ok;

            // gpg-agent 2.2 answers the first command after scdaemon died with "Broken pipe" and reconnects
            // on the next one, so look twice before restarting anything.
            if (LookAgain()) return Done("scdaemon reconnected", cardChecked: true).Ok;

            Started?.Invoke("The YubiKey does not answer, restarting scdaemon");
            gpg.RestartScdaemon();
            if (gpg.CardPresent() || LookAgain()) return Done("scdaemon was restarted", cardChecked: true).Ok;

            Started?.Invoke("The YubiKey still does not answer, restarting gpg-agent");
            return RestartAgent().Ok;
        }
    }

    private RepairResult RestartAgent()
    {
        gpg.RestartAgent();
        if (!gpg.WaitForAgent(AgentWait)) return Failed(AgentNotStarted);
        return gpg.CardPresent() ? Done("gpg-agent was restarted", cardChecked: true) : Failed(gpg.CardProgramMissing ? NoCardProgram : KeyNotFound);
    }

    private bool LookAgain()
    {
        sleep(TimeSpan.FromMilliseconds(300));
        return gpg.CardPresent();
    }

    private bool CoolingDown => time.GetUtcNow() - _lastFailure < Cooldown;

    private RepairResult Done(string message, bool cardChecked)
    {
        _lastFailure = DateTimeOffset.MinValue;
        if (cardChecked) _lastCardRepair = time.GetUtcNow();
        return Report(new(true, message));
    }

    private RepairResult Failed(string message)
    {
        _lastFailure = time.GetUtcNow();
        return Report(new(false, message));
    }

    private RepairResult Report(RepairResult result)
    {
        Finished?.Invoke(result);
        return result;
    }
}
