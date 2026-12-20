using System.Text;
using System.Text.RegularExpressions;

namespace TLPlus.Core;

internal static partial class JapaneseChat
{
    // Only whole incoming phrases have deterministic translations. A longer
    // message may be negated, quoted, conditional or asking about someone else.
    [GeneratedRegex(@"^もう\s*([1-9])\s*飯\s*(?:(?:いけますか|行けますか)\??|(?:いける|行ける)\?)$")]
    private static partial Regex FoodQuestion();

    // Form KC folds full-width !, w and ～ but leaves the Japanese wave dash 〜.
    // Match before stripping punctuation. ドマ is also a place name.
    private static string? PartyReassurance(string text) => text switch
    {
        "どま" or "どまい" or "どまです" or "どんまい" or "どんまいです" or "ドンマイ" => "No worries",
        "どま!" or "どまい!" or "どまです!" or "どんまい!" or "どんまいです!" or "ドンマイ!" => "No worries!",
        "どま~" or "どま〜" or "どまー" or "どまです~" or "どまです〜" or "どまですー"
            or "どんまい~" or "どんまい〜" or "どんまいー" => "No worries~",
        "どまw" or "どまですw" or "どまww" or "どまですww" or "どまwww" or "どまですwww" => "No worries lol",
        "どまどま" or "どまどま!" or "どんまいどんまい" or "どんまいどんまい!" => "No worries, no worries!",
        "どんまいどんまい!!" => "No worries, no worries!!",
        _ => null
    };

    public static string? LocalEnglish(ChatChannel channel, TranslationRequest request)
    {
        if (request.Direction != Direction.Incoming || request.SourceLanguage != "Japanese" ||
            !request.TargetLanguage.Equals("English", StringComparison.OrdinalIgnoreCase))
            return null;

        var text = request.Text.Normalize(NormalizationForm.FormKC).Trim();
        if (channel == ChatChannel.Party && PartyReassurance(text) is { } reassurance)
            return reassurance;

        var food = FoodQuestion().Match(text);
        if (food.Success)
        {
            string count = food.Groups[1].Value;
            return $"Can we keep going for {count} more food {(count == "1" ? "buff" : "buffs")}?";
        }

        return text.TrimEnd('。', '.', '!') switch
        {
            "離席します" or "離席しますね" or "離席" => "I'll be AFK.",
            "ちょっと離席します" or "少し離席します" or "少し離席" => "I'll be AFK for a bit.",
            "馬鹿野郎" or "ばかやろう" or "バカヤロウ" or "バカ野郎" or "ばか野郎" => "You idiot!",
            "ぽんこつ" or "ポンコツ" => "Klutz",
            "とんかつ" or "トンカツ" or "豚カツ" or "豚かつ" => "Tonkatsu (breaded pork cutlet)",
            "ふざけるな" or "ふざけんな" => "Cut the crap!",
            "てめ、ふざけるな" or "てめぇ、ふざけるな" or "てめえ、ふざけるな" => "Cut the crap, you bastard!",
            _ => null
        };
    }

    // Avoid priming a short standalone remark with the preceding raid conversation.
    [GeneratedRegex("これ|それ|あれ|ここ|そこ|あそこ|同じ|さっき|次|前の|どれ|どこ|どう|お願い|もう一度|もう一回")]
    private static partial Regex Reference();

    public static bool NeedsContext(string source, string text, string[] terms) =>
        source != "Japanese" || text.Trim().Length > 12 || terms.Length > 0 || Reference().IsMatch(text);
}
