using System.IO.Pipes;
using Blimko.Link;

namespace Blimko.Install;

/// <summary>Lets a second start of the app, or the commands, reach the running app. Windows has named events for it, the others a socket.</summary>
public sealed class AppSignal : IDisposable
{
    public const string Show = "show", Quit = "quit";
    /// <summary>Looks for an update and installs it. Only test instances listen to it.</summary>
    public const string Update = "update";

    private readonly Dictionary<string, EventWaitHandle> _events = [];
    private readonly CancellationTokenSource _stop = new();
    private FileStream? _only;
    private NamedPipeServerStream? _socket;
    private Task _listening = Task.CompletedTask;

    private AppSignal() { }

    /// <summary>Returns null when the app runs already.</summary>
    public static AppSignal? Claim(Instance instance)
    {
        var s = new AppSignal();
        if (OperatingSystem.IsWindows())
        {
            EventWaitHandle Create(string what, out bool first) => s._events[what] = new(false, EventResetMode.AutoReset, Name(instance, what), out first);
            Create(Quit, out _);
            Create(Show, out var first);
            if (first && !instance.IsDefault) Create(Update, out _);
            if (first) return s;
        }
        else if ((s._only = Unix.Claim(instance.AppPipe + ".lock")) is not null)
        {
            s._socket = Socket(instance.AppPipe); // from now on others can already connect
            s._name = instance.AppPipe;
            return s;
        }
        s.Dispose();
        return null;
    }

    private string _name = "";
    private static string Name(Instance instance, string what) => $@"Local\BlimkoApp{instance.Suffix}-{what}";
    private static NamedPipeServerStream Socket(string name) => new(name, PipeDirection.In, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    /// <param name="received">Called on another thread, also for what came before.</param>
    public void Listen(Action<string> received)
    {
        foreach (var (what, signal) in _events) ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => received(what), null, Timeout.Infinite, false);
        if (_socket is not null) _listening = Task.Run(() => ListenAsync(received));
    }

    private async Task ListenAsync(Action<string> received)
    {
        while (!_stop.IsCancellationRequested)
        {
            var client = _socket!;
            try
            {
                await client.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);
                _socket = Socket(_name); // before the old one ends, or there would be none for a moment
                using var reader = new StreamReader(client);
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                limit.CancelAfter(2000);
                if (await reader.ReadLineAsync(limit.Token).ConfigureAwait(false) is { Length: > 0 } what) received(what);
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or UnauthorizedAccessException) { if (_socket == client) return; }
        }
    }

    public static bool IsRunning(Instance instance)
    {
        if (!OperatingSystem.IsWindows()) return Send(instance, "");
        if (!EventWaitHandle.TryOpenExisting(Name(instance, Quit), out var e)) return false;
        e.Dispose();
        return true;
    }

    /// <summary>Returns false when the app is not running.</summary>
    public static bool Send(Instance instance, string what)
    {
        if (!OperatingSystem.IsWindows())
        {
            if (!File.Exists(instance.AppPipe)) return false;
            try
            {
                using var socket = UserPipe.ConnectAsync(instance.AppPipe, 500).GetAwaiter().GetResult();
                socket.Write(System.Text.Encoding.UTF8.GetBytes(what + "\n"));
                return true;
            }
            catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException) { return false; }
        }
        if (!EventWaitHandle.TryOpenExisting(Name(instance, what), out var signal)) return false;
        using (signal) return signal.Set();
    }

    public void Dispose()
    {
        _stop.Cancel();
        Task.WaitAny([_listening], 2000); // it may just be making the next socket, which would go on answering
        _socket?.Dispose();
        foreach (var e in _events.Values) e.Dispose();
        _only?.Dispose();
    }
}
