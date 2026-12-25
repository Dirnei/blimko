using System.Text.Json.Serialization;
using System.Text.Json;
using Blimko.Ssh;

namespace Blimko.Activity;

public enum EntryKind { Login, FileSignature, OtherSignature, Repair, KeyPluggedIn, KeyRemoved, Started }

public enum EntryResult { Ok, Failed, Cancelled }

/// <summary>One line of the activity page. It must never hold data to sign, signatures or PINs.</summary>
public sealed record ActivityEntry(EntryKind Kind, DateTimeOffset Time)
{
    public EntryResult Result { get; init; }
    public string? Program { get; init; }
    public string? StartedBy { get; init; }
    /// <summary>Where the icon comes from.</summary>
    public string? ProgramFile { get; init; }
    /// <summary>The WSL system, or null for Windows.</summary>
    public string? System { get; init; }
    public string? User { get; init; }
    /// <summary>The server's name, or its key's fingerprint when the name is not known.</summary>
    public string? Server { get; init; }
    public string? Detail { get; init; }
}

/// <summary>The last entries, kept in a file with one JSON object per line.</summary>
public sealed class History
{
    public const int Limit = 500;
    private readonly string _file;
    private readonly Lock _lock = new();
    private readonly List<ActivityEntry> _entries = [];
    private int _linesInFile;

    public History(string file)
    {
        _file = file;
        try
        {
            if (!File.Exists(file)) return;
            foreach (var line in File.ReadLines(file))
            {
                _linesInFile++;
                try
                {
                    if (JsonSerializer.Deserialize(line, CoreJson.Default.ActivityEntry) is { } e) _entries.Add(e);
                }
                catch (JsonException) { } // a line cut off by a crash
            }
            Trim();
        }
        catch (IOException) { }
    }

    /// <summary>Oldest first.</summary>
    public ActivityEntry[] All()
    {
        lock (_lock) return [.. _entries];
    }

    public void Add(ActivityEntry entry)
    {
        lock (_lock)
        {
            _entries.Add(entry);
            Trim();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
                if (++_linesInFile > Limit * 2)
                {
                    File.WriteAllLines(_file + ".new", _entries.Select(Line));
                    File.Move(_file + ".new", _file, overwrite: true);
                    _linesInFile = _entries.Count;
                }
                else File.AppendAllLines(_file, [Line(entry)]);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // SSH matters more than the history
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            File.Delete(_file);
            _entries.Clear();
            _linesInFile = 0;
        }
    }

    private void Trim()
    {
        if (_entries.Count > Limit) _entries.RemoveRange(0, _entries.Count - Limit);
    }

    private static string Line(ActivityEntry e) => JsonSerializer.Serialize(e, CoreJson.Default.ActivityEntry);
}
