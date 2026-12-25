using Blimko.Activity;
using Blimko.Ssh;
using Blimko;

public class RequestTrackerTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Pins : IPinWindow
    {
        public int? Open;
        public int? Find() => Open;
        public void Close(int process) => Open = null;
    }

    [Fact]
    public void Entry_keeps_the_program_file()
    {
        var t = new RequestTracker(new Clock(), new Pins());
        var r = t.Begin(new(SignKind.Login), new("Git", "GitKraken", null, null, null) { ProgramFile = @"C:\git.exe" });
        var open = Assert.Single(t.Open());
        Assert.Equal((@"C:\git.exe", "GitKraken"), (open.ProgramFile, open.StartedBy));
        Assert.Equal(@"C:\git.exe", t.End(r, true).ProgramFile);
    }

    [Fact]
    public void Time_spent_on_the_pin_does_not_count_as_waiting_for_a_touch()
    {
        var (clock, pins) = (new Clock(), new Pins { Open = 1 });
        var t = new RequestTracker(clock, pins);
        t.Begin(new(SignKind.File), new(null, null, null, null, null));
        Assert.True(t.Waiting()!.Pin);
        clock.Now += TimeSpan.FromSeconds(8);
        Assert.True(t.Waiting()!.Pin);

        pins.Open = null; // the PIN was entered, the key signs now
        clock.Now += TimeSpan.FromSeconds(1);
        Assert.Null(t.Waiting());
        clock.Now += TimeSpan.FromSeconds(2);
        Assert.False(t.Waiting()!.Pin);
    }
}
