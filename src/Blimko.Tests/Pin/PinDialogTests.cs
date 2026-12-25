using System.Text;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Blimko.Pin;
using Blimko.Ssh;
using Blimko.Link;
using Blimko;

/// <summary>The PIN window of Linux and macOS. It works the same on every system, so it is tested on every system.</summary>
public class PinDialogTests
{
    private static readonly Prompt Card = new() { Description = "Please unlock the card\n\nNumber: 0000 00000000", Label = "PIN" };
    private static readonly WaitingRequest Git = new(1, true, "Git", null, "git", "github.com") { StartedBy = "GitKraken" };

    private static (PinDialog Window, Task<PromptAnswer> Answer) Open(Prompt p, PromptText? text = null, bool dark = false, CancellationToken stop = default)
    {
        var w = new PinDialog(p, text ?? PromptText.From(p, [Git], others: false), dark ? Palette.Dark : Palette.Light);
        var answer = w.AskAsync(p.Timeout, stop);
        Screen.Settle(w);
        return (w, answer);
    }

    private static void Type(PinDialog w, string text) { foreach (var c in text) w.KeyTextInput(c.ToString()); }
    private static void Press(PinDialog w, PhysicalKey key, RawInputModifiers with = default) => w.KeyPressQwerty(key, with); // the window may be closed before the key is released

    [Fact]
    public void Typing_and_Enter_give_the_pin_and_leave_nothing() => Screen.Run(async () =>
    {
        var (w, answer) = Open(Card);
        Assert.True(w.Field!.IsFocused);
        Type(w, "invented-äß€x");
        Press(w, PhysicalKey.Backspace);
        Press(w, PhysicalKey.Enter);
        var a = await answer;
        Assert.Equal(PromptResult.Ok, a.Result);
        Assert.Equal("invented-äß€", Encoding.UTF8.GetString(a.Pin!.Bytes));
        Assert.True(w.Field.IsCleared);
        Assert.False(w.IsVisible);
        a.Pin.Dispose();
        Assert.True(a.Pin.IsCleared);
    });

    [Fact]
    public void Empty_pin_is_a_slip_but_an_empty_password_is_not() => Screen.Run(async () =>
    {
        var (w, answer) = Open(Card);
        Press(w, PhysicalKey.Enter);
        Assert.False(answer.IsCompleted);
        Press(w, PhysicalKey.Escape);
        Assert.Equal(PromptResult.Cancelled, (await answer).Result);

        (w, answer) = Open(new() { Description = "Enter the passphrase", Label = "Passphrase" });
        Press(w, PhysicalKey.Enter);
        Assert.Equal((PromptResult.Ok, 0), ((await answer).Result, (await answer).Pin!.Bytes.Length));
    });

    [Fact]
    public void What_was_typed_is_gone_after_every_way_to_close() => Screen.Run(async () =>
    {
        using var stop = new CancellationTokenSource();
        foreach (var close in new Action<PinDialog>[] { w => Press(w, PhysicalKey.Escape), w => w.Close(), _ => stop.Cancel() })
        {
            var (w, answer) = Open(Card, stop: stop.Token);
            Type(w, "secret");
            Assert.False(w.Field!.IsCleared);
            close(w);
            Assert.Equal(PromptResult.Cancelled, (await answer.WaitAsync(TimeSpan.FromSeconds(5))).Result);
            Assert.True(w.Field.IsCleared);
        }
        var (late, waits) = Open(Card with { Timeout = TimeSpan.FromMilliseconds(50) });
        Type(late, "secret");
        Assert.Equal(PromptResult.TimedOut, (await waits.WaitAsync(TimeSpan.FromSeconds(5))).Result);
        Assert.True(late.Field!.IsCleared);
    });

    [Fact]
    public void Question_has_three_answers() => Screen.Run(async () =>
    {
        foreach (var (content, result) in new[] { ("_Yes", PromptResult.Ok), ("_No", PromptResult.NotOk), ("_Stop", PromptResult.Cancelled) })
        {
            var (w, answer) = Open(new() { Kind = PromptKind.Confirm, Description = "Really?", Ok = "_Yes", NotOk = "_No", Cancel = "_Stop" });
            var button = Screen.All<Button>(w).Single(b => (b.Content as AccessText)?.Text == content);
            button.Focus();
            Press(w, PhysicalKey.Enter);
            Assert.Equal(result, (await answer).Result);
        }
    });

    [Fact]
    public void Screen_reader_hears_the_name_of_the_field_but_not_the_content() => Screen.Run(async () =>
    {
        var (w, answer) = Open(Card);
        Type(w, "secret");
        var peer = ControlAutomationPeer.CreatePeerForElement(w.Field!);
        Assert.Equal((PromptText.PinLabel, AutomationControlType.Edit), (peer.GetName(), peer.GetAutomationControlType()));
        Assert.Null(peer.GetProvider<Avalonia.Automation.Provider.IValueProvider>());
        w.Close();
        await answer;
    });

    [Theory]
    [InlineData("git", false)]
    [InlineData("git", true)]
    [InlineData("wrong", false)]
    [InlineData("several", true)]
    [InlineData("long", false)]
    public void Both_themes_are_drawn(string name, bool dark) => Screen.Run(async () =>
    {
        var wrong = Card with { Error = "Bad PIN" };
        var text = name switch
        {
            "wrong" => PromptText.From(wrong, [Git], others: false),
            "several" => PromptText.From(Card, [Git, Git with { Id = 2, Program = "ssh", StartedBy = null, Server = "a-server-with-a-rather-long-name.example.com" }], others: false),
            "long" => PromptText.From(Card with { Description = string.Join("\n", Enumerable.Repeat("A line of GnuPG that says a little more than needed", 40)) }, [], others: false),
            _ => null,
        };
        var (w, answer) = Open(Card, text, dark);
        Type(w, "123456");
        Screen.Picture(w, $"pin-dialog-{name}-{(dark ? "dark" : "light")}");
        Assert.InRange(w.Bounds.Height, 200, 640);
        w.Close();
        await answer;
    });
}
