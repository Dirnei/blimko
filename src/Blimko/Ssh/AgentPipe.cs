using System.IO.Pipes;
using Blimko.Link;

namespace Blimko.Ssh;

/// <summary>Another bridge already serves the pipe.</summary>
public sealed class AlreadyRunningException() : Exception("Blimko's bridge is already running.");

/// <summary>The pipe exists, but it is not ours.</summary>
public sealed class ForeignPipeException(string message) : Exception(message);

/// <summary>
/// The named pipe or socket for SSH clients. Several instances wait at any time, because Windows refuses clients
/// that connect while none is waiting.
/// </summary>
public sealed class AgentPipe
{
    private const int Waiting = 16;
    private readonly string _name;
    private readonly Func<Stream, int, CancellationToken, Task> _serve;
    private readonly Action<string> _log;
    private readonly FileStream? _only;
    private readonly System.Collections.Concurrent.ConcurrentQueue<NamedPipeServerStream> _ready = new();

    /// <exception cref="AlreadyRunningException"/>
    /// <exception cref="ForeignPipeException"/>
    public AgentPipe(string name, Func<Stream, int, CancellationToken, Task> serve, Action<string> log)
    {
        (_name, _serve, _log) = (name, serve, log);
        if (!OperatingSystem.IsWindows())
        {
            // A socket file can be left over, and .NET just replaces it. So the lock decides who is the first.
            _only = Unix.Claim(name + ".lock") ?? throw new AlreadyRunningException();
            while (_ready.Count < Waiting) _ready.Enqueue(Create());
            return;
        }
        try { _ready.Enqueue(Create(PipeOptions.FirstPipeInstance)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) 
        {
            // Windows gives the same answer for our own bridge and for another user's program, so ask who it is.
            try { UserPipe.ConnectAsync(name, 1000).GetAwaiter().GetResult().Dispose(); }
            catch (UnauthorizedAccessException) { throw new ForeignPipeException($"Another user's program holds the pipe {name}, so SSH cannot use Blimko: {e.Message}"); }
            catch (Exception busy) when (busy is IOException or TimeoutException) { }
            throw new AlreadyRunningException();
        }
        // All of them now, so that not even the first clients after the start are refused.
        while (_ready.Count < Waiting) _ready.Enqueue(Create());
    }

    public async Task RunAsync(CancellationToken ct)
    {
        await Task.WhenAll(Enumerable.Range(0, Waiting).Select(_ => AcceptAsync(ct))).ConfigureAwait(false);
        if (_only is not null) await _only.DisposeAsync().ConfigureAwait(false);
    }

    private NamedPipeServerStream Create(PipeOptions extra = 0) =>
        new(_name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | extra, AgentMessage.MaxLength, AgentMessage.MaxLength);

    private async Task AcceptAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = _ready.TryDequeue(out var ready) ? ready : Create();
                await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                var client = pipe;
                pipe = null;
                _ = Task.Run(() => ServeAsync(client, ct), CancellationToken.None);
            }
            catch (OperationCanceledException) { }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _log("agent pipe: " + e.Message);
                await Task.Delay(200, ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
            finally
            {
                if (pipe is not null) await pipe.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        await using (pipe.ConfigureAwait(false))
        {
            try
            {
                await _serve(pipe, UserPipe.ClientOf(pipe), ct).ConfigureAwait(false);
            }
            catch (InvalidDataException e) { _log("closed a connection: " + e.Message); }
            catch (Exception e) when (e is IOException or OperationCanceledException) { } // the client is gone
            catch (Exception e) { _log("a connection failed: " + e); }
        }
    }
}
