namespace Blimko.Core.Setup;

/// <summary>Replaces files and can bring the old ones back. Programs in use can be renamed, but not overwritten.</summary>
internal sealed class FileSwap
{
    private const string OldMark = ".old-";
    private readonly List<(string File, string? Old)> _done = [];

    /// <summary>Moves all files of a folder into another one. When that fails, everything is as before.</summary>
    public static FileSwap MoveAll(string from, string to)
    {
        var swap = new FileSwap();
        try
        {
            foreach (var file in Directory.GetFiles(from))
            {
                var target = Path.Combine(to, Path.GetFileName(file));
                var old = SetAside(target);
                swap._done.Add((target, old));
                File.Move(file, target);
            }
            return swap;
        }
        catch
        {
            swap.Undo();
            throw;
        }
    }

    public void Undo()
    {
        foreach (var (file, old) in Enumerable.Reverse(_done))
        {
            if (SetAside(file) is { } gone) TryDelete(gone);
            if (old is not null) File.Move(old, file);
        }
        _done.Clear();
    }

    /// <summary>Deletes what was set aside, except programs that still run.</summary>
    public static void CleanUp(string folder)
    {
        if (Directory.Exists(folder)) foreach (var left in Directory.GetFiles(folder, "*" + OldMark + "*")) TryDelete(left);
    }

    internal static string? SetAside(string file)
    {
        if (!File.Exists(file)) return null;
        var old = $"{file}{OldMark}{Guid.NewGuid():N}";
        File.Move(file, old);
        return old;
    }

    internal static bool TryDelete(string file)
    {
        try { File.Delete(file); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
