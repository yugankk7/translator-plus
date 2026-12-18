using System.Text;
using System.Text.RegularExpressions;

namespace TLPlus.Core;

internal static partial class RaidLanguage
{
    public static readonly IReadOnlyList<string> Glossary = Array.AsReadOnly<string>(
    [
        "頭割り = stack to share damage. ペア割り = pair stacks. ライトパーティー = light party.",
        "散開 = spread. 基本散開 = assigned standard spread positions. ゆる散開 = loose spread.",
        "時計回り / 反時計回り = clockwise / counterclockwise. 時計散開 = clock positions.",
        "北基準 = arena north reference. ボス基準 = boss relative. Do not assume north or a strat.",
        "外周 / 中央 = edge / center. 内安置 / 外安置 = inside safe / outside safe.",
        "塔踏み = soak towers. 塔処理 = resolve towers. 踏み抜き may mean triggering a trap.",
        "人数指定の頭割り = enumeration (exact count). Do not infer count.",
        "サイコロ alone often means numbered markers (Limit Cut). 順番 = order. 奇数 / 偶数 = odd / even.",
        "線取り = take a tether. 誘導 = bait or position. 捨てる = drop/place away when describing AoEs.",
        "軽減 = mitigation. 軽減回し = mitigation plan. 牽制 / アドル / リプ = Feint / Addle / Reprisal.",
        "全体 = raidwide when describing damage. 強攻撃 = tankbuster. 無敵 = invuln. スイッチ = tank swap.",
        "戻し = heal back up. 差し込み = time a heal between hits. 蘇生 = raise. LB = limit break.",
        "MT / ST = main / off tank. H1 / H2 = healer assignments. D1–D4 = DPS assignments.",
        "担当 = assigned responsibility. 交代 = swap. フレキ = flex. 優先度 = priority order.",
        "近接 / 遠隔 / キャス = melee / ranged / caster. 暗黒 = Dark Knight / DRK.",
        "マクロ = assignment macro. 宣言 = call a role. D3〆 = D3 taken. 空き = open slot.",
        "募集 = recruiting or PF listing. 野良 = pug. 固定 = static. 傭兵 = mercenary.",
        "初見 = first time. 予習済 = studied beforehand. 未予習 = blind/unprepared depending on context.",
        "練習 = practice/prog. 安定 = consistent. 前半 / 後半 = first / second half.",
        "クリ目 = aiming for clear. 時間切れ = enrage. 済 = cleared or already done in context.",
        "消化 = weekly reclear. 通し = consecutive run through floors. 周回 = farm runs.",
        "箱 = loot chest. 取り抜け = leave after winning loot. フリロ = free roll.",
        "飯 = raid food. 1飯 = one food buff duration. 延長 = extend. ラス1 = last pull.",
        "ワイプ = wipe. ギブ = vote abandon. 解散 = disband. 一旦 = for now.",
        "よろしくお願いします = greeting or request depending on context. お疲れ様でした = closing thanks.",
        "どんまい = no worries. すみません = sorry or excuse me. w / www = casual laughter.",
        "さん = name suffix. かも / たぶん / かな = might / probably / wondering. Retain hedging."
    ]);

    // A last guard on auto-sends. Reject lost, invented or reordered numeric
    // and role tokens. Equivalent full-width forms are common in Japanese.
    [GeneratedRegex(@"MT|ST|H[12]|D[1-4]|[0-9]+(?:\.[0-9]+)?%?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Token();

    public static bool PreservesAssignments(string source, string translation) =>
        Tokens(source).SequenceEqual(Tokens(translation), StringComparer.OrdinalIgnoreCase);

    private static IEnumerable<string> Tokens(string text)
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
