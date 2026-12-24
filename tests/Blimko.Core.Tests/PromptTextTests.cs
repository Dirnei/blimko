using Blimko.Core.Control;
using Blimko.Core.Pin;

public class PromptTextTests
{
    private const string Card = "Please unlock the card\n\nNumber: 0006 12345678\nHolder: Nobody";
    private static readonly WaitingRequest Git = new(1, false, "Git", null, "git", "github.com", false);
    private static readonly WaitingRequest Ssh = new(2, false, "ssh", "Debian", "deploy", "example.com", false);
    private static Prompt Pin(string? description = Card, string? error = null, string label = "PIN") => new() { Description = description, Error = error, Label = label };

    [Fact]
    public void One_request_that_must_be_it_is_named()
    {
        var t = PromptText.From(Pin(), [Git], others: false);
        Assert.Equal(("Git wants to sign in to github.com", "Windows", null, null), (t.Heading, t.Reason, t.GnuPg, t.Error));
        Assert.Equal(("PIN of your YubiKey", null), (t.Label, t.Warning));
        t = PromptText.From(Pin(), [Ssh], others: false);
        Assert.Equal(("ssh wants to sign in to example.com", "Debian (WSL), as user deploy"), (t.Heading, t.Reason));
        t = PromptText.From(Pin(), [Git with { FileSignature = true, User = null, Server = null }], others: false);
        Assert.Equal(("Git wants to sign a file", "Windows"), (t.Heading, t.Reason));
        t = PromptText.From(Pin("Bitte entsperren Sie die Karte"), [Git], others: false);
        Assert.Equal(("Git wants to sign in to github.com", "Bitte entsperren Sie die Karte"), (t.Heading, t.GnuPg));
    }

    [Fact]
    public void Wrong_pin_shows_the_tries_that_are_left()
    {
        var t = PromptText.From(Pin(Card + "\nRemaining attempts: 2", "Bad PIN"), [Ssh], others: false);
        Assert.Equal(("Wrong PIN. 2 tries left.", null), (t.Error, t.Warning));
        Assert.Equal("The YubiKey locks after three wrong PINs.", PromptText.From(Pin(error: "Bad PIN"), null, false).Warning);
        Assert.Equal("The last PIN was wrong. This is the last try.", PromptText.From(Pin(Card + "\nRemaining attempts: 1"), [Ssh], false).Error);
        Assert.Equal("Wrong PIN.", PromptText.From(Pin(error: "Bad PIN"), null, false).Error);
        Assert.Equal("Bad Passphrase (try 2 of 3).", PromptText.From(Pin("Please enter the passphrase", "Bad Passphrase (try 2 of 3)", "Passphrase:"), [], false).Error);
    }

    [Fact]
    public void Another_user_of_GnuPG_makes_the_reason_uncertain()
    {
        var t = PromptText.From(Pin(), [Git], others: true);
        Assert.Equal("Your PIN is needed", t.Heading);
        Assert.Equal("Maybe: Git wants to sign in to github.com", t.Reason);
        Assert.Equal(Card, t.GnuPg);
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
        Assert.DoesNotContain("Git", t.Heading + t.Reason);
        Assert.Equal("Asked by GnuPG", t.Reason);
        Assert.Equal(description, t.GnuPg);
    }

    [Fact]
    public void Several_requests_are_listed_and_none_is_certain()
    {
        var t = PromptText.From(Pin(), [Git, Ssh], others: false);
        Assert.Equal("Your PIN is needed", t.Heading);
        Assert.Equal("One of these:\n\u2022 Git wants to sign in to github.com\n\u2022 ssh in Debian (WSL) wants to sign in to example.com", t.Reason);
        Assert.Equal(6, PromptText.From(Pin(), [.. Enumerable.Repeat(Git, 9)], false).Reason.Split('\n').Length);
    }

    [Fact]
    public void Without_a_request_or_a_bridge_gpg_agents_text_is_shown()
    {
        Assert.Equal(("Your PIN is needed", "Asked by GnuPG", Card), Of(PromptText.From(Pin(), [], false)));
        Assert.Equal(("Your PIN is needed", "Unknown program", Card), Of(PromptText.From(Pin(), null, false)));
        Assert.Equal("Asked by GnuPG", PromptText.From(Pin(null), [], false).Reason);
        static (string, string, string?) Of(PromptText t) => (t.Heading, t.Reason, t.GnuPg);
    }

    [Fact]
    public void Questions_and_messages_have_no_field()
    {
        var t = PromptText.From(new() { Kind = PromptKind.Confirm, Description = "Really?" }, [Git], false);
        Assert.Equal(("GnuPG has a question", "", "Really?", null), (t.Heading, t.Reason, t.GnuPg, t.Label));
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
