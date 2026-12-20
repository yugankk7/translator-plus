using System.Text;
using System.Text.RegularExpressions;

namespace TLPlus.Core;

internal static partial class RaidLanguage
{
    // Match the current source only. Unrelated party chatter must not select raid terms.
    private sealed class Entry(string keywords, string hint)
    {
        public readonly string[] Keys = keywords.Split('|');
        public readonly string Hint = hint;
    }

    private static readonly Entry[] Glossary =
    [
        new("離席|AFK|BRB", "離席 = stepping away temporarily (AFK). No party departure is implied."),
        new("PT抜け|パーティを抜け|パーティーを抜け|leave the party", "PTを抜ける = leave the party."),
        new("馬鹿|ばか|バカ|idiot", "馬鹿野郎 / ばかやろう = you idiot. Keep the original tone."),
        new("ぽんこつ|ポンコツ", "ぽんこつ / ポンコツ = clumsy, hopeless or a klutz for people. For things, broken-down or junk."),
        new("とんかつ|トンカツ|豚カツ|豚かつ", "とんかつ = tonkatsu, a breaded pork cutlet."),
        new("ふざけ|フザケ", "ふざけるな = cut it out / cut the crap, depending on tone."),
        new("頭割|stack|stacks|stacking", "頭割り = stack to share damage."),
        new("ペア割|pair stacks|light party|ライトパーティー", "ペア割り = pair stacks. ライトパーティー = light party."),
        new("散開|spread|spreads|spreading", "散開 = spread. 基本散開 = standard spread positions. ゆる散開 = loose spread."),
        new("ミスっ|ミスし|messed up", "ミスった = I messed up / I messed up my mechanic."),
        new("時計回り|clockwise|counterclockwise|CCW|CW", "時計回り = clockwise. 反時計回り = counterclockwise."),
        new("時計散開|clock spot|clock spots|clock positions", "時計散開 = clock positions."),
        new("北基準|ボス基準|true north|boss relative", "北基準 = arena north. ボス基準 = boss relative."),
        new("外周|中央|内安置|外安置|center|edge", "外周 / 中央 = edge / center. 内安置 / 外安置 = inside / outside safe."),
        new("塔|tower|towers", "塔 = tower. 塔踏み = soak towers. 塔処理 = resolve towers."),
        new("人数指定|enumeration", "人数指定の頭割り = enumeration (exact count)."),
        new("サイコロ|順番|奇数|偶数|limit cut|odd|even", "サイコロ may mean numbered markers. 順番 = order. 奇数 / 偶数 = odd / even."),
        new("線取り|誘導|捨て|tether|tethers|bait|drop", "線取り = take a tether. 誘導 = bait or position. 捨てる = drop when describing AoEs."),
        new("軽減|mitigation|mitigate|mit|mits", "軽減 = mitigation. 軽減回し = mitigation plan."),
        new("牽制|アドル|リプ|feint|addle|reprisal", "牽制 / アドル / リプ = Feint / Addle / Reprisal."),
        new("全体|強攻撃|raidwide|tankbuster", "全体 = raidwide when describing damage. 強攻撃 = tankbuster."),
        new("無敵|invuln|invulnerability", "無敵 = invuln. 無敵受け = take a hit with invulnerability. Preserve who and when."),
        new("スイッチ|tank swap", "スイッチ = tank swap."),
        new("戻し|差し込み|蘇生|LB|raise|limit break", "戻し = heal back up. 差し込み = time a heal between hits. 蘇生 = raise. LB = limit break."),
        new("MT|ST|H1|H2|D1|D2|D3|D4", "MT / ST = main / off tank. H1 / H2 = healers. D1–D4 = DPS assignments."),
        new("担当|交代|フレキ|優先度|swap|flex|priority", "担当 = assignment. 交代 = swap. フレキ = flex. 優先度 = priority order."),
        new("近接|遠隔|キャス|暗黒|melee|ranged|caster|DRK", "近接 / 遠隔 / キャス = melee / ranged / caster. 暗黒 = Dark Knight."),
        new("マクロ|宣言|〆|空き|macro", "マクロ = assignment macro. 宣言 = call a role. 〆 = taken. 空き = open slot."),
        new("募集|野良|固定|傭兵|PF|pug|static|mercenary", "募集 = recruiting or PF listing. 野良 = pug. 固定 = static. 傭兵 = mercenary."),
        new("初見|予習|blind|first time", "初見 = first time. 予習済 = studied beforehand. 未予習 = blind/unprepared."),
        new("練習|安定|前半|後半|prog|practice", "練習 = practice/prog. 安定 = consistent. 前半 / 後半 = first / second half."),
        new("クリ目|時間切れ|済|enrage|clear", "クリ目 = aiming for clear. 時間切れ = enrage. 済 = cleared or already done."),
        new("消化|通し|周回|reclear|farm", "消化 = weekly reclear. 通し = consecutive floors. 周回 = farm runs."),
        new("箱|取り抜け|フリロ|loot|chest", "箱 = loot chest. 取り抜け = leave after winning loot. フリロ = free roll."),
        new("飯|food buff|raid food", "In raid scheduling, N飯 = N food buff durations. Keep the digit, e.g. もう1飯 = 1 more food buff. Do not infer minutes."),
        new("延長|ラス1|last pull", "延長 = extend. ラス1 = last pull."),
        new("ワイプ|ギブ|解散|一旦|wipe|disband", "ワイプ = wipe. ギブ = vote abandon. 解散 = disband. 一旦 = for now."),
        new("よろしく|お疲れ", "よろしくお願いします = greeting or request. お疲れ様でした = closing thanks."),
        new("どんまい|すみません|no worries", "どんまい = no worries. すみません = sorry or excuse me."),
        new("さん", "さん = name suffix."),
        new("かも|たぶん|多分|かな|might|probably", "かも / たぶん / かな = might / probably / wondering. Retain hedging.")
    ];

    public static string[] RelevantTerms(string text) => RelevantTerms(text, out _);

    public static string[] RelevantTerms(string text, out string normalized)
    {
        normalized = text.Normalize(NormalizationForm.FormKC);
        List<string>? selected = null;
        foreach (var entry in Glossary)
        {
            foreach (var key in entry.Keys)
            {
                if (!Matches(normalized, key)) continue;
                (selected ??= []).Add(entry.Hint);
                break;
            }
        }
        return selected?.ToArray() ?? [];
    }

    // Restrict kana abbreviations to complete words, e.g. ヒラさん but not ヒラメ.
    [GeneratedRegex(@"(?<![ァ-ヺー])(?:アムレン|アームズレングス|ナイサイ|ヘタピT(?![A-Za-z0-9])|ヘタピ|タンヒラ|ヒラ)(?![ァ-ヺー])")]
    private static partial Regex RaidWords();

    [GeneratedRegex(@"絶アレキ(?:サンダー)?(?![ァ-ヺー])")]
    private static partial Regex Alexander();

    [GeneratedRegex(@"(?<![A-Za-z0-9])TEA(?![A-Za-z0-9])")]
    private static partial Regex TeaAbbreviation();

    [GeneratedRegex(@"(?<![一-鿿々])手を攻撃")]
    private static partial Regex AttackHand();

    [GeneratedRegex(@"(?<![一-鿿々])断絶(?=来|練習|安定|[^一-鿿々]|$)")]
    private static partial Regex WormholeCall();

    // A source term is mandatory. Context can disambiguate a mechanic but cannot
    // independently introduce one. A phase number alone is shared by many fights.
    private static bool TeaEvidence(string source, IReadOnlyList<string> context)
    {
        bool phase = Matches(source, "P3");
        bool heart = source.Contains("真心");
        if (Alexander().IsMatch(source) || TeaAbbreviation().IsMatch(source) ||
            (source.Contains("ナイサイ") && source.Contains("時間停止")) ||
            (phase && source.Contains("停止") && source.Contains("ヒラ先") && source.Contains("断絶"))) return true;
        foreach (var line in context)
        {
            var recent = line.Normalize(NormalizationForm.FormKC);
            if (Alexander().IsMatch(recent) || TeaAbbreviation().IsMatch(recent)) return true;
            phase |= Matches(recent, "P3");
            heart |= recent.Contains("真心");
        }
        return phase && heart;
    }

    // Add only matching hints, after context selection. A miss reuses the original array.
    internal static string[] EnglishHints(string source, IReadOnlyList<string> context, string[] terms)
    {
        List<string>? extra = null;
        void Add(string hint)
        {
            extra ??= [];
            if (!extra.Contains(hint)) extra.Add(hint);
        }

        foreach (var match in RaidWords().EnumerateMatches(source))
        {
            var word = source.AsSpan(match.Index, match.Length);
            var hint = word switch
            {
                "アムレン" or "アームズレングス" => "アムレン / アームズレングス = Arm's Length.",
                "ナイサイ" => "ナイサイ = Nisi. Keep giver, receiver and role labels verbatim.",
                "ヘタピT" => "ヘタピT = a clumsy tank, often self-deprecating.",
                "ヘタピ" => "ヘタピ = clumsy or not very good at something.",
                "タンヒラ" => "タンヒラ = tanks and healers.",
                "ヒラ" => "ヒラ = healer.",
                _ => null
            };
            if (hint != null) Add(hint);
        }
        if (Alexander().IsMatch(source)) Add("絶アレキ = The Epic of Alexander (Ultimate), TEA.");
        if (AttackHand().IsMatch(source)) Add("手を攻撃 = attack the hand (the target).");
        bool wormhole = WormholeCall().IsMatch(source) && !source.Contains("通信") && !source.Contains("連絡");
        bool stasis = source.Contains("時間停止");
        if ((wormhole || stasis) && TeaEvidence(source, context))
        {
            if (wormhole) Add("In TEA, 断絶 = Wormhole Formation.");
            if (stasis) Add("In TEA, 時間停止 = Temporal Stasis.");
        }
        return extra == null ? terms : [.. extra, .. terms];
    }

    private static bool Matches(ReadOnlySpan<char> source, string key)
    {
        if (!char.IsAscii(key[0])) return source.Contains(key, StringComparison.Ordinal);
        // English abbreviations such as ST must not match inside "just".
        int start = 0;
        int offset;
        while ((offset = source[start..].IndexOf(key, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            int index = start + offset;
            int end = index + key.Length;
            if ((index == 0 || !char.IsAsciiLetterOrDigit(source[index - 1])) &&
                (end == source.Length || !char.IsAsciiLetterOrDigit(source[end])))
                return true;
            start = end;
        }
        return false;
    }

    // Check both incoming and outgoing translations. Reject lost, invented or reordered numeric
    // and role tokens. Equivalent full-width forms are common in Japanese.
    [GeneratedRegex(@"MT|ST|H[12]|D[1-4]|[0-9]+(?:\.[0-9]+)?%?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Token();

    public static bool PreservesAssignments(string source, string translation) =>
        Tokens(source).SequenceEqual(Tokens(translation), StringComparer.OrdinalIgnoreCase);

    internal static IEnumerable<string> Tokens(string text)
    {
        var normalized = text.Normalize(NormalizationForm.FormKC);
        foreach (Match match in Token().Matches(normalized))
        {
            if (char.IsAsciiLetter(match.Value[0]) && char.IsAsciiLetter(match.Value[1]) &&
                (match.Index > 0 && char.IsAsciiLetter(normalized[match.Index - 1]) ||
                 match.Index + match.Length < normalized.Length &&
                 char.IsAsciiLetter(normalized[match.Index + match.Length])))
                continue;
            yield return match.Value;
        }
    }
}
