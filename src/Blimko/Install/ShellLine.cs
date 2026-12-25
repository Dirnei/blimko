using System.Text.RegularExpressions;

namespace Blimko.Install;

/// <summary>
/// Blimko's line in a shell file. It loads env.sh from Blimko's folder, and does nothing when that is gone. Everything
/// else in the file stays byte for byte the same, so callers have to read and write the files as Latin-1, which maps
/// every byte to one character.
/// </summary>
public static partial class ShellLine
{
    private const string Mark = " # blimko", NoNewline = Mark + ", the line above had no line break", Created = Mark + ", which created this file";

    // Before there was one line, all of env.sh was in a block with notes of its own.
    private const string BlockBegin = "# >>> blimko >>>\n", BlockEnd = "# <<< blimko <<<\n";
    private const string BlockNoNewline = "# The line above had no line break at its end.\n", BlockCreated = "# Blimko created this file.\n";

    // With "&&" a shell would start with an error when the file is gone.
    private static string Line(string folder) => $"if [ -f \"{folder}/env.sh\" ]; then . \"{folder}/env.sh\"; fi";

    /// <param name="content">The file's content, or null if there is no such file.</param>
    /// <param name="folder">Blimko's folder as the shell writes it, with $HOME.</param>
    public static string Add(string? content, string folder)
    {
        if (content is null) return Line(folder) + Created + "\n";
        if (Find(content, folder) is var (from, to, mark)) return content[..from] + Line(folder) + mark + "\n" + content[to..];
        return content.Length == 0 || content.EndsWith('\n')
            ? content + Line(folder) + Mark + "\n"
            : content + "\n" + Line(folder) + NoNewline + "\n";
    }

    /// <summary>Returns the content without the line, or null when the file should be deleted.</summary>
    public static string? Remove(string content, string folder)
    {
        if (Find(content, folder) is not var (from, to, mark)) return content;
        string before = content[..from], after = content[to..];
        if (mark == NoNewline && after == "") before = before[..^1];
        return mark == Created && before + after == "" ? null : before + after;
    }

    public static bool Has(string content, string folder) => FindLine(content, folder) is not null;

    /// <summary>Lines outside the old block that set SSH_AUTH_SOCK, with their numbers.</summary>
    public static IEnumerable<(int Line, string Text)> OtherSetup(string content)
    {
        var own = FindBlock(content);
        var position = 0;
        var number = 0;
        foreach (var line in content.Split('\n'))
        {
            number++;
            if ((own is not var (from, to) || position < from || position >= to) && SetsAuthSock().IsMatch(line))
                yield return (number, line.Trim());
            position += line.Length + 1;
        }
    }

    private static (int From, int To, string Mark)? Find(string content, string folder)
    {
        if (FindLine(content, folder) is { } line) return line;
        if (FindBlock(content) is not var (from, to)) return null;
        var block = content[from..to];
        if (!block.Contains(folder[folder.LastIndexOf('/')..] + "/")) return null; // of another instance
        return (from, to, block.Contains(BlockNoNewline) ? NoNewline : block.Contains(BlockCreated) ? Created : Mark);
    }

    private static (int From, int To, string Mark)? FindLine(string content, string folder)
    {
        var start = Line(folder) + Mark;
        var from = content.StartsWith(start, StringComparison.Ordinal) ? 0 : content.IndexOf("\n" + start, StringComparison.Ordinal) + 1;
        if (from == 0 && !content.StartsWith(start, StringComparison.Ordinal)) return null;
        var to = content.IndexOf('\n', from) is >= 0 and var end ? end + 1 : content.Length;
        var line = content[from..to];
        return (from, to, line.Contains(NoNewline) ? NoNewline : line.Contains(Created) ? Created : Mark);
    }

    private static (int From, int To)? FindBlock(string content)
    {
        var from = content.IndexOf(BlockBegin, StringComparison.Ordinal);
        if (from < 0 || from > 0 && content[from - 1] != '\n') return null;
        var to = content.IndexOf(BlockEnd, from, StringComparison.Ordinal);
        return to < 0 ? null : (from, to + BlockEnd.Length);
    }

    [GeneratedRegex(@"^[^#]*\bSSH_AUTH_SOCK=")]
    private static partial Regex SetsAuthSock();
}
