using System.Text;
using System.Text.RegularExpressions;

namespace TLPlus.Core;

// Only for incoming Japanese Party messages translated into English. Never
// apply these equivalences to submissions, dictionary definitions or payments.
internal static partial class PartyPhrasing
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Role = @"(?<role>MT|ST|D[1-4]|H[12])";
    private static readonly string[] Ordinals =
        ["first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth", "ninth"];

    [GeneratedRegex(@"<se\.(?:[1-9]|1[0-6])> *\z", Options, 75)]
    private static partial Regex LastCue();

    // Display the original cue literally. Native submissions never use this path.
    internal static bool RestoreCue(string source, string result, out string display)
    {
        display = result;
        var cue = LastCue().Match(source);
        if (!cue.Success || cue.Index == 0 || source.AsSpan(0, cue.Index).ContainsAny('<', '>') ||
            result.AsSpan().ContainsAny('<', '>') || !RaidLanguage.PreservesIncoming(source[..cue.Index], result))
            return false;
        var restored = result + " " + cue.Value.TrimEnd();
        if (!ChatText.IsSafeLocal(restored) || !RaidLanguage.PreservesAssignments(source, restored)) return false;
        display = restored;
        return true;
    }

    [GeneratedRegex(@"^ *(?<phase>P[1-9]) *は *" + Role + @"(?:さん)? *(?:スタート|開始|開幕|から)", Options, 75)]
    private static partial Regex PhaseQuestion();
    [GeneratedRegex(@"\bfor +" + Role + @" +to +(?:start|open|begin) +(?<phase>P[1-9])\? *\z", Options, 75)]
    private static partial Regex PhaseAnswer();
    [GeneratedRegex(@"(?<![a-z0-9.+-])(?<n>[1-9])(?<kind>回|発)目(?: *" + Role + @"(?:さん)?(?<link>と|に))?", Options, 75)]
    private static partial Regex Counter();
    [GeneratedRegex(@"(?:(?<with>\bwith +" + Role + @" +on +)|(?<take>\b" + Role +
        @" +(?:takes?|gets?) +))?(?:the +)?\b(?<word>first|second|third|fourth|fifth|sixth|seventh|eighth|ninth) +(?<unit>one|pass|handoff|transfer|hit)\b", Options, 75)]
    private static partial Regex Ordinal();

    internal static bool Equivalent(string source, string result)
    {
        var left = source.Normalize(NormalizationForm.FormKC);
        var right = result.Normalize(NormalizationForm.FormKC);
        // The only permissible movement is one role with its own phase or
        // counter. A second assignment, time or strategy code stays strict.
        if (left.AsSpan().ContainsAny('時', ':', '<') || right.AsSpan().ContainsAny(':', '<')) return false;
        var original = RaidLanguage.Tokens(left).ToArray();
        var candidate = RaidLanguage.Tokens(right).ToArray();
        if (original.Length == 2 && candidate.Length == 2 && left.TrimEnd().EndsWith('?'))
        {
            var jp = PhaseQuestion().Match(left);
            var en = PhaseAnswer().Match(right);
            return jp.Success && en.Success && Same(jp, en, "phase") && Same(jp, en, "role");
        }
        if (original.Length is < 1 or > 2 || candidate.Length != original.Length - 1) return false;
        var counter = Counter().Match(left);
        var ordinal = Ordinal().Match(right);
        if (!counter.Success || !ordinal.Success || ordinal.NextMatch().Success ||
            !Ordinals[counter.Groups["n"].Value[0] - '1'].Equals(ordinal.Groups["word"].Value, StringComparison.OrdinalIgnoreCase))
            return false;
        bool hit = counter.Groups["kind"].Value == "発";
        if (hit != ordinal.Groups["unit"].Value.Equals("hit", StringComparison.OrdinalIgnoreCase)) return false;
        if (original.Length == 1) return true;
        return counter.Groups["role"].Success && Same(counter, ordinal, "role") &&
            (hit ? counter.Groups["link"].Value == "に" && ordinal.Groups["take"].Success :
                counter.Groups["link"].Value == "と" && ordinal.Groups["with"].Success);

        static bool Same(Match a, Match b, string group) =>
            a.Groups[group].Value.Equals(b.Groups[group].Value, StringComparison.OrdinalIgnoreCase);
    }
}
