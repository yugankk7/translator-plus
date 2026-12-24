using System.Text.RegularExpressions;

namespace TLPlus.Core;

internal static partial class JapaneseChat
{
    [GeneratedRegex(@"^もう\s*([1-9])\s*飯\s*(?:(?:いけますか|行けますか)\??|(?:いける|行ける)\?)$")]
    internal static partial Regex FoodQuestion();

    [GeneratedRegex("これ|それ|あれ|ここ|そこ|あそこ|同じ|さっき|次|前の|どれ|どこ|どう|お願い|もう一度|もう一回")]
    private static partial Regex Reference();

    // A greeting surrounded only by punctuation or a small face is self-contained.
    [GeneratedRegex(@"^[^\p{L}\p{N}]{0,20}[ノゞωツ]?[^\p{L}\p{N}]{0,10}(?:(?:よろしく|宜しく)お(?:願|ねが)い(?:いた)?します|よろしくです|こんにちは|こんばんは|初めまして)[^\p{L}\p{N}]{0,20}[ノゞωツ]?[^\p{L}\p{N}]{0,10}$", RegexOptions.NonBacktracking)]
    internal static partial Regex Greeting();

    internal static bool IsRequestGreeting(string text) => Greeting().IsMatch(text.Trim()) &&
        (text.Contains("よろしく") || text.Contains("宜しく")) && text.Contains("します");

    public static bool NeedsContext(string source, string text, bool baseMatch) =>
        source != "Japanese" || (!Greeting().IsMatch(text.Trim()) &&
            (text.Trim().Length > 12 || baseMatch || Reference().IsMatch(text)));
}
