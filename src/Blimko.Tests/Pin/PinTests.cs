using System.IO.Pipes;
using System.Text;
using Blimko.Install;
using Blimko.Pin;
using Blimko.Ssh;
using Blimko;

/// <summary>A PIN window that answers by itself.</summary>
internal sealed class FakePrompt(params Func<Prompt, CancellationToken, PromptAnswer>[] answers) : IPromptWindow
{
    public List<Prompt> Seen = [];
    public Secret? Last;
    public PromptAnswer Ask(Prompt prompt, CancellationToken stop)
    {
        Seen.Add(prompt);
        var a = answers[Math.Min(Seen.Count, answers.Length) - 1](prompt, stop);
        Last = a.Pin ?? Last;
        return a;
    }
    public static Func<Prompt, CancellationToken, PromptAnswer> Pin(string pin) => (_, _) => PromptAnswer.Entered(Secret.From(Encoding.UTF8.GetBytes(pin)));
    public static Func<Prompt, CancellationToken, PromptAnswer> Says(PromptResult result) => (_, _) => new(result);
    public static Func<Prompt, CancellationToken, PromptAnswer> Fails(string message = "no window") => (_, _) => throw new InvalidOperationException(message);
}

/// <summary>Stands for the original PIN program. It keeps what it was told.</summary>
internal sealed class FakeOriginal : IPinProgram
{
    private readonly AnonymousPipeServerStream _toIt = new(PipeDirection.Out), _fromIt = new(PipeDirection.In);
    public List<string> Told = [];
    public bool Disposed;
    public Stream Input => _toIt;
    public Stream Output => _fromIt;
    public FakeOriginal(string pin = "from the original")
    {
        var input = new AnonymousPipeClientStream(PipeDirection.In, _toIt.ClientSafePipeHandle);
        var output = new AnonymousPipeClientStream(PipeDirection.Out, _fromIt.ClientSafePipeHandle);
        _ = Task.Run(() =>
        {
            using var w = new StreamWriter(output, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
            using var r = new StreamReader(input);
            w.WriteLine("OK I am the original");
            while (r.ReadLine() is { } line)
            {
                Told.Add(line);
                if (line.StartsWith("GETPIN")) w.Write($"S PIN_REPEATED\nD {pin}\nOK\n");
                else if (line == "SETNEWTHING") w.Write("ERR 83886355 Unknown IPC command <Pinentry>\n");
                else w.WriteLine("OK");
                if (line == "BYE") return;
            }
        });
    }
    public void Dispose() { Disposed = true; _toIt.Dispose(); _fromIt.Dispose(); }
}

public class PinSessionTests
{
    private readonly List<string> _log = [];
    private FakeOriginal? _original;

    /// <summary>Runs a whole conversation and returns what gpg-agent hears, without the greeting.</summary>
    private string[] Talk(IPromptWindow window, params string[] commands) => Talk(window, () => _original = new FakeOriginal(), commands);

    private string[] Talk(IPromptWindow window, Func<IPinProgram?> original, params string[] commands)
    {
        using var output = new MemoryStream();
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(string.Concat(commands.Select(c => c + "\n"))));
        // The end of the input also means that gpg-agent is gone, so it must only come after the answers.
        new PinSession(new EndsLate(input, output, commands.Length), output, window, original, _log.Add).Run();
        return Encoding.UTF8.GetString(output.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries)[1..];
    }

    private sealed class EndsLate(Stream inner, MemoryStream output, int commands) : Stream
    {
        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = inner.Read(buffer, offset, count);
            for (var i = 0; n == 0 && i < 300; i++)
            {
                byte[] said;
                try { said = output.ToArray(); } catch (IndexOutOfRangeException) { continue; }
                if (Encoding.UTF8.GetString(said).Split('\n').Count(l => l == "OK" || l.StartsWith("OK ") || l.StartsWith("ERR ")) > commands) break;
                Thread.Sleep(10);
            }
            return n;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static string[] Sample(string name, char who) =>
        [.. File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Samples", "pinentry", name + ".txt"), Encoding.Latin1).Where(l => l.StartsWith(who + ": ")).Select(l => l[3..])];

    public static TheoryData<string> Recorded => ["sign", "wrong", "cancel", "confirm", "new-key-again"];

    [Theory]
    [MemberData(nameof(Recorded))]
    public void Recorded_conversation_gets_the_same_answers(string name)
    {
        var window = name switch
        {
            "cancel" => new FakePrompt(FakePrompt.Says(PromptResult.Cancelled)),
            "confirm" => new FakePrompt(FakePrompt.Says(PromptResult.Ok)),
            "wrong" => new FakePrompt(FakePrompt.Pin("not it")),
            _ => new FakePrompt(FakePrompt.Pin("invented%pass phrase")),
        };
        static string[] Without(string[] lines) => [.. lines.Where(l => l != "D blimko" && l != "D 0.1.0" && l != "D 4711" && l != "D " + Environment.ProcessId).Select(l => l.StartsWith("OK ") ? "OK" : l)];
        Assert.Equal(Without(Sample(name, 'S')[1..]), Without(Talk(window, Sample(name, 'C'))));
        Assert.Null(_original);
    }

    [Fact]
    public void Self_test_is_cancelled_without_a_window() =>
        Assert.Contains(SelfTest(OperatingSystem.IsLinux() ? ":9" : null), s => s.Contains("Operation cancelled"));

    [LinuxFact]
    public void Self_test_without_a_display_says_so() =>
        Assert.Contains(SelfTest(""), s => s.Contains("No window"));

    /// <summary>A window, even one that never shows, pushes the windows of whoever runs the self-test behind others.</summary>
    /// <param name="display">What DISPLAY says while the test runs, or null to leave it alone.</param>
    private string[] SelfTest(string? display)
    {
        var window = PinProgram.Window(test: true, (_, _, _) => throw new InvalidOperationException("a window opened"), controlPipe: null, othersUseGnuPg: () => false);
        var before = display is null ? null : Unix.Variable("DISPLAY");
        if (display is not null) Unix.setenv("DISPLAY", display, 1);
        try { return Talk(window, () => null, "SETDESC Test", "SETPROMPT PIN", "GETPIN", "BYE"); }
        finally { if (display is not null) Unix.setenv("DISPLAY", before ?? "", 1); }
    }

    [Fact]
    public void Window_gets_the_texts_and_each_error_only_once()
    {
        var w = new FakePrompt(FakePrompt.Pin("1"));
        Talk(w, Sample("wrong", 'C'));
        Assert.Equal(3, w.Seen.Count);
        Assert.Equal(PromptKind.Pin, w.Seen[0].Kind);
        Assert.StartsWith("Please enter the passphrase to unlock the OpenPGP secret key:\n\"Throwaway Test <test@example.invalid>\"\n", w.Seen[0].Description);
        Assert.Equal(("Passphrase:", null, "_OK"), (w.Seen[0].Label, w.Seen[0].Error, w.Seen[0].Ok));
        Assert.Equal(["Bad Passphrase (try 2 of 3)", "Bad Passphrase (try 3 of 3)"], w.Seen.Skip(1).Select(p => p.Error));

        w = new FakePrompt(FakePrompt.Pin("1"));
        Talk(w, "SETERROR no", "GETPIN", "GETPIN");
        Assert.Equal(["no", null], w.Seen.Select(p => p.Error));
    }

    [Fact]
    public void Texts_are_unescaped_as_utf8()
    {
        var w = new FakePrompt(FakePrompt.Says(PromptResult.Ok));
        Talk(w, "SETDESC 100%25 J%C3%BCrgen%0Atwo", "SETTITLE J\u00fcrgen", "setok Go", "SETNOTOK No", "SETCANCEL Stop", "SETTIMEOUT 30", "CONFIRM");
        var p = w.Seen.Single();
        Assert.Equal(("100% Jürgen\ntwo", "Jürgen", "Go", "No", "Stop", 30), (p.Description, p.Title, p.Ok, p.NotOk, p.Cancel, p.Timeout?.TotalSeconds));
    }

    [Theory]
    [InlineData("pass%word", "D pass%25word")]
    [InlineData("a\rb\nc", "D a%0Db%0Ac")]
    [InlineData("Jürgen + 1", "D Jürgen + 1")]
    [InlineData("", null)]
    public void Pin_is_escaped(string pin, string? line) =>
        Assert.Equal(line is null ? ["OK"] : [line, "OK"], Talk(new FakePrompt(FakePrompt.Pin(pin)), "GETPIN"));

    [Fact]
    public void Long_password_is_split_into_lines_the_protocol_allows()
    {
        var pin = string.Concat(Enumerable.Repeat("%1234567", 300));
        var lines = Talk(new FakePrompt(FakePrompt.Pin(pin)), "GETPIN");
        Assert.All(lines, l => Assert.True(l.Length < 1000));
        Assert.Equal(pin, Uri.UnescapeDataString(string.Concat(lines[..^1].Select(l => l[2..]))));
    }

    [Theory]
    [InlineData("GETPIN", PromptResult.Cancelled, 99)]
    [InlineData("GETPIN", PromptResult.TimedOut, 99)]
    [InlineData("CONFIRM", PromptResult.Cancelled, 99)]
    [InlineData("CONFIRM", PromptResult.NotOk, 114)]
    public void Refusals_have_the_codes_gpg_agent_knows(string command, PromptResult result, int code) =>
        Assert.StartsWith($"ERR {(5 << 24) + code} ", Assert.Single(Talk(new FakePrompt(FakePrompt.Says(result)), command)));

    [Theory]
    [InlineData("CONFIRM", PromptKind.Confirm)]
    [InlineData("CONFIRM --one-button", PromptKind.Message)]
    [InlineData("MESSAGE", PromptKind.Message)]
    public void Confirmations_and_messages(string command, PromptKind kind)
    {
        var w = new FakePrompt(FakePrompt.Says(PromptResult.Ok));
        Assert.Equal(["OK"], Talk(w, command));
        Assert.Equal(kind, w.Seen.Single().Kind);
    }

    [Fact]
    public void Reset_forgets_the_texts_but_not_the_options()
    {
        var w = new FakePrompt(FakePrompt.Says(PromptResult.Ok));
        Talk(w, "OPTION default-ok=Gut", "SETDESC a", "SETOK b", "RESET", "CONFIRM");
        Assert.Equal((null, "Gut"), (w.Seen[0].Description, w.Seen[0].Ok));
    }

    [Fact]
    public void Password_cache_is_never_used()
    {
        var said = Talk(new FakePrompt(FakePrompt.Pin("1")), "OPTION allow-external-password-cache", "SETKEYINFO n/ABC", "GETPIN");
        Assert.DoesNotContain(said, l => l.Contains("PASSWORD_FROM_CACHE"));
    }

    [Fact]
    public async Task Window_is_told_when_gpg_agent_is_gone()
    {
        using var toUs = new AnonymousPipeServerStream(PipeDirection.Out);
        var input = new AnonymousPipeClientStream(PipeDirection.In, toUs.ClientSafePipeHandle);
        var asked = new TaskCompletionSource();
        var w = new FakePrompt((_, stop) => { asked.SetResult(); stop.WaitHandle.WaitOne(TimeSpan.FromSeconds(10)); return new(stop.IsCancellationRequested ? PromptResult.Cancelled : PromptResult.Ok); });
        using var output = new MemoryStream();
        var run = Task.Run(() => new PinSession(input, output, w, () => null, _log.Add).Run());
        toUs.Write("GETPIN\n"u8);
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(5));
        toUs.Dispose();
        await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains($"ERR {(5 << 24) + 99}", Encoding.UTF8.GetString(output.ToArray()));
    }

    [Fact]
    public void Failed_window_hands_over_with_everything_said_before()
    {
        var said = Talk(new FakePrompt(FakePrompt.Fails()), "OPTION no-grab", "SETDESC x", "SETPROMPT PIN", "GETPIN", "SETERROR again", "GETPIN", "BYE");
        Assert.Equal(["OPTION no-grab", "SETDESC x", "SETPROMPT PIN", "GETPIN", "SETERROR again", "GETPIN", "BYE"], _original!.Told);
        Assert.Equal(["OK", "OK", "OK", "S PIN_REPEATED", "D from the original", "OK", "OK", "S PIN_REPEATED", "D from the original", "OK", "OK"], said);
        Assert.True(_original.Disposed);
    }

    [Fact]
    public void Unknown_command_hands_over()
    {
        var said = Talk(new FakePrompt(FakePrompt.Pin("1")), "SETDESC x", "SETNEWTHING 1", "GETPIN");
        Assert.Equal(["SETDESC x", "SETNEWTHING 1", "GETPIN"], _original!.Told);
        Assert.Contains("D from the original", said);
    }

    [Fact]
    public void New_password_goes_to_the_original()
    {
        var w = new FakePrompt(FakePrompt.Pin("1"));
        var said = Talk(w, Sample("new-key", 'C'));
        Assert.Empty(w.Seen);
        Assert.Equal(Sample("new-key", 'C').Where(c => !c.StartsWith("GETINFO")), _original!.Told);
        Assert.Contains("S PIN_REPEATED", said);
    }

    [Fact]
    public void Window_that_fails_later_does_not_repeat_an_old_error()
    {
        Talk(new FakePrompt(FakePrompt.Pin("1"), FakePrompt.Fails()), "SETDESC x", "SETERROR old", "GETPIN", "SETDESC y", "GETPIN");
        Assert.Equal(["SETDESC x", "SETDESC y", "GETPIN"], _original!.Told);
    }

    [Fact]
    public void Without_an_original_there_is_an_error_and_the_session_goes_on()
    {
        var said = Talk(new FakePrompt(FakePrompt.Fails(), FakePrompt.Pin("1")), () => null, "GETPIN", "SETNEWTHING", "GETPIN");
        Assert.StartsWith("ERR ", said[0]);
        Assert.StartsWith($"ERR {(5 << 24) + 275} ", said[1]);
        Assert.Equal(["D 1", "OK"], said[2..]);
    }

    [Fact]
    public void Original_is_a_real_program_that_ends_with_the_session()
    {
        // Reads lines and answers them, without a window.
        const string script = "[Console]::Out.Write(\"OK hello`n\"); while ($null -ne ($l = [Console]::In.ReadLine())) { if ($l -eq 'GETPIN') { [Console]::Out.Write(\"D real`n\") }; [Console]::Out.Write(\"OK`n\") }; Start-Sleep 60";
        var shell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        string[] arguments = ["-NoProfile", "-NonInteractive", "-Command", script];
        if (!OperatingSystem.IsWindows()) (shell, arguments) = ("/bin/sh", ["-c", "echo OK hello; while read -r l; do [ \"$l\" = GETPIN ] && echo D real; echo OK; done; sleep 60"]);
        OriginalPin? program = null;
        var said = Talk(new FakePrompt(FakePrompt.Fails()), () => program = OriginalPin.Start(shell, _log.Add, arguments), "SETDESC x", "GETPIN");
        Assert.Equal(["OK", "D real", "OK"], said);
        Assert.True(SpinWait.SpinUntil(() => !Alive(program!.ProcessId), 5000));
        static bool Alive(int id) { try { using var p = System.Diagnostics.Process.GetProcessById(id); return !p.HasExited; } catch (ArgumentException) { return false; } }
    }

    [Fact]
    public void Original_that_is_not_there_is_null() => Assert.Null(OriginalPin.Start(@"C:\not\there\pinentry.exe", _log.Add));

    [Fact]
    public void Log_never_contains_what_was_entered()
    {
        const string secret = "S3cret-Pin";
        Talk(new FakePrompt(FakePrompt.Pin(secret)), "SETDESC x", "GETPIN", "BYE");
        Talk(new FakePrompt(FakePrompt.Pin(secret), FakePrompt.Fails("I saw " + secret)), () => new FakeOriginal(secret), "GETPIN", "GETPIN", "BYE");
        Talk(new FakePrompt(FakePrompt.Fails(secret)), () => throw new IOException(secret), "GETPIN");
        Talk(new FakePrompt(FakePrompt.Pin(secret)), () => null, "D " + secret, secret, "SETNEWTHING " + secret);
        Assert.NotEmpty(_log);
        Assert.DoesNotContain(_log, l => l.Contains(secret, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Entered_pin_is_cleared_after_it_was_passed_on()
    {
        var w = new FakePrompt(FakePrompt.Pin("1234"));
        Talk(w, "GETPIN");
        Assert.True(w.Last!.IsCleared);
    }
}
