using System.Text.RegularExpressions;
using Blimko.Core.Control;
using Blimko.Core.Presentation;

namespace Blimko.Core.Pin;

/// <summary>What Blimko's PIN window says.</summary>
/// <param name="GnuPg">gpg-agent's own text, or null when Blimko's says everything.</param>
/// <param name="Label">The text above the field.</param>
public sealed partial record PromptText(string Title, string Heading, string Reason, string? GnuPg, string? Error, string? Label, string? Warning, string? Hint)
{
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
        var error = !string.IsNullOrWhiteSpace(p.Error) ? (isPin && p.Error.Contains("Bad PIN", StringComparison.OrdinalIgnoreCase) ? "Wrong PIN." : p.Error.Trim().TrimEnd('.') + ".") + left
            : tries is not null ? "The last PIN was wrong." + left : null;

        var heading = p.Kind switch
        {
            PromptKind.Message => "A message from GnuPG",
            PromptKind.Confirm => "GnuPG has a question",
            _ => isPin ? "Your PIN is needed" : "GnuPG needs your " + (label == "" ? "password" : char.ToLowerInvariant(label[0]) + label[1..]),
        };
        if (label.StartsWith("Admin", StringComparison.Ordinal) || label.StartsWith("PUK", StringComparison.Ordinal)) heading = "GnuPG needs your " + label;
        string reason;
        string? gnuPg = description == "" ? null : description;
        if (p.Kind != PromptKind.Pin) reason = "";
        else if (!fitsSsh || requests is []) reason = "This did not come through Blimko." + Says(gnuPg);
        else if (requests is null) reason = "Blimko could not find out which program asks." + Says(gnuPg);
        else if (requests is [var one])
        {
            if (others)
                reason = $"Blimko is not sure who asks, because another program uses GnuPG too. It may be this: {StatusView.Wish(one, StatusView.Who(one.Program, one.System))}.";
            else
            {
                heading = StatusView.Wish(one, StatusView.Who(one.Program, null));
                reason = (one.System is null ? "On Windows" : $"In {one.System} (WSL)") + (one.User is null ? "" : ", as user " + one.User);
                // In another language there may be something in it that Blimko does not understand, such as the tries left.
                if (description.Contains("Please unlock the card")) gnuPg = null;
            }
        }
        else
            reason = $"{requests.Length} requests are waiting, and Blimko cannot tell which one this is for:\n"
                + string.Join('\n', requests.Take(4).Select(r => "\u2022 " + StatusView.Wish(r, StatusView.Who(r.Program, r.System)))) + (requests.Length > 4 ? "\n\u2022 \u2026" : "");

        return new(string.IsNullOrWhiteSpace(p.Title) ? "Blimko" : p.Title.Trim(), heading, reason, gnuPg is null ? null : Shorten(gnuPg), error,
            p.Kind != PromptKind.Pin ? null : isPin ? PinLabel : label == "" ? "Password" : label,
            isPin && error is not null ? "After three wrong PINs the YubiKey locks itself." : null,
            p.Kind == PromptKind.Pin ? "You did not start this? Then press Cancel." : null);
    }

    private static string Says(string? gnuPg) => gnuPg is null ? "" : " This is what GnuPG says:";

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
