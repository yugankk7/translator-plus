using System.Text;
using System.Text.RegularExpressions;

namespace TLPlus.Core;

// A last-resort reading of the original listing. There is deliberately no
// model output parameter here. Unknown text stays where the author put it.
internal static partial class PartyFinderReading
{
    internal const string Label = "[PF terms] ";

    [GeneratedRegex(@"(?<![A-Za-z0-9])(?<phase>P[1-9])(?<start>最初)?から|(?<clock>(?<![0-9:])(?:LT)?(?:[01]?[0-9]|2[0-3]):[0-5][0-9])まで(?<recruit> +recruiting\b)?", RegexOptions.CultureInvariant, 75)]
    private static partial Regex Schedule();

    internal static string? Read(LanguageBook book, TranslationRequest request)
    {
        if (!request.IsPartyFinder || request.Direction != Direction.Incoming ||
            !request.TargetLanguage.Equals("English", StringComparison.OrdinalIgnoreCase) ||
            request.ProtectedSource != null || request.Text.Contains('万') ||
            request.Text.Contains("TLAMT", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            var text = request.Text.Normalize(NormalizationForm.FormKC);
            if (text.Length > 1000 || !ChatText.IsSafeLocal(text)) return null;
            List<MatchDetail> details = [];
            book.Select(text, ChatChannel.PartyFinder, Direction.Incoming, "auto", "English", [], details: details);
            var line = new StringBuilder(Label);
            int pos = 0;
            bool strategy = false;
            foreach (var hit in details.OrderBy(d => d.Start))
            {
                // Never turn a player's reference data into authoritative text.
                if (hit.Start < pos || hit.Reason is not ("Selected" or "Duplicate hint") || hit.Rule.Origin != Origin.BuiltIn ||
                    !ChatText.ContainsJapanese(hit.Text) && hit.Text != "〆") continue;
                bool singular = hit.Start > 0 && text[hit.Start - 1] == '1' &&
                    (hit.Start == 1 || !char.IsAsciiDigit(text[hit.Start - 2]));
                string? phrase = hit.Rule.Id switch
                {
                    "jagd" => "ignore Jagd Dolls",
                    "healer-first" => "healers first",
                    "stasis-simple" => "simplified Temporal Stasis",
                    "stasis" => "Temporal Stasis",
                    "34-fixed" => "fixed pattern 34",
                    "wormhole-fixed" => "Wormhole Formation, fixed pattern 34",
                    "wormhole" => "Wormhole Formation",
                    "inception" => "Inception Formation",
                    "nisi" => "Nisi",
                    "prog" => "practice",
                    "friendly" => "keep it friendly",
                    "closed" => "filled",
                    "pf" => "recruiting",
                    "leader-away" => "leader AFK",
                    "food-rc" => singular ? "food buff, then ready check" : "food buffs, then ready check",
                    "food" when hit.Start > 0 && char.IsAsciiDigit(text[hit.Start - 1]) =>
                        singular ? "food buff" : "food buffs",
                    _ => null
                };
                if (phrase == null) continue;
                strategy |= hit.Rule.Encounter == Encounter.TEA;
                line.Append(text.AsSpan(pos, hit.Start - pos));
                pos = hit.Start + hit.Length;
                if (hit.Rule.Encounter == Encounter.TEA && text.AsSpan(pos).StartsWith("から"))
                {
                    phrase = "from " + phrase;
                    pos += 2;
                }
                if (hit.Rule.Id == "food" && text.AsSpan(pos).StartsWith("まで"))
                {
                    phrase += " max";
                    pos += 2;
                }
                if (hit.Rule.Id == "food-rc" && pos < text.Length && char.IsAsciiDigit(text[pos])) phrase += ",";
                line.Append(' ').Append(phrase).Append(' ');
            }
            line.Append(text.AsSpan(pos));
            bool deadline = false;
            var reading = Schedule().Replace(line.ToString(), m =>
            {
                if (m.Groups["clock"].Success)
                {
                    deadline = true;
                    return (m.Groups["recruit"].Success ? " recruiting until " : " until ") + m.Groups["clock"].Value + " ";
                }
                return (m.Groups["start"].Success ? " from the start of " : " from ") + m.Groups["phase"].Value + " ";
            });
            if (!(strategy || deadline)) return null;
            reading = string.Join(' ', reading.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            return ChatText.IsSafeLocal(reading) && RaidLanguage.PreservesIncoming(text, reading) ? reading : null;
        }
        catch (RegexMatchTimeoutException) { return null; }
    }
}
