using System.Text.RegularExpressions;
using Blimko.Checks;
using Blimko.Link;
using Blimko.Repair;
using Blimko.Ssh;

namespace Blimko.Pin;

/// <summary>What Blimko's PIN window says.</summary>
/// <param name="GnuPg">gpg-agent's own text, or null when Blimko's says everything.</param>
/// <param name="Reason">A short note above the facts, or empty.</param>
/// <param name="Label">The name of the field for a screen reader. The heading already shows it.</param>
public sealed partial record PromptText(string Title, string Heading, string Reason, string? GnuPg, string? Error, string? Label, string? Warning)
{
    /// <summary>Who asks. Only set when that is certain, because a picture cannot say "maybe".</summary>
    public IconRef? Icon { get; init; }
    /// <summary>Who asks for what, as pairs of a name and a value.</summary>
    public (string Name, string Value)[] Facts { get; init; } = [];

    internal const string PinLabel = "PIN of your YubiKey";

    /// <summary>
    /// gpg-agent does not tell its PIN program for whom it asks. A program is only named as the one that asks when
    /// one request is open in Blimko, the text fits an SSH login and nobody else uses GnuPG.
    /// </summary>
    /// <param name="requests">The requests open in Blimko, or null when the bridge did not answer.</param>
    /// <param name="others">Another program is using gpg-agent, or it is not known.</param>
    public static PromptText From(Prompt p, WaitingRequest[]? requests, bool others)
    {
        var description = p.Description?.Trim() ?? "";
        var label = (p.Label ?? "").Replace("_", "").Trim().TrimEnd(':').Trim();
        var isPin = p.Kind == PromptKind.Pin && label is "" or "PIN" && !AskedFor().IsMatch(description);
        // A signature with gpg shows the card's counter. SSH uses another key of the card, without a counter.
        var fitsSsh = isPin && !Counter().IsMatch(description) || p.Kind == PromptKind.Pin && description.Contains("ssh", StringComparison.OrdinalIgnoreCase);

        var tries = Remaining().Match(description) is { Success: true } m ? int.Parse(m.Groups[1].Value) : (int?)null;
        var left = tries is { } n ? n == 1 ? " This is the last try." : $" {n} tries left." : "";
        var error = !string.IsNullOrWhiteSpace(p.Error) ? (isPin && p.Error.Contains("Bad PIN", StringComparison.OrdinalIgnoreCase) ? "Incorrect PIN." : p.Error.Trim().TrimEnd('.') + ".") + left
            : tries is not null ? "The last PIN was incorrect." + left : null;

        var heading = p.Kind switch
        {
            PromptKind.Message => "Message from GnuPG",
            PromptKind.Confirm => "Question from GnuPG",
            _ => (label == "" ? isPin ? "PIN" : "Password" : label) + " required",
        };
        string note = "", gnuPgText = description;
        IconRef? icon = null;
        (string, string)[] facts = [];
        if (p.Kind != PromptKind.Pin) { }
        else if (!fitsSsh || requests is []) facts = [("Program", "GnuPG")];
        else if (requests is null) facts = [("Program", "Unknown")];
        else if (requests is [var one])
        {
            facts = Describe(one);
            if (others) note = "Not certain";
            else
            {
                icon = new(Symbol.Terminal) { System = one.System, File = one.System is null ? one.ProgramFile : null };
                // In another language there may be something in it that Blimko does not understand, such as the tries left.
                if (description.Contains("Please unlock the card")) gnuPgText = "";
            }
        }
        else
        {
            note = "One of these";
            facts = [.. requests.Take(4).Select(r => (Program(r), string.Join(", ", new[] { Server(r) ?? r.User, System(r) }.Where(x => x is not null))))];
            if (requests.Length > 4) facts = [.. facts, ("", "\u2026")];
        }

        return new(string.IsNullOrWhiteSpace(p.Title) ? "Blimko" : p.Title.Trim(), heading, note, gnuPgText == "" ? null : Shorten(gnuPgText), error,
            p.Kind != PromptKind.Pin ? null : isPin ? PinLabel : label == "" ? "Password" : label,
            isPin && error is not null && tries is null ? "The YubiKey locks after three incorrect PINs." : null) { Icon = icon, Facts = facts };
    }

    private static (string, string)[] Describe(WaitingRequest r) =>
    [
        .. new[] { ("Program", Program(r)), ("System", System(r)), ("Protocol", r.FileSignature ? "SSH signature" : "SSH"), ("Server", Server(r)), ("User", r.User) }
            .Where(f => !string.IsNullOrEmpty(f.Item2)).Select(f => (f.Item1, f.Item2!)),
    ];

    private static string Program(WaitingRequest r) => (r.Program, r.StartedBy) switch
    {
        (null or "", null or "") => "Unknown",
        (null or "", { } by) => by,
        ({ } program, null or "") => program,
        ({ } program, { } by) => $"{by} ({program})",
    };

    private static string? System(WaitingRequest r) => r.System is null ? null : r.System + " (WSL)";
    private static string? Server(WaitingRequest r) => r.Server?.StartsWith("SHA256:", StringComparison.Ordinal) == true ? "Not in known_hosts" : r.Server;

    /// <summary>The window must stay smaller than the screen.</summary>
    private static string Shorten(string text)
    {
        var lines = text.Split('\n');
        text = lines.Length > 12 ? string.Join('\n', lines[..12]) + "\n\u2026" : text;
        return text.Length > 900 ? text[..900] + "\u2026" : text;
    }

    [GeneratedRegex(@"Remaining attempts: (\d{1,2})\b")]
    private static partial Regex Remaining();

    [GeneratedRegex(@"^Counter\s*:", RegexOptions.Multiline)]
    private static partial Regex Counter();

    [GeneratedRegex(@"\b(Admin PIN|Reset Code|PUK|passphrase)\b", RegexOptions.IgnoreCase)]
    private static partial Regex AskedFor();
}
