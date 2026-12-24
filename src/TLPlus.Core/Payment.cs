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
    internal const string MarkerWarning = "The payment markers changed. Check the original.";
    internal const string TermsWarning = "The payment conditions could not be verified. Check the original.";
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Number = @"(?<![\d.,\-])(?<n>(?:[0-9]{1,3}(?:,[0-9]{3})+|[0-9]+)(?:\.[0-9]{1,6})?)";
    [GeneratedRegex(Number + @"\s*万(?:\s*(?:ギル|gil\b))?", Options, 75)]
    private static partial Regex SourcePrice();
    // Capture unnormalized text separately to retain e.g. １００万 and ２．５万.
    [GeneratedRegex(@"[0-9０-９]+(?:[,，.．][0-9０-９]+)*\s*万(?:\s*(?:ギル|gil\b))?", Options, 75)]
    private static partial Regex OriginalPrice();
    [GeneratedRegex(@"\[TLAMT_([A-L])\](?:\s*(?i:gil\b|ギル))?", RegexOptions.CultureInvariant, 75)]
    private static partial Regex Marker();
    [GeneratedRegex(@"(?<![未非不])(?:クリア時|クリアしたら|成功時)\s*[:、]?\s*(?:(?<bonus>\+)\s*)?$", Options, 75)]
    private static partial Regex JpClear();
    private const string OnClear = @"\b(?:on|upon|if|after) (?:a |we )?clear(?:ing)?\b";
    [GeneratedRegex(OnClear + @"\s*[:,]?\s*$", Options, 75)]
    private static partial Regex EnClearPrefix();
    [GeneratedRegex(@"^\s*" + OnClear, Options, 75)]
    private static partial Regex EnClearSuffix();
    [GeneratedRegex(@"(?<![無非未])(?:保証|保障)\s*[:、]?\s*$", Options, 75)]
    private static partial Regex JpGuarantee();
    [GeneratedRegex(@"^\s*(?:保証|保障)(?!\s*[:、]?\s*[0-9]|なし|無し)", Options, 75)]
    private static partial Regex JpGuaranteeSuffix();
    [GeneratedRegex(@"\bguarantee(?:d)?\s*[:,]?\s*$", Options, 75)]
    private static partial Regex EnGuarantee();
    [GeneratedRegex(@"^\s+guaranteed\b(?!\s*[:、]?\s*(?:\[TLAMT_|[0-9]))", Options, 75)]
    private static partial Regex EnGuaranteeSuffix();
    [GeneratedRegex(@"(?:" + OnClear + @"\s*[:,]?\s*(?:\+|plus\b|bonus\b)|(?:\+|\bplus\b))\s*$", Options, 75)]
    private static partial Regex EnBonus();
    [GeneratedRegex(@"\bclear time\s*[:,]?\s*(?=(?:\[TLAMT_A\]|[0-9]))", Options, 75)]
    private static partial Regex ClearTimeLabel();
    [GeneratedRegex(@"\+(?=[0-9][0-9,.]*\s*万\s*" + OnClear + ")", Options, 75)]
    private static partial Regex LiteralClearBonus();
    // Keep bounded Japanese clauses whose English contract terms are uncertain.
    // Never swallow a role, strategy code, or an adjacent second price.
    [GeneratedRegex(@"(?:^|(?<=[\s、。/・(]))(?!(?:確認|チェック)(?:ごと|につき))(?:[0-9]{1,2}(?:セット|時間|人|回|箱)(?:毎|ごと|につき|当たり|あたり)?|[一-鿿ぁ-んァ-ヺー]{1,12}(?:時のみ|の場合|ごとに|につき|限定|参加賞|未達時)|参加賞|未クリア時|初回のみ|未達時|クリアのみ|最低保証|無保証|保証なし|成功報酬)\s*[:、]?\s*$", Options, 75)]
    private static partial Regex OpaquePrefix();
    [GeneratedRegex(@"^(?:/(?:箱|セット|時間|人|回)|以上|以下|ずつ|保証なし)(?=$|[\s、。/・)])", Options, 75)]
    private static partial Regex OpaqueSuffix();
    [GeneratedRegex(@"(?<!\+)" + Number + @"(?:(?:\s*(?<scale>万|million|k|m)(?![A-Za-z0-9]))(?:\s*(?:gil\b|ギル))?|\s*(?:gil\b|ギル)|(?<=,[0-9]{3})(?![0-9.,]))", Options, 75)]
    private static partial Regex ResultPrice();
    [GeneratedRegex(@"ギル|gil\b|支払|報酬|傭兵|出します|渡し|お礼|謝礼|クリア時|クリアのみ|保証|保障|(?:確認|チェック)(?:毎|ごと|につき)|[0-9]+(?:飯|食|周|回)\s*(?:につき|毎|ごと|あたり|当たり|当り|/|:)?\s*[0-9.,]+万|万\s*/\s*[0-9]*(?:飯|食|周|回)", Options, 75)]
    private static partial Regex PaymentCue();
    [GeneratedRegex(@"万\s*(?:ダメ|damage|dps|HP|人|円|ドル|点|個|回|枚|体)|(?:ダメ(?:ージ)?|DPS|HP)\s*[0-9.,]+万", Options, 75)]
    private static partial Regex OtherUnit();
    [GeneratedRegex(@"[0-9]\s*万|million\b|[0-9]\s*[km]\b|[0-9]\s*gil\b|ギル|[0-9]\s*thousand\b", Options, 75)]
    private static partial Regex Scale();
    [GeneratedRegex(@"\b(?:usd|jpy|yen|dollars?|euros?|pounds?|billion|trillion|thousand|total|instead|less|more|under|over|approximately|about|roughly)\b|[円¥$€£≈<>±−]|[+~-]\s*[0-9]|(?:万|million|[0-9][km]|gil)\s*(?:%|~|damage|dps|hp|points?|coins?|/\s*(?!food|runs?\b|(?:MT|ST|H[12]|D[1-4])(?![a-z0-9]))[a-z])|(?:\bper\b|/)\s*(?:hr|mins?|seconds?|day|week)s?\b", Options, 75)]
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
    [GeneratedRegex(@"(?<min>最低|最小|下限|少なくとも|\bmin(?:imum)?\b|at least)|(?<max>最大|上限|まで|\bmax(?:imum)?\b|\bcap(?:ped)?\b|\bup to(?!\s+(?:you|them|us|the group|the party)\b)|at most|\buntil\b)|(?<clear>クリア(?:時|のみ|したら|後|で|条件)|成功時|(?:on|upon|if|after|only (?:on|for)) (?:a |we )?clear(?:ing)?\b|clear only)|(?<food>飯|食|\bfood(?:\s+buff)?s?\b)|(?<run>周(?!回)|(?<=[0-9/]\s*)\bruns?\b)|(?<check>(?:確認|チェック)(?:毎|ごと|につき)|(?:per|each|every) check)|(?<each>一人|1人|per person|each player|per player|each person|apiece)|(?<pull>(?<!周)回|プル|(?<=[0-9/]\s*)\bpulls?\b)|(?<hour>時間毎|per hour|hourly|/hour)|(?<neg>なし|無し|払わない|\b(?:no|not|without|unpaid|never)\b)|(?<otherRate>\b(?:per|each|every)\b)|(?<sum>\+|\bplus\b)|(?<guarantee>保証|保障|\bguarantee(?:s|d)?\b)|(?<bonus>追加|上乗せ|ボーナス|\b(?:extra|bonus|additional)\b)|(?<total>合計|総額|\btotal\b)", Options, 75)]
    private static partial Regex Conditions();
    private const string JpRate = @"(?<count>[1-9][0-9]?)\s*(?<item>飯|食|周)";
    private const string EnRate = @"(?:(?<count>[1-9][0-9]?)\s*)?(?<item>food(?: buff)?|run)s?\b";
    [GeneratedRegex(@"(?<![A-Za-z0-9.])" + JpRate + @"\s*(?:につき|毎|ごと|あたり|当たり|当り|/|:)?\s*$", Options, 75)]
    private static partial Regex JpPrefix();
    [GeneratedRegex(@"^\s*/\s*(?:(?<count>[1-9][0-9]?)\s*)?(?<item>飯|食|周)(?!回|事|RC)", Options, 75)]
    private static partial Regex JpSuffix();
    [GeneratedRegex(@"(?:\b(?:per|for each|each)\s+" + EnRate + @"\s*[:,=]?|(?<![A-Za-z0-9.])(?=[0-9])" + EnRate + @"(?:\s*(?:=|:|pays|at)|\s+))\s*$", Options, 75)]
    private static partial Regex EnPrefix();
    [GeneratedRegex(@"^\s*(?:per\b|for each\b|/)\s*" + EnRate, Options, 75)]
    private static partial Regex EnSuffix();
    [GeneratedRegex(@"[0-9]\s*万", Options, 75)]
    private static partial Regex HasQuote();

    // Bind only immediate conditions or rates to their own amount. Other
    // instructions, caps and role assignments stay in their original gaps.
    private readonly record struct Quote(int Begin, int End, string Terms, bool Verbatim = false);
    private const string ClearBonus = " bonus on clear";

    // The normalized text locates a quote. Slice the unmodified original only
    // when that entire slice normalizes back to exactly the same clause.
    private static string? Restore(Quote quote, Match price, Match raw, string source, string original)
    {
        if (raw.Value.Normalize(NormalizationForm.FormKC) != price.Value) return null;
        if (!quote.Verbatim) return raw.Value + quote.Terms;
        int start = raw.Index - (price.Index - quote.Begin);
        int length = quote.End - quote.Begin;
        if (start < 0 || length > original.Length - start) return null;
        var clause = original.Substring(start, length);
        return clause.Normalize(NormalizationForm.FormKC) == source[quote.Begin..quote.End] ? clause : null;
    }

    private static Quote Read(string text, Match price, bool jp, int prior)
    {
        int begin = price.Index, end = begin + price.Length;
        var prefix = text[prior..begin];
        var tail = text[end..];
        if (jp)
        {
            var unknown = OpaquePrefix().Match(prefix);
            var opaqueUnit = OpaqueSuffix().Match(tail);
            if (unknown.Success || opaqueUnit.Success)
                return new(begin - unknown.Length, end + opaqueUnit.Length, "", true);
        }
        else if (EnBonus().Match(prefix) is { Success: true } bonus)
        {
            var onClear = EnClearSuffix().Match(tail);
            if (onClear.Success || bonus.Value.Contains("clear", StringComparison.OrdinalIgnoreCase))
                return new(begin - bonus.Length, end + onClear.Length, ClearBonus);
        }
        var condition = (jp ? JpClear() : EnClearPrefix()).Match(prefix);
        if (condition.Success) return new(begin - condition.Length, end,
            jp && condition.Groups["bonus"].Success ? ClearBonus : " on clear");
        if (!jp && EnClearSuffix().Match(tail) is { Success: true } suffix)
            return new(begin, end + suffix.Length, " on clear");
        var guarantee = (jp ? JpGuarantee() : EnGuarantee()).Match(prefix);
        if (guarantee.Success) return new(begin - guarantee.Length, end, " guaranteed");
        var rate = (jp ? JpPrefix() : EnPrefix()).Match(prefix);
        if (rate.Success) begin -= rate.Length;
        else
        {
            rate = (jp ? JpSuffix() : EnSuffix()).Match(tail);
            if (!rate.Success)
            {
                var after = (jp ? JpGuaranteeSuffix() : EnGuaranteeSuffix()).Match(tail);
                return new(begin, end + after.Length, after.Success ? " guaranteed" : "");
            }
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
            return RaidLanguage.PreservesIncoming(source, output) ? null : "Numbers or roles changed.";
        }
        var prices = SourcePrice().Matches(source);
        var originals = OriginalPrice().Matches(original);
        bool marked = protectedSource && output.Contains("TLAMT", StringComparison.OrdinalIgnoreCase);
        // Some replies spell out the price instead of returning our marker.
        // Resolve these labels only when the original binds the same condition.
        var sourceUnits = source;
        if (protectedSource)
        {
            output = output.Replace('萬', '万');
            if (prices.Count == 1 && Read(source, prices[0], true, 0).Terms == " on clear")
                output = ClearTimeLabel().Replace(output, "on clear ");
            if (!marked && source.Contains("クリア時+"))
            {
                sourceUnits = source.Replace("クリア時+", "クリア時");
                output = LiteralClearBonus().Replace(output, "plus ");
            }
        }
        var format = marked ? Marker() : ResultPrice();
        var translations = format.Matches(output);
        if (prices.Count is 0 or > 12 || prices.Count != originals.Count || prices.Count != HasQuote().Count(source) ||
            (marked ? ExtraUnit().IsMatch(output) : Unsupported().IsMatch(sourceUnits) || Unsupported().IsMatch(output)) ||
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
            if ((quote.Terms == "" && !quote.Verbatim) || string.IsNullOrWhiteSpace(rest) ||
                Terms(rest).Any() || Terms(output).Any() || Currency().IsMatch(output) ||
                IncompletePrice().IsMatch(output) || !RaidLanguage.PreservesIncoming(rest, output)) return Warning;
            var restored = Restore(quote, prices[0], originals[0], source, original);
            if (restored == null) return Warning;
            display = $"{candidate} [{restored}]";
            return ChatText.IsSafeLocal(display) ? null : Warning;
        }
        if (prices.Count != translations.Count) return protectedSource ? MarkerWarning : Warning;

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
            if (!RaidLanguage.PreservesIncoming(left, right)) return "Numbers or roles changed.";
            // A single amount has only one possible payment binding. Let its
            // qualifiers move across it, while roles and other numbers stay put.
            if (prices.Count == 1)
            {
                if (!end && !Terms(left).Concat(Terms(source[originalQuote.End..]))
                        .SequenceEqual(Terms(right).Concat(Terms(output[translated.End..])))) return TermsWarning;
            }
            else if (!Terms(left).SequenceEqual(Terms(right))) return TermsWarning;
            // Do not join restored prices to translated words or neighboring markers.
            if (result.Length > 0 && right.Length > 0 && char.IsAsciiLetterOrDigit(right[0])) result.Append(' ');
            result.Append(right);
            if (end) break;
            var price = prices[i];
            var translation = translations[i];
            if (originalQuote.Verbatim && !marked) return Warning;
            if (translated.Terms != originalQuote.Terms && !(protectedSource && translated.Terms == "")) return TermsWarning;
            if (marked)
            {
                if (translation.Groups[1].Value[0] != 'A' + i) return MarkerWarning;
            }
            // A single recognizable price can be replaced wholesale even if the
            // model spelled out a different scale. Never trust its numeric value.
            // Literal dictionary entries and multiple unmarked prices still need
            // exact equivalence so we cannot hide a changed or swapped assignment.
            else if (!Value(price, true, out var gil) || !Value(translation, false, out var actual) ||
                ((!protectedSource || prices.Count > 1) && gil != actual)) return Warning;
            var restored = Restore(originalQuote, price, originals[i], source, original);
            if (restored == null) return Warning;
            if (result.Length > 0 && (char.IsAsciiLetterOrDigit(result[^1]) || right.Length == 0)) result.Append(' ');
            result.Append(restored);
            a = originalQuote.End;
            b = translated.End;
        }
        display = result.ToString();
        return ChatText.IsSafeLocal(display) && !display.Contains("TLAMT", StringComparison.OrdinalIgnoreCase) &&
            (marked || !Unsupported().IsMatch(display)) ? null : Warning;
    }
}
