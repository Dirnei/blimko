using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text.Json;
using Blimko.Ssh;
using Blimko.Updates;

namespace Blimko.Link;

/// <summary>Watches the bridge and reconnects by itself. Events come on a background thread.</summary>
public sealed class ControlClient(string pipeName) : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _writing = new(1);
    private readonly ConcurrentDictionary<long, TaskCompletionSource<ControlMessage>> _open = new();
    private NamedPipeClientStream? _pipe;
    private Task _running = Task.CompletedTask;
    private long _lastId;

    public event Action<ControlMessage>? Received;
    public event Action? Disconnected;

    /// <summary>The bridge speaks another protocol version, for example after an incomplete update.</summary>
    public event Action? Incompatible;

    public void Start() => _running = Task.Run(RunAsync);

    /// <summary>Sends a command and waits for its result. Returns a failed result when the bridge is gone.</summary>
    public async Task<ControlMessage> SendAsync(ControlMessage message, TimeSpan? timeout = null)
    {
        var gone = new ControlMessage(ControlMessage.Result) { Ok = false, Text = "Blimko's bridge is not running." };
        var pipe = _pipe;
        if (pipe is null) return gone;
        var id = Interlocked.Increment(ref _lastId);
        var result = _open[id] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await _writing.WaitAsync().ConfigureAwait(false);
            try { await SendAsync(pipe, message with { Id = id }, _stop.Token).ConfigureAwait(false); }
            finally { _writing.Release(); }
            return await result.Task.WaitAsync(timeout ?? TimeSpan.FromSeconds(60)).ConfigureAwait(false);
        }
        catch (TimeoutException) { return gone with { Text = "Blimko's bridge did not answer in time." }; }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException or InvalidOperationException) { return gone; }
        finally { _open.TryRemove(id, out _); }
    }

    /// <summary>Connects once and returns the current state, or null when the bridge is not running.</summary>
    public static async Task<BridgeState?> GetStateAsync(string pipeName, TimeSpan timeout)
    {
        await using var client = new ControlClient(pipeName);
        var state = new TaskCompletionSource<BridgeState>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Received += m => { if (m.Bridge is { } b) state.TrySetResult(b); };
        client.Start();
        try { return await state.Task.WaitAsync(timeout).ConfigureAwait(false); }
        catch (TimeoutException) { return null; }
    }

    /// <summary>
    /// Says that a PIN window opens in this process and asks which signature requests are open. Returns null when the
    /// bridge does not answer in time. Without a process it only asks. The PIN window waits for this, so it does not read the history that the
    /// bridge sends to everyone.
    /// </summary>
    public static async Task<WaitingRequest[]?> OpenRequestsAsync(string pipeName, TimeSpan timeout, int? process) =>
        (await AskAsync(pipeName, new(ControlMessage.OpenRequests) { Process = process }, timeout).ConfigureAwait(false))?.Requests;

    /// <param name="cancelled">The request that the user cancelled in the window, or null.</param>
    public static Task PromptClosedAsync(string pipeName, TimeSpan timeout, int process, long? cancelled = null) =>
        AskAsync(pipeName, new(ControlMessage.PromptClosed) { Process = process, RequestId = cancelled }, timeout);

    private static async Task<ControlMessage?> AskAsync(string pipeName, ControlMessage message, TimeSpan timeout)
    {
        using var stop = new CancellationTokenSource(timeout);
        try
        {
            await using var pipe = await UserPipe.ConnectAsync(pipeName, (int)timeout.TotalMilliseconds, stop.Token).ConfigureAwait(false);
            await SendAsync(pipe, message with { Id = 1 }, stop.Token).ConfigureAwait(false);
            using var reader = new StreamReader(pipe, leaveOpen: true);
            while (await reader.ReadLineAsync(stop.Token).ConfigureAwait(false) is { } line)
                if (line.StartsWith($"{{\"type\":\"{ControlMessage.Result}\"") || line.StartsWith($"{{\"type\":\"{ControlMessage.Unsupported}\""))
                    return JsonSerializer.Deserialize(line, CoreJson.Default.ControlMessage);
        }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException or JsonException) { }
        return null;
    }

    /// <summary>Sends one command on a connection of its own.</summary>
    public static async Task<ControlMessage> SendOnceAsync(string pipeName, ControlMessage message, TimeSpan timeout)
    {
        await using var client = new ControlClient(pipeName);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Received += _ => ready.TrySetResult();
        client.Start();
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        return await client.SendAsync(message, timeout).ConfigureAwait(false);
    }

    internal static async Task SendAsync(Stream pipe, ControlMessage message, CancellationToken ct)
    {
        byte[] line = [.. JsonSerializer.SerializeToUtf8Bytes(message, CoreJson.Default.ControlMessage), (byte)'\n'];
        await pipe.WriteAsync(line, ct).ConfigureAwait(false);
    }

    private async Task RunAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = await UserPipe.ConnectAsync(pipeName, 1000, _stop.Token).ConfigureAwait(false);
                _pipe = pipe;
                using var reader = new StreamReader(pipe, leaveOpen: true);
                while (await reader.ReadLineAsync(_stop.Token).ConfigureAwait(false) is { } line)
                {
                    if (JsonSerializer.Deserialize(line, CoreJson.Default.ControlMessage) is not { } m) continue;
                    if (m.V != ControlMessage.CurrentVersion || m.Type == ControlMessage.Unsupported) Incompatible?.Invoke();
                    if (m.V != ControlMessage.CurrentVersion) continue;
                    if (m.Id is { } id && _open.TryGetValue(id, out var waiting)) waiting.TrySetResult(m);
                    Received?.Invoke(m);
                }
            }
            catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException or JsonException) { }
            _pipe = null;
            foreach (var w in _open.Values) w.TrySetException(new IOException("The bridge is gone."));
            if (_stop.IsCancellationRequested) return;
            Disconnected?.Invoke();
            await Task.Delay(500, _stop.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _running.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }
}
