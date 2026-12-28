using Blimko.Link;
using Blimko.Pin;
using Blimko.Repair;
using Blimko;

public class PromptTextTests
{
    private const string Card = "Please unlock the card\n\nNumber: 0006 12345678\nHolder: Nobody";
    private static readonly WaitingRequest Git = new(1, false, "Git", null, "git", "github.com", false);
    private static readonly WaitingRequest Ssh = new(2, false, "ssh", "Debian", "deploy", "example.com", false);
    private static Prompt Pin(string? description = Card, string? error = null, string label = "PIN") => new() { Description = description, Error = error, Label = label };

    [Fact]
    public void One_request_that_must_be_it_is_described_with_facts()
    {
        var t = PromptText.From(Pin(), [Git with { StartedBy = "GitKraken" }], others: false);
        Assert.Equal(("PIN required", "", null, null, null), (t.Heading, t.Reason, t.GnuPg, t.Error, t.Warning));
        Assert.Equal([("Program", "GitKraken (Git)"), ("Protocol", "SSH"), ("Server", "github.com"), ("User", "git")], t.Facts);
        Assert.Equal([("Program", "ssh"), ("System", "Debian (WSL)"), ("Protocol", "SSH"), ("Server", "example.com"), ("User", "deploy")], PromptText.From(Pin(), [Ssh], others: false).Facts);
        Assert.Equal([("Program", "Git"), ("Protocol", "SSH signature")], PromptText.From(Pin(), [Git with { FileSignature = true, User = null, Server = null }], others: false).Facts);
        Assert.Equal([("Program", "Unknown"), ("Protocol", "SSH"), ("Server", "Not in known_hosts")], PromptText.From(Pin(), [new(1, false, null, null, null, "SHA256:abc")], others: false).Facts);
        Assert.Equal("Bitte entsperren Sie die Karte", PromptText.From(Pin("Bitte entsperren Sie die Karte"), [Git], others: false).GnuPg);
    }

    [Fact]
    public void Wrong_pin_shows_the_tries_that_are_left()
    {
        var t = PromptText.From(Pin(Card + "\nRemaining attempts: 2", "Bad PIN"), [Ssh], others: false);
        Assert.Equal(("Incorrect PIN. 2 tries left.", null), (t.Error, t.Warning));
        Assert.Equal("The YubiKey locks after three incorrect PINs.", PromptText.From(Pin(error: "Bad PIN"), null, false).Warning);
        Assert.Equal("The last PIN was incorrect. This is the last try.", PromptText.From(Pin(Card + "\nRemaining attempts: 1"), [Ssh], false).Error);
        Assert.Equal("Incorrect PIN.", PromptText.From(Pin(error: "Bad PIN"), null, false).Error);
        Assert.Equal("Bad Passphrase (try 2 of 3).", PromptText.From(Pin("Please enter the passphrase", "Bad Passphrase (try 2 of 3)", "Passphrase:"), [], false).Error);
    }

    [Fact]
    public void Another_user_of_GnuPG_makes_the_facts_uncertain()
    {
        var t = PromptText.From(Pin(), [Git], others: true);
        Assert.Equal(("PIN required", "Not certain", Card), (t.Heading, t.Reason, t.GnuPg));
        Assert.Contains(("Server", "github.com"), t.Facts);
    }

    /// <summary>gpg-agent's text says for itself that these are not SSH logins.</summary>
    [Theory]
    [InlineData("Please unlock the card\n\nNumber: 1\nCounter: 7", "PIN")]
    [InlineData("Please enter the Admin PIN", "Admin PIN")]
    [InlineData("Please enter the Admin PIN", "PIN")]
    [InlineData("Please enter the passphrase to unlock the OpenPGP secret key:\n\"Throwaway\"", "Passphrase:")]
    public void Other_kinds_of_use_never_name_a_program(string description, string label)
    {
        var t = PromptText.From(Pin(description, label: label), [Git], others: false);
        Assert.Equal([("Program", "GnuPG")], t.Facts);
        Assert.Equal(((label == "PIN" ? "PIN" : label.TrimEnd(':')) + " required", "", description), (t.Heading, t.Reason, t.GnuPg));
    }

    [Fact]
    public void Several_requests_are_listed_and_none_is_certain()
    {
        var t = PromptText.From(Pin(), [Git, Ssh], others: false);
        Assert.Equal(("PIN required", "One of these"), (t.Heading, t.Reason));
        Assert.Equal([("Git", "github.com"), ("ssh", "example.com, Debian (WSL)")], t.Facts);
        t = PromptText.From(Pin(), [.. Enumerable.Repeat(Git, 9)], false);
        Assert.Equal((5, ("", "\u2026")), (t.Facts.Length, t.Facts[^1]));
    }

    [Fact]
    public void Without_a_request_or_a_bridge_gpg_agents_text_is_shown()
    {
        var t = PromptText.From(Pin(), [], false);
        Assert.Equal(("PIN required", "", Card), (t.Heading, t.Reason, t.GnuPg));
        Assert.Equal([("Program", "GnuPG")], t.Facts);
        Assert.Equal([("Program", "Unknown")], PromptText.From(Pin(), null, false).Facts);
    }

    [Fact]
    public void Questions_and_messages_have_no_field()
    {
        var t = PromptText.From(new() { Kind = PromptKind.Confirm, Description = "Really?" }, [Git], false);
        Assert.Equal(("Question from GnuPG", "", "Really?", null), (t.Heading, t.Reason, t.GnuPg, t.Label));
    }

    [Fact]
    public void Icon_is_only_there_when_it_is_certain_who_asks()
    {
        var git = Git with { ProgramFile = @"C:\x\gitkraken.exe" };
        Assert.Equal(@"C:\x\gitkraken.exe", PromptText.From(Pin(), [git], others: false).Icon?.File);
        var wsl = PromptText.From(Pin(), [Ssh], others: false).Icon;
        Assert.Equal(("Debian", null), (wsl?.System, wsl?.File));
        Assert.All([PromptText.From(Pin(), [git], others: true), PromptText.From(Pin(), [git, Ssh], false), PromptText.From(Pin(), [], false), PromptText.From(Pin(), null, false)], t => Assert.Null(t.Icon));
    }

    [Fact]
    public void Very_long_text_is_cut() =>
        Assert.InRange(PromptText.From(Pin(string.Join('\n', Enumerable.Repeat(new string('x', 300), 50))), [], false).GnuPg!.Length, 1, 901);
}
