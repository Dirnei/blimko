using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text.Json;
using System.Threading.Channels;
using Blimko.Ssh;

namespace Blimko.Link;

/// <summary>Lets the app and the commands watch and control the bridge.</summary>
public sealed class ControlServer(string pipeName, Func<ControlMessage[]> greeting, Func<ControlMessage, Task<ControlMessage>> handle, Action<string> log)
{
    internal const int MaxLine = 4096;
    private readonly ConcurrentDictionary<Channel<ControlMessage>, byte> _clients = new();
    private readonly Lock _publishing = new();

    /// <summary>Sends a message to all connected clients.</summary>
    public void Publish(ControlMessage message) => Publish(() => message);

    /// <summary>Makes a change and sends it. A client that connects meanwhile gets the change once: either in its greeting or as a message.</summary>
    public void Publish(Func<ControlMessage> change)
    {
        lock (_publishing)
        {
            var message = change();
            foreach (var c in _clients.Keys) c.Writer.TryWrite(message);
        }
    }

    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                try { await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false); }
                catch { await pipe.DisposeAsync().ConfigureAwait(false); throw; }
                _ = Task.Run(() => ServeAsync(pipe, ct), CancellationToken.None);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                log("control pipe: " + e.Message);
                await Task.Delay(1000, ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
            catch (OperationCanceledException) { }
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var channel = Channel.CreateBounded<ControlMessage>(1000); // a client that reads nothing loses messages, not the bridge
        await using (pipe.ConfigureAwait(false))
        {
            // Under the lock, so nothing is missed or sent twice between the greeting and the first change.
            lock (_publishing)
            {
                foreach (var m in greeting()) channel.Writer.TryWrite(m);
                _clients.TryAdd(channel, 0);
            }
            var writing = WriteAsync(pipe, channel.Reader, stop.Token);
            try
            {
                using var reader = new StreamReader(pipe, leaveOpen: true);
                while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
                {
                    ControlMessage? message = null;
                    if (line.Length <= MaxLine)
                        try { message = JsonSerializer.Deserialize(line, CoreJson.Default.ControlMessage); }
                        catch (JsonException) { }
                    if (message is null) break;
                    if (message.V != ControlMessage.CurrentVersion)
                    {
                        channel.Writer.TryWrite(new(ControlMessage.Unsupported) { Id = message.Id, Ok = false, Text = "This version of the bridge does not understand the request." });
                        continue;
                    }
                    _ = Task.Run(async () =>
                    {
                        var result = await handle(message).ConfigureAwait(false);
                        channel.Writer.TryWrite(result with { Id = message.Id });
                    }, CancellationToken.None);
                }
            }
            catch (Exception e) when (e is IOException or OperationCanceledException) { }
            finally
            {
                _clients.TryRemove(channel, out _);
                channel.Writer.TryComplete();
                stop.CancelAfter(1000);
                await writing.ConfigureAwait(false);
            }
        }
    }

    private static async Task WriteAsync(Stream pipe, ChannelReader<ControlMessage> messages, CancellationToken ct)
    {
        try
        {
            await foreach (var m in messages.ReadAllAsync(ct).ConfigureAwait(false))
                await ControlClient.SendAsync(pipe, m, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }
    }
}
