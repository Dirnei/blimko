using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Blimko.Install;
using Blimko.Ssh;

namespace Blimko.Pin;

/// <summary>
/// One conversation with gpg-agent, which speaks the line-based Assuan protocol with its PIN program. Whatever
/// Blimko cannot show itself goes to the original PIN program, which first hears everything said so far.
/// The log only gets fixed texts, because any line could contain something secret.
/// </summary>
public sealed class PinSession(Stream input, Stream output, IPromptWindow window, Func<IPinProgram?> startOriginal, Action<string> log)
{
    private const int MaxLine = 64 * 1024, MaxData = 900; // a line of the protocol has at most 1000 bytes
    private const int NoWindow = 1, Cancelled = 99, NotConfirmed = 114, UnknownCommand = 275, WrongParameter = 280;

    private readonly BlockingCollection<byte[]> _chunks = [];
    private readonly CancellationTokenSource _gone = new();
    private readonly List<(string Command, byte[] Line)> _said = [];
    private readonly Dictionary<string, string> _options = [], _texts = [];
    private byte[] _rest = [];

    /// <summary>Returns when gpg-agent says goodbye or closes the connection.</summary>
    public void Run()
    {
        new Thread(ReadInput) { IsBackground = true, Name = "gpg-agent" }.Start();
        Say("OK Pleased to meet you");
        while (NextLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var space = Array.IndexOf(line, (byte)' ');
            var command = Encoding.ASCII.GetString(line, 0, space < 0 ? line.Length : space).ToUpperInvariant();
            var argument = space < 0 ? "" : Unescape(line.AsSpan(space + 1)).TrimStart(' ');
            switch (command)
            {
                case "BYE":
                    Say("OK closing connection");
                    return;
                case "NOP":
                    Say("OK");
                    break;
                case "RESET":
                    _texts.Clear();
                    _said.RemoveAll(s => s.Command != "OPTION");
                    Say("OK");
                    break;
                case "OPTION":
                    // This includes the offer to use a password store, which Blimko never does.
                    var parts = argument.Split('=', 2);
                    _options[parts[0].Trim()] = parts.Length > 1 ? parts[1].TrimStart() : "";
                    Remember(command, line);
                    break;
                case "SETTITLE" or "SETDESC" or "SETPROMPT" or "SETERROR" or "SETOK" or "SETNOTOK" or "SETCANCEL" or "SETTIMEOUT" or "SETKEYINFO"
                    or "SETREPEAT" or "SETREPEATERROR" or "SETREPEATOK" or "SETQUALITYBAR" or "SETQUALITYBAR_TT" or "SETGENPIN" or "SETGENPIN_TT":
                    _texts[command] = argument;
                    Remember(command, line);
                    break;
                case "GETINFO":
                    Inform(argument);
                    break;
                case "GETPIN" when _texts.ContainsKey("SETREPEAT"): // a new password, with rules of its own
                    if (HandOver(line)) return;
                    Fail(NoWindow, "No window");
                    break;
                case "GETPIN" or "CONFIRM" or "MESSAGE":
                    var kind = command == "GETPIN" ? PromptKind.Pin
                        : command == "MESSAGE" || argument.Contains("--one-button") ? PromptKind.Message : PromptKind.Confirm;
                    if (Ask(kind)) break;
                    if (HandOver(line)) return;
                    Fail(NoWindow, "No window");
                    break;
                default:
                    log("PIN: unknown command");
                    if (HandOver(line)) return;
                    Fail(UnknownCommand, "Unknown IPC command");
                    break;
            }
        }
    }

    /// <summary>Returns false when the window failed.</summary>
    private bool Ask(PromptKind kind)
    {
        string? Text(string name, string? option = null) =>
            _texts.TryGetValue(name, out var t) ? t : option is not null && _options.TryGetValue(option, out var o) ? o : null;
        PromptAnswer answer;
        try
        {
            answer = window.Ask(new()
            {
                Kind = kind, Title = Text("SETTITLE"), Description = Text("SETDESC"), Error = Text("SETERROR"),
                Label = Text("SETPROMPT", "default-prompt"), Ok = Text("SETOK", "default-ok"), NotOk = Text("SETNOTOK"), Cancel = Text("SETCANCEL", "default-cancel"),
                Timeout = int.TryParse(Text("SETTIMEOUT"), out var seconds) && seconds > 0 ? TimeSpan.FromSeconds(seconds) : null,
            }, _gone.Token);
        }
        catch (Exception e)
        {
            log("PIN: the window failed with " + e.GetType().Name); // not the message, it could contain anything
            return false;
        }

        // An error belongs to one prompt only.
        _texts.Remove("SETERROR");
        _said.RemoveAll(s => s.Command == "SETERROR");
        using var pin = answer.Pin;
        switch (answer.Result)
        {
            case PromptResult.Ok:
                if (kind == PromptKind.Pin && pin is not null) SendPin(pin.Bytes);
                Say("OK");
                break;
            case PromptResult.NotOk:
                Fail(NotConfirmed, "Not confirmed");
                break;
            default:
                Fail(Cancelled, "Operation cancelled");
                break;
        }
        return true;
    }

    private void SendPin(ReadOnlySpan<byte> pin)
    {
        while (pin.Length > 0)
        {
            using var line = new Secret(MaxData + 8);
            line.Add("D "u8);
            var i = 0;
            for (; i < pin.Length && line.Bytes.Length < MaxData; i++)
                switch (pin[i])
                {
                    case (byte)'%': line.Add("%25"u8); break;
                    case (byte)'\r': line.Add("%0D"u8); break;
                    case (byte)'\n': line.Add("%0A"u8); break;
                    default: line.Add(pin[i]); break;
                }
            line.Add((byte)'\n');
            output.Write(line.Bytes);
            pin = pin[i..];
        }
    }

    private void Inform(string what)
    {
        var text = what.Trim() switch { "pid" => Environment.ProcessId.ToString(), "version" => Log.Version, "flavor" => "blimko", "ttyinfo" => "", _ => null };
        if (text is null) { Fail(WrongParameter, "IPC parameter error"); return; }
        if (text.Length > 0) Say("D " + text);
        Say("OK");
    }

    /// <summary>Lets the original PIN program finish the conversation. Returns false when it cannot be started.</summary>
    private bool HandOver(byte[] line)
    {
        IPinProgram? program = null;
        try
        {
            program = startOriginal();
            if (program is null) { log("PIN: the original PIN program is not available"); return false; }
            SkipAnswer(program.Output); // its greeting
            foreach (var (_, said) in _said)
            {
                Send(program.Input, said);
                SkipAnswer(program.Output);
            }
            Send(program.Input, line);
        }
        catch (Exception e)
        {
            log("PIN: the original PIN program failed with " + e.GetType().Name);
            program?.Dispose();
            return false;
        }

        log("PIN: the original PIN program took over");
        using (program)
        {
            var ended = new ManualResetEventSlim();
            new Thread(() => PassOn(program, ended)) { IsBackground = true }.Start();
            var buffer = GC.AllocateUninitializedArray<byte>(4096, pinned: true); // the PIN passes through it
            try
            {
                for (int n; (n = program.Output.Read(buffer)) > 0;)
                {
                    output.Write(buffer, 0, n);
                    output.Flush();
                    CryptographicOperations.ZeroMemory(buffer.AsSpan(0, n));
                }
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException) { }
            finally
            {
                CryptographicOperations.ZeroMemory(buffer);
                ended.Set();
            }
        }
        return true;
    }

    /// <summary>From gpg-agent to the original program.</summary>
    private void PassOn(IPinProgram program, ManualResetEventSlim ended)
    {
        try
        {
            program.Input.Write(_rest);
            program.Input.Flush();
            foreach (var chunk in _chunks.GetConsumingEnumerable())
            {
                program.Input.Write(chunk);
                program.Input.Flush();
            }
            program.Input.Dispose();
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { return; } // it has ended
        // gpg-agent is gone. A window that is still open would ask for a PIN that nobody wants.
        if (!ended.Wait(500)) program.Dispose();
    }

    private static void Send(Stream to, byte[] line)
    {
        to.Write([.. line, (byte)'\n']);
        to.Flush();
    }

    private static void SkipAnswer(Stream from)
    {
        // Byte by byte, so that nothing is taken away from what comes next.
        while (true)
        {
            var line = new StringBuilder();
            for (int b; (b = from.ReadByte()) != '\n'; line.Append((char)b))
                if (b < 0 || line.Length > MaxLine) throw new IOException();
            var text = line.ToString();
            if (text.StartsWith("OK") || text.StartsWith("ERR")) return;
        }
    }

    private void Remember(string command, byte[] line)
    {
        _said.Add((command, line));
        Say("OK");
    }

    /// <summary>The first part of the code says that the error comes from the PIN program.</summary>
    private void Fail(int code, string text) => Say($"ERR {(5 << 24) + code} {text} <Pinentry>");

    private void Say(string line)
    {
        output.Write(Encoding.UTF8.GetBytes(line + "\n"));
        output.Flush();
    }

    private void ReadInput()
    {
        var buffer = new byte[4096];
        try
        {
            for (int n; (n = input.Read(buffer, 0, buffer.Length)) > 0;) _chunks.Add(buffer[..n]);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { }
        _chunks.CompleteAdding();
        _gone.Cancel();
    }

    private byte[]? NextLine()
    {
        while (true)
        {
            var end = Array.IndexOf(_rest, (byte)'\n');
            if (end >= 0)
            {
                var line = _rest[..end];
                _rest = _rest[(end + 1)..];
                return line is [.., (byte)'\r'] ? line[..^1] : line;
            }
            if (_rest.Length > MaxLine || !_chunks.TryTake(out var more, Timeout.Infinite)) return null;
            _rest = [.. _rest, .. more];
        }
    }

    private static string Unescape(ReadOnlySpan<byte> text)
    {
        var bytes = new List<byte>(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '%' && i + 2 < text.Length && Hex(text[i + 1]) is >= 0 and var high && Hex(text[i + 2]) is >= 0 and var low)
            {
                bytes.Add((byte)(high * 16 + low));
                i += 2;
            }
            else bytes.Add(text[i]);
        }
        return Encoding.UTF8.GetString([.. bytes]);

        static int Hex(byte b) => char.IsAsciiHexDigit((char)b) ? Convert.ToInt32(((char)b).ToString(), 16) : -1;
    }
}
