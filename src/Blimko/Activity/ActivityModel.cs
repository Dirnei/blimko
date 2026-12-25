using System.Collections.ObjectModel;
using Blimko.Checks;
using Blimko.Link;

namespace Blimko.Activity;

/// <summary>Stands above the entries of one day.</summary>
public sealed record DayHeading(string Name)
{
    public override string ToString() => Name;
}

/// <summary>The activity page: one list, newest first, with a heading above each day.</summary>
public sealed class ActivityModel : Observable
{
    private readonly TimeProvider _time;
    private readonly List<ActivityEntry> _raw = [];
    private DateTime _today;
    private string _message = "";

    public ActivityModel(IBackend backend, TimeProvider time)
    {
        _time = time;
        void Failed(string text) => Message = text;
        OpenLog = new(_ => { backend.OpenLog(); return Task.CompletedTask; }, Failed);
        CopyDiagnosis = new(async _ =>
        {
            Message = "Looking at your setup…";
            await backend.CopyAsync(await Task.Run(backend.DiagnosisAsync));
            Message = "Copied, without names or serial numbers.";
        }, Failed);
        ClearHistory = new(async _ => await backend.SendAsync(new(ControlMessage.ClearHistory)), Failed);
    }

    public Command OpenLog { get; }
    public Command CopyDiagnosis { get; }
    public Command ClearHistory { get; }
    /// <summary>Of <see cref="EntryView"/> and <see cref="DayHeading"/>.</summary>
    public ObservableCollection<object> Lines { get; } = [];
    public bool NoEntries => Lines.Count == 0;
    public string Message { get => _message; set => Set(ref _message, value); }

    public void Receive(ActivityEntry[] entries, bool all)
    {
        RefreshDays();
        if (all) { _raw.Clear(); Lines.Clear(); }
        foreach (var e in entries) Add(e);
        Changed(nameof(NoEntries));
    }

    /// <summary>After midnight "Today" is another day, so the list is made again.</summary>
    public void RefreshDays()
    {
        var today = _time.GetUtcNow().ToLocalTime().Date;
        if (today == _today) return;
        _today = today;
        ActivityEntry[] all = [.. _raw];
        _raw.Clear();
        Lines.Clear();
        foreach (var e in all) Add(e);
    }

    private void Add(ActivityEntry e)
    {
        _raw.Add(e);
        var view = EntryView.From(e, _time.GetUtcNow());
        if (Lines.FirstOrDefault() is not DayHeading day || day.Name != view.Day) Lines.Insert(0, new DayHeading(view.Day));
        Lines.Insert(1, view);
        if (_raw.Count <= History.Limit) return;
        _raw.RemoveAt(0);
        Lines.RemoveAt(Lines.Count - 1);
        if (Lines[^1] is DayHeading) Lines.RemoveAt(Lines.Count - 1);
    }
}
