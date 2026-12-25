using System.Text;
using Blimko.Ssh;

namespace Blimko.Pin;

/// <summary>What is needed to undo the change of gpg-agent.conf.</summary>
/// <param name="NewFile">There was no file before.</param>
/// <param name="PreviousLine">The whole line that was replaced, or null when a line was added.</param>
/// <param name="PreviousProgram">The PIN program that line named.</param>
public sealed record AgentConfChange(bool NewFile, string? PreviousLine, string? PreviousProgram);

/// <summary>
/// Changes the PIN program in gpg-agent.conf and nothing else in it. gpg-agent has to be told to reload afterwards.
/// The file is written in place, because it may be a link into the user's own collection of settings.
/// </summary>
public sealed class AgentConf(string file)
{
    public const string BackupSuffix = ".before-blimko";
    private const string Option = "pinentry-program";

    // Every byte has a character of its own in Latin-1, so all other lines survive whatever their encoding is.
    private static readonly Encoding Bytes = Encoding.Latin1;

    /// <summary>The PIN program that is set, or null when gpg-agent uses its own default.</summary>
    public string? Program => Read() is { } text && Last(text) is { } line ? line.Program : null;

    /// <summary>Returns what is needed to undo it, or null when the program was already set.</summary>
    /// <param name="planned">Gets the same before the file is written, so that it can be kept even after a crash.</param>
    /// <exception cref="ArgumentException">gpg-agent might not find the program under this path.</exception>
    /// <exception cref="InvalidDataException">The file is not one gpg-agent can read.</exception>
    public AgentConfChange? SwitchOn(string program, Action<AgentConfChange>? planned = null)
    {
        // Versions of GnuPG read other characters in different encodings.
        if (program.Length == 0 || program.Any(c => c is < ' ' or > '~')) throw new ArgumentException("The path has characters that gpg-agent may not understand.", nameof(program));
        var before = Read();
        var text = before ?? "";
        if (text.Contains('\0')) throw new InvalidDataException("gpg-agent.conf is not a normal text file.");
        var last = Last(text);
        if (last is not null && Same(last.Program, program)) return null;

        var change = new AgentConfChange(before is null, last?.Text, last?.Program);
        planned?.Invoke(change);
        if (before is null) Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        else File.Copy(file, file + BackupSuffix, overwrite: true);
        var line = $"{Option} {program}";
        if (last is not null) text = text[..last.Start] + line + text[last.End..];
        else
        {
            var firstBreak = text.IndexOf('\n');
            var lineBreak = firstBreak < 0 ? Environment.NewLine : firstBreak == 0 || firstBreak > 0 && text[firstBreak - 1] != '\r' ? "\n" : "\r\n";
            // Without a line break at the end of the file there is none after our line either. SwitchOff relies on that.
            text += text.Length == 0 || text.EndsWith('\n') ? line + lineBreak : lineBreak + line;
        }
        File.WriteAllText(file, text, Bytes);
        return change;
    }

    /// <summary>Brings the previous line back. Returns false when the file does not name this program any more.</summary>
    public bool SwitchOff(string program, AgentConfChange? change)
    {
        if (Read() is not { } text || Last(text) is not { } last || !Same(last.Program, program)) return false;
        if (change?.PreviousLine is { } previous) text = text[..last.Start] + previous + text[last.End..];
        else
        {
            var (start, end) = (last.Start, last.End);
            if (end < text.Length) end = text.IndexOf('\n', end) + 1;
            else if (start > 0) start -= start > 1 && text[start - 2] == '\r' ? 2 : 1; // we added the line break before it
            text = text[..start] + text[end..];
        }
        if (text.Length == 0 && change?.NewFile == true) File.Delete(file);
        else File.WriteAllText(file, text, Bytes);
        return true;
    }

    private string? Read()
    {
        try { return Bytes.GetString(File.ReadAllBytes(file)); } // ReadAllText would guess the encoding
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    /// <param name="Start">Where the line begins, and where it ends without its line break.</param>
    private sealed record Line(int Start, int End, string Text, string Program);

    /// <summary>gpg-agent uses the last line when there are several.</summary>
    private static Line? Last(string text)
    {
        Line? last = null;
        for (var start = 0; start < text.Length;)
        {
            var next = text.IndexOf('\n', start);
            var end = next < 0 ? text.Length : next;
            if (next > start && text[next - 1] == '\r') end--;
            var line = text[start..end];
            var words = line.Trim();
            if (words.StartsWith(Option, StringComparison.Ordinal) && (words.Length == Option.Length || words[Option.Length] is ' ' or '\t'))
                last = new(start, end, line, words[Option.Length..].Trim().Trim('"'));
            if (next < 0) break;
            start = next + 1;
        }
        return last;
    }
}
