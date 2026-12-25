using System.Windows.Controls;
using System.Windows.Documents;
using Blimko.App;
using Blimko.Core;
using Blimko.Core.Control;
using Blimko.Core.Presentation;
using Blimko.Core.Setup;
using Blimko.Core.Updates;

internal sealed class FakeUpdates : IUpdates
{
    public Offer? Next;
    public string? Fails;
    public int Looked, Installed;
    public List<string> Opened = [];
    public Task<Offer?> LookAsync() { Looked++; return Fails is null ? Task.FromResult(Next) : throw new UpdateException(Fails); }
    public Task InstallAsync(Offer offer, Action<string> progress) { Installed++; return Fails is null ? Task.CompletedTask : throw new UpdateException(Fails); }
    public void Open(string url) => Opened.Add(url);
}

public sealed partial class WindowTests
{
    private static readonly Offer New = new(new(1, 3, 0), "## What is new\n\n- Finds the YubiKey **faster** after sleep\n- Works with several WSL systems\n", "https://github.com/Dirnei/blimko/compare/v1.2.0...v1.3.0");

    private async Task<MainViewModel> WithOffer(BridgeState? state)
    {
        _updates.Next = New;
        var model = Model();
        if (state is not null) model.Receive(new(ControlMessage.State) { Bridge = state });
        await model.Update.TickAsync();
        return model;
    }

    [Fact]
    public void Update_page_shows_notes_and_what_can_be_done() => Sta(async () =>
    {
        var model = await WithOffer(Ready);
        Assert.Equal((Mood.Curious, "Something new!"), (model.View.Mood, model.View.Title));
        foreach (var (name, theme) in new[] { ("light", Theme.Light), ("dark", Theme.Dark) })
        {
            model.ShowUpdate = false;
            var w = Open(model, theme);
            Picture(w, "update-available-" + name);
            await model.RunAsync(UserAction.ShowUpdate);
            Settle(w);
            Picture(w, "update-" + name);
            Assert.Contains(All<TextBlock>(w), t => t.IsVisible && t.Text == "Blimko 1.3.0 is here");
            Assert.Equal(["Update now", "View changes on GitHub", "Later"], All<Button>(w).Where(b => b.IsVisible).Select(b => b.Content as string).Where(c => c is not null));
            w.Close();
        }
        model.Update.OpenChanges.Execute(null);
        Assert.Equal([New.Changes], _updates.Opened);
        Assert.Equal(0, _updates.Installed); // nothing happens until the user wants it
        model.Update.Install.Execute(null);
        Assert.Equal(1, _updates.Installed);
    });

    [Theory]
    [InlineData("touch", Mood.Waiting)]
    [InlineData("missing", Mood.Missing)]
    [InlineData("stuck", Mood.Asleep)]
    [InlineData("repairing", Mood.Asleep)]
    [InlineData("bridge-gone", Mood.Asleep)]
    [InlineData("ready", Mood.Curious)]
    public void Urgent_states_come_before_an_update(string situation, Mood mood) => Sta(async () =>
    {
        var view = (await WithOffer(Situations[situation])).View;
        Assert.Equal((mood, New.Version), (view.Mood, view.Update));
        using var tray = new TrayIcon();
        var opened = 0;
        tray.OpenUpdate += () => opened++;
        tray.Update(view);
        tray.Update(view);
        var item = Assert.Single(tray.Menu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>(), i => i.Text == "Update to 1.3.0…");
        item.PerformClick();
        Assert.Equal(1, opened);
        tray.Update(view with { Update = null });
        Assert.DoesNotContain(item, tray.Menu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>());
    });

    [Fact]
    public void Later_hides_the_version_until_tomorrow() => Sta(async () =>
    {
        var clock = new Clock { Now = Now };
        _updates.Next = New;
        var model = new MainViewModel(_instance, _backend, _updates, clock);
        model.Receive(new(ControlMessage.State) { Bridge = Ready });
        await model.Update.TickAsync();
        await model.RunAsync(UserAction.ShowUpdate);
        model.Update.Later.Execute(null);
        for (var i = 0; i < 100 && model.Update.Offer is not null; i++) await Task.Delay(20);
        Assert.Equal((Mood.Ready, true), (model.View.Mood, model.ShowStatus));
        clock.Now = Now.AddMinutes(10);
        await model.Update.TickAsync();
        Assert.Null(model.Update.Offer);
        Assert.Equal(1, _updates.Looked);
        clock.Now = Now.AddDays(1);
        await model.Update.TickAsync();
        Assert.Equal(New, model.Update.Offer);
    });

    [Fact]
    public void Switched_off_means_only_the_user_looks() => Sta(async () =>
    {
        Settings.Update(_instance, s => s with { LookForUpdates = false });
        var model = Model();
        await model.Update.TickAsync();
        Assert.Equal(0, _updates.Looked);
        model.Update.LookNow.Execute(null);
        for (var i = 0; i < 100 && model.Update.Message != "Up to date"; i++) await Task.Delay(20);
        Assert.Equal((1, "Up to date"), (_updates.Looked, model.Update.Message));
    });

    [Fact]
    public void Offline_is_silent_and_tried_again_but_a_wrong_signature_is_shown() => Sta(async () =>
    {
        _updates.Fails = "GitHub could not be reached.";
        var model = Model();
        model.Receive(new(ControlMessage.State) { Bridge = Ready });
        await model.Update.TickAsync();
        await model.Update.TickAsync();
        Assert.Equal((2, "", "All good!"), (_updates.Looked, model.Update.Message, model.View.Title));
        _updates.Fails = Release.NotVerified;
        await model.Update.TickAsync();
        Assert.Equal(Release.NotVerified, model.Update.Message);
        Assert.Null(model.Update.Offer);
    });

    [Fact]
    public void Notes_cannot_run_or_load_anything() => Sta(() =>
    {
        const string notes = "<script>alert(1)</script>\n![x](https://example.org/x.png)\n[click](javascript:alert(1))\n<Button Click=\"x\"/>\n{Binding Path=X}\n";
        var view = new NotesView { Notes = notes };
        var texts = view.Children.Cast<TextBlock>().ToList();
        Assert.All(texts, t => Assert.All(t.Inlines, i => Assert.IsType<Run>(i)));
        Assert.Equal(notes.Trim().Split('\n'), texts.Select(t => string.Concat(t.Inlines.OfType<Run>().Select(r => r.Text))));
        return Task.CompletedTask;
    });

    [Fact]
    public void First_start_asks_about_the_other_agent_and_shows_what_is_missing() => Sta(async () =>
    {
        _backend.OtherAgent = true;
        _backend.Steps = [new("GnuPG", Verdict.Problem, "GnuPG was not found.", "Install Gpg4win from https://www.gpg4win.org")];
        var model = Model();
        model.Receive(new(ControlMessage.State) { Bridge = Ready });
        await model.RefreshStepsAsync();
        var w = Open(model, Theme.Light);
        Picture(w, "first-start-light");
        Assert.Equal(["Use Blimko", "Keep the other"], model.View.Buttons.Select(b => b.Label));
        Assert.Contains(All<TextBlock>(w), t => t.IsVisible && t.Text.StartsWith("Install Gpg4win"));
        w.Close();

        await model.RunAsync(UserAction.KeepOtherAgent);
        Assert.Empty(model.View.Buttons);
        Assert.DoesNotContain("use for ssh", _backend.Calls);
        await model.RunAsync(UserAction.UseBlimko);
        Assert.Contains("use for ssh", _backend.Calls);

        _backend.Steps = [];
        await model.RefreshStepsAsync();
        Assert.False(model.HasSteps);
        Assert.True(Settings.Load(_instance).SetupDone);
    });
}
