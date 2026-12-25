using System.Text.RegularExpressions;
using Blimko.Ssh;

namespace Blimko.Wsl;

/// <summary>
/// Blimko's marked block in a shell file. Everything outside of it stays byte for byte the same, so callers
/// have to read and write the files as Latin-1, which maps every byte to one character.
/// </summary>
public static partial class ShellBlock
{
    private const string Begin = "# >>> blimko >>>\n", End = "# <<< blimko <<<\n";
    private const string NoNewline = "# The line above had no line break at its end.\n";
    private const string Created = "# Blimko created this file.\n";

    /// <param name="content">The file's content, or null if there is no such file.</param>
    public static string Add(string? content, string body)
    {
        if (content is not null && Find(content) is var (from, to))
        {
            var old = content[from..to];
            var notes = (old.Contains(NoNewline) ? NoNewline : "") + (old.Contains(Created) ? Created : "");
            return content[..from] + Begin + notes + body + End + content[to..];
        }
        if (content is null) return Begin + Created + body + End;
        return content.Length == 0 || content.EndsWith('\n')
            ? content + Begin + body + End
            : content + "\n" + Begin + NoNewline + body + End;
    }

    /// <summary>Returns the content without the block, or null when the file should be deleted.</summary>
    public static string? Remove(string content)
    {
        if (Find(content) is not var (from, to)) return content;
        string before = content[..from], block = content[from..to], after = content[to..];
        if (block.Contains(NoNewline) && after == "") before = before[..^1];
        return block.Contains(Created) && before + after == "" ? null : before + after;
    }

    /// <summary>Lines outside the block that set SSH_AUTH_SOCK, with their numbers.</summary>
    public static IEnumerable<(int Line, string Text)> OtherSetup(string content)
    {
        var own = Find(content);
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

    private static (int From, int To)? Find(string content)
    {
        var from = content.IndexOf(Begin, StringComparison.Ordinal);
        if (from < 0 || from > 0 && content[from - 1] != '\n') return null;
        var to = content.IndexOf(End, from, StringComparison.Ordinal);
        return to < 0 ? null : (from, to + End.Length);
    }

    [GeneratedRegex(@"^[^#]*\bSSH_AUTH_SOCK=")]
    private static partial Regex SetsAuthSock();
}
