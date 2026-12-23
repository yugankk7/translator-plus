using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace TLPlus.Core;

// The model translates the sentence around opaque markers. Only the original
// message supplies a displayed amount. Keep the literal path for dictionary
// entries and responses that already contain a verifiable unmarked quote.
internal static partial class Payment
{
    internal const string Warning = "Cannot verify the payment or its terms. Check the original.";
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Number = @"(?<![\d.,\-])(?<n>(?:[0-9]{1,3}(?:,[0-9]{3})+|[0-9]+)(?:\.[0-9]{1,6})?)";
    [GeneratedRegex(Number + @"\s*万(?:\s*(?:ギル|gil\b))?", Options, 75)]
    private static partial Regex SourcePrice();
    // Capture unnormalized text separately to retain e.g. １００万 and ２．５万.
    [GeneratedRegex(@"[0-9０-９]+(?:[,，.．][0-9０-９]+)*\s*万(?:\s*(?:ギル|gil\b))?", Options, 75)]
    private static partial Regex OriginalPrice();
    [GeneratedRegex(@"\[TLAMT_([A-L])\](?:\s*(?i:gil\b|ギル))?", RegexOptions.CultureInvariant, 75)]
    private static partial Regex Marker();
    [GeneratedRegex(@"(?<![未非不])(?:クリア時|クリアしたら|成功時)\s*[:、]?\s*$", Options, 75)]
    private static partial Regex JpClear();
    private const string OnClear = @"\b(?:on|upon|if|after) (?:a |we )?clear(?:ing)?\b";
    [GeneratedRegex(OnClear + @"\s*[:,]?\s*$", Options, 75)]
    private static partial Regex EnClearPrefix();
    [GeneratedRegex(@"^\s*" + OnClear, Options, 75)]
    private static partial Regex EnClearSuffix();
    [GeneratedRegex(@"(?<!\+)" + Number + @"(?:(?:\s*(?<scale>万|million|k|m)(?![A-Za-z0-9]))(?:\s*(?:gil\b|ギル))?|\s*(?:gil\b|ギル)|(?<=,[0-9]{3})(?![0-9.,]))", Options, 75)]
    private static partial Regex ResultPrice();
    [GeneratedRegex(@"ギル|gil\b|支払|報酬|傭兵|出します|渡し|お礼|謝礼|クリア時|クリアのみ|(?:確認|チェック)(?:毎|ごと|につき)|[0-9]+(?:飯|食|周|回)\s*(?:につき|毎|ごと|あたり|/|:)?\s*[0-9.,]+万|万\s*/\s*[0-9]*(?:飯|食|周|回)", Options, 75)]
    private static partial Regex PaymentCue();
    [GeneratedRegex(@"万\s*(?:ダメ|damage|dps|HP|人|円|ドル|点|個|回|枚|体)|(?:ダメ(?:ージ)?|DPS|HP)\s*[0-9.,]+万", Options, 75)]
    private static partial Regex OtherUnit();
    [GeneratedRegex(@"[0-9]\s*万|million\b|[0-9]\s*[km]\b|[0-9]\s*gil\b|ギル|[0-9]\s*thousand\b", Options, 75)]
    private static partial Regex Scale();
    [GeneratedRegex(@"\b(?:usd|jpy|yen|dollars?|euros?|pounds?|billion|trillion|thousand|total|instead|less|more|under|over|approximately|about|roughly)\b|[円¥$€£≈<>±−]|[+~-]\s*[0-9]|(?:万|million|[0-9][km]|gil)\s*(?:%|~|damage|dps|hp|points?|coins?|/\s*(?!food|runs?\b)[a-z])|(?:\bper\b|/)\s*(?:hr|mins?|seconds?|day|week)s?\b", Options, 75)]
    private static partial Regex Unsupported();
    // With opaque markers there is no conversion to parse. Restrict checks for
    // spurious scales and qualifiers to the marker rather than the whole listing.
    [GeneratedRegex(@"\b(?:usd|jpy|yen|dollars?|euros?|pounds?|billion|trillion|thousand)\b|[円¥$€£≈<>±−]|(?:-|\b(?:about|roughly|approximately|over|under))\s*\[TLAMT_|\[TLAMT_[A-L]\]\s*(?:%|万|[km]\b|damage|dps|hp|points?|coins?|/\s*(?:hr|hours?|mins?|day|week|meal|player|person|raid)s?\b)", Options, 75)]
    private static partial Regex ExtraUnit();
    [GeneratedRegex(@"(?:\bgil\b|ギル|\bmillion\b|[0-9]\s*[km]\b)", Options, 75)]
    private static partial Regex Currency();
    [GeneratedRegex(@"万|TLAM|AMT_|\b(?:free|zero|nothing|pays?|paid|payment|reward|bonus|unpaid|without|k|m)\b", Options, 75)]
    private static partial Regex IncompletePrice();
    // A bare "run" or "pull" can describe the listing itself. A count or
    // slash makes it a unit. "Per" and "each" are checked separately.
    [GeneratedRegex(@"(?<min>最低|最小|下限|少なくとも|\bmin(?:imum)?\b|at least)|(?<max>最大|上限|まで|\bmax(?:imum)?\b|\bcap(?:ped)?\b|up to|at most)|(?<clear>クリア(?:時|のみ|したら|後|で|条件)|成功時|(?:on|upon|if|after|only (?:on|for)) (?:a |we )?clear(?:ing)?\b|clear only)|(?<food>飯|食|\bfood(?:\s+buff)?s?\b)|(?<run>周|(?<=[0-9/]\s*)\bruns?\b)|(?<check>(?:確認|チェック)(?:毎|ごと|につき)|(?:per|each|every) check)|(?<each>一人|1人|per person|each player|per player|each person|apiece)|(?<pull>回|プル|(?<=[0-9/]\s*)\bpulls?\b)|(?<hour>時間毎|per hour|hourly|/hour)|(?<neg>なし|無し|払わない|\b(?:no|not|without|unpaid|never)\b)|(?<otherRate>\b(?:per|each|every)\b)|(?<sum>\+|\bplus\b)", Options, 75)]
    private static partial Regex Conditions();
    private const string JpRate = @"(?<count>[1-9][0-9]?)\s*(?<item>飯|食|周)";
    private const string EnRate = @"(?:(?<count>[1-9][0-9]?)\s*)?(?<item>food(?: buff)?|run)s?\b";
    [GeneratedRegex(@"(?<![A-Za-z0-9.])" + JpRate + @"\s*(?:につき|毎|ごと|あたり|/|:)?\s*$", Options, 75)]
    private static partial Regex JpPrefix();
    [GeneratedRegex(@"^\s*/\s*" + JpRate, Options, 75)]
    private static partial Regex JpSuffix();
    [GeneratedRegex(@"(?:\b(?:per|for each|each)\s+" + EnRate + @"\s*[:,=]?|(?<![A-Za-z0-9.])(?=[0-9])" + EnRate + @"(?:\s*(?:=|:|pays|at)|\s+))\s*$", Options, 75)]
    private static partial Regex EnPrefix();
    [GeneratedRegex(@"^\s*(?:per\b|for each\b|/)\s*" + EnRate, Options, 75)]
    private static partial Regex EnSuffix();
    [GeneratedRegex(@"[0-9]\s*万", Options, 75)]
    private static partial Regex HasQuote();

    // Bind only immediate conditions or rates to their own amount. Other
    // instructions, caps and role assignments stay in their original gaps.
    private readonly record struct Quote(int Begin, int End, string Terms);
    private static Quote Read(string text, Match price, bool jp, int prior)
    {
        int begin = price.Index, end = begin + price.Length;
        var prefix = text[prior..begin];
        var condition = (jp ? JpClear() : EnClearPrefix()).Match(prefix);
        if (condition.Success) return new(begin - condition.Length, end, " on clear");
        if (!jp && EnClearSuffix().Match(text[end..]) is { Success: true } suffix)
            return new(begin, end + suffix.Length, " on clear");
        var rate = (jp ? JpPrefix() : EnPrefix()).Match(prefix);
        if (rate.Success) begin -= rate.Length;
        else
        {
            rate = (jp ? JpSuffix() : EnSuffix()).Match(text[end..]);
            if (!rate.Success) return new(begin, end, "");
            end += rate.Length;
        }
        string n = rate.Groups["count"].Success ? rate.Groups["count"].Value : "1";
        string unit = rate.Groups["item"].Value.ToLowerInvariant() is "周" or "run" ? "run" : "food buff";
        return new(begin, end, $" per {n} {unit}{(n == "1" ? "" : "s")}");
    }

    internal static string? Protect(string text)
    {
        if (!text.Contains('万')) return null;
        try
        {
            var source = text.Normalize(NormalizationForm.FormKC);
            if (!HasQuote().IsMatch(source) || OtherUnit().IsMatch(source) ||
                source.Contains("TLAMT", StringComparison.OrdinalIgnoreCase)) return null;
            var prices = SourcePrice().Matches(source);
            if (prices.Count is 0 or > 12 || prices.Count != OriginalPrice().Count(text) ||
                prices.Count != HasQuote().Count(source)) return null;
            var masked = new StringBuilder();
            int pos = 0;
            for (int i = 0; i < prices.Count; i++)
            {
                if (prices[i].Index < pos || prices[i].Index > 0 &&
                    char.IsAsciiLetter(source[prices[i].Index - 1])) return null;
                var quote = Read(source, prices[i], true, pos);
                masked.Append(source.AsSpan(pos, quote.Begin - pos)).Append("[TLAMT_").Append((char)('A' + i)).Append(']');
                pos = quote.End;
            }
            masked.Append(source.AsSpan(pos));
            return masked.Length <= 1500 ? masked.ToString() : null;
        }
        catch (RegexMatchTimeoutException) { return null; }
    }

    private static bool Value(Match match, bool japanese, out decimal gil)
    {
        gil = 0;
        var n = match.Groups["n"].Value;
        if (n.Length > 20 || !decimal.TryParse(n, NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands,
                CultureInfo.InvariantCulture, out var value)) return false;
        decimal multiple = japanese ? 10000 : match.Groups["scale"].Value.ToLowerInvariant() switch
        {
            "k" => 1000, "万" => 10000, "million" or "m" => 1000000, _ => 1
        };
        gil = multiple * value;
        return gil > 0 && gil == decimal.Truncate(gil);
    }

    private static IEnumerable<string> Terms(string text)
    {
        foreach (Match m in Conditions().Matches(text))
            foreach (var name in Conditions().GetGroupNames())
                if (name != "0" && m.Groups[name].Success) yield return name;
    }

    internal static bool NeedsCheck(string text, string candidate)
    {
        if (text.Contains('万') || candidate.Contains('万')) return true;
        var normalized = candidate.Normalize(NormalizationForm.FormKC);
        return normalized.AsSpan().IndexOfAnyInRange('0', '9') >= 0 && Scale().IsMatch(normalized);
    }

    internal static bool Explicit(string text)
    {
        try
        {
            return text.Contains('万') && HasQuote().IsMatch(text) && !OtherUnit().IsMatch(text) &&
                (PaymentCue().IsMatch(text) || SourcePrice().Replace(text, "").Trim().TrimEnd('!', '。', '?').Length == 0);
        }
        catch (RegexMatchTimeoutException) { return false; }
    }

    internal static string? Verify(string original, string candidate, out string display, bool protectedSource)
    {
        display = candidate;
        var source = original.Normalize(NormalizationForm.FormKC);
        var output = candidate.Normalize(NormalizationForm.FormKC);
        if (!protectedSource && !Explicit(source))
        {
            // Don't turn damage or quantities into gil. Never silently drop a 万 multiplier.
            if (HasQuote().Count(source) != HasQuote().Count(output) ||
                HasQuote().IsMatch(source) && (Currency().IsMatch(output) || PaymentCue().IsMatch(source)) ||
                (!Scale().IsMatch(source) && Scale().IsMatch(output))) return Warning;
            return RaidLanguage.PreservesAssignments(source, output) ? null : "Numbers or roles changed.";
        }
        var prices = SourcePrice().Matches(source);
        var originals = OriginalPrice().Matches(original);
        bool marked = protectedSource && output.Contains("TLAMT", StringComparison.OrdinalIgnoreCase);
        var format = marked ? Marker() : ResultPrice();
        var translations = format.Matches(output);
        if (prices.Count is 0 or > 12 || prices.Count != originals.Count || prices.Count != HasQuote().Count(source) ||
            (marked ? ExtraUnit().IsMatch(output) : Unsupported().IsMatch(source) || Unsupported().IsMatch(output)) ||
            Scale().IsMatch(SourcePrice().Replace(source, "")) ||
            Scale().IsMatch(format.Replace(output, ""))) return Warning;

        // A dropped, self-contained payment with an explicit condition can be
        // shown separately. Never guess the binding of several offers or attach
        // an amount to a specific player. Require the entire remaining token
        // sequence and no competing price, condition or marker fragment.
        if (protectedSource && !marked && prices.Count == 1 && translations.Count == 0)
        {
            var quote = Read(source, prices[0], true, 0);
            var rest = source.Remove(quote.Begin, quote.End - quote.Begin);
            if (quote.Terms == "" || string.IsNullOrWhiteSpace(rest) ||
                originals[0].Value.Normalize(NormalizationForm.FormKC) != prices[0].Value ||
                Terms(rest).Any() || Terms(output).Any() || Currency().IsMatch(output) ||
                IncompletePrice().IsMatch(output) || !RaidLanguage.PreservesAssignments(rest, output)) return Warning;
            display = $"{candidate} [{originals[0].Value}{quote.Terms}]";
            return ChatText.IsSafeLocal(display) ? null : Warning;
        }
        if (prices.Count != translations.Count) return Warning;

        int a = 0, b = 0;
        var result = new StringBuilder();
        for (int i = 0; i <= prices.Count; i++)
        {
            bool end = i == prices.Count;
            if (!end && (prices[i].Index < a || translations[i].Index < b)) return Warning;
            var originalQuote = end ? new Quote(source.Length, source.Length, "") : Read(source, prices[i], true, a);
            var translated = new Quote(output.Length, output.Length, "");
            if (!end)
            {
                var match = translations[i];
                translated = originalQuote.Terms == "" ? new(match.Index, match.Index + match.Length, "")
                    : Read(output, match, false, b);
            }
            var left = source[a..originalQuote.Begin];
            var right = output[b..translated.Begin];
            if (!RaidLanguage.PreservesAssignments(left, right)) return "Numbers or roles changed.";
            // A single amount has only one possible payment binding. Let its
            // qualifiers move across it, while roles and other numbers stay put.
            if (prices.Count == 1)
            {
                if (!end && !Terms(left).Concat(Terms(source[originalQuote.End..]))
                        .SequenceEqual(Terms(right).Concat(Terms(output[translated.End..])))) return Warning;
            }
            else if (!Terms(left).SequenceEqual(Terms(right))) return Warning;
            result.Append(right);
            if (end) break;
            var price = prices[i];
            var translation = translations[i];
            var literal = originals[i].Value;
            if (literal.Normalize(NormalizationForm.FormKC) != price.Value) return Warning;
            if (translated.Terms != originalQuote.Terms && !(protectedSource && translated.Terms == "")) return Warning;
            if (marked)
            {
                if (translation.Groups[1].Value[0] != 'A' + i) return Warning;
            }
            // A single recognizable price can be replaced wholesale even if the
            // model spelled out a different scale. Never trust its numeric value.
            // Literal dictionary entries and multiple unmarked prices still need
            // exact equivalence so we cannot hide a changed or swapped assignment.
            else if (!Value(price, true, out var gil) || !Value(translation, false, out var actual) ||
                ((!protectedSource || prices.Count > 1) && gil != actual)) return Warning;
            result.Append(literal).Append(originalQuote.Terms);
            a = originalQuote.End;
            b = translated.End;
        }
        display = result.ToString();
        return ChatText.IsSafeLocal(display) && !display.Contains("TLAMT", StringComparison.OrdinalIgnoreCase) &&
            (marked || !Unsupported().IsMatch(display)) ? null : Warning;
    }
}
