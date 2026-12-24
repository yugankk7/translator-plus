using System.Text;
using System.Text.RegularExpressions;

namespace TLPlus.Core;

internal static partial class RaidLanguage
{
    // Check both incoming and outgoing translations. Reject lost, invented or reordered numeric
    // and role tokens. Equivalent full-width forms are common in Japanese.
    [GeneratedRegex(@"(?<![A-Za-z])(?:MT|ST|H[12]|D[1-4]){2,}(?![A-Za-z0-9])|MT|ST|H[12]|D[1-4]|[0-9]+(?:\.[0-9]+)?%?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Token();

    public static bool PreservesAssignments(string source, string translation) =>
        Tokens(source).SequenceEqual(Tokens(translation), StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"\bone +more +(?:pull|try|attempt|run)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OneMore();
    [GeneratedRegex(@"(?:もう|あと) *1 *回(?!目|[0-9])")]
    private static partial Regex ExtraAttempt();

    internal static bool PreservesOutgoing(string source, string result, string target)
    {
        if (PreservesAssignments(source, result)) return true;
        // One more attempt is the only implicit digit allowed. Never relax a
        // separate numeric instruction, role, food duration or payment.
        if (!target.Equals("Japanese", StringComparison.OrdinalIgnoreCase) || Tokens(source).Any() ||
            !Tokens(result).SequenceEqual(["1"])) return false;
        var english = source.Normalize(NormalizationForm.FormKC);
        return OneMore().Count(english) == 1 && ExtraAttempt().IsMatch(result.Normalize(NormalizationForm.FormKC));
    }

    // A clock is one ordered token. Keep ordinary digits, ratios, durations and
    // role labels on the strict path. Outgoing submissions never use this rule.
    [GeneratedRegex(@"(?:(?<![A-Za-z0-9.:])|(?<=[Ll][Tt]))(?<hour>[01]?[0-9]|2[0-3])(?:時(?!間|空)(?:(?<minutes>[0-5]?[0-9])分|(?<half>半)|(?![0-9]))|:(?<minutes>[0-5][0-9])(?![0-9:%]))", RegexOptions.CultureInvariant, 75)]
    private static partial Regex Clock();

    [GeneratedRegex(@"\b(?<start>start(?:s|ing)?|begin(?:s|ning)?)\s*(?:at\s*)?$|\b(?<end>until|till|by|up to|ends?(?: at)?)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 75)]
    private static partial Regex BeforeClock();

    [GeneratedRegex(@"\b(until|till|starts? at|ends? at) ([01]?[0-9]|2[0-3])(?=[.!?]?(?:$|\s*$))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 75)]
    private static partial Regex BareHour();

    [GeneratedRegex(@"^\s*(?:(?<start>開始|から|start(?:s|ing)?\b)|(?<end>まで|終了|deadline\b|end(?:s|ing)?\b)|(?<meridiem>[ap]\.?m\b))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 75)]
    private static partial Regex AfterClock();

    internal static bool PreservesIncoming(string source, string translation)
    {
        if (source.AsSpan().IndexOfAny('時', ':', '：') < 0 && translation.AsSpan().IndexOfAny('時', ':', '：') < 0)
            return PreservesAssignments(source, translation);
        var left = source.Normalize(NormalizationForm.FormKC);
        var right = translation.Normalize(NormalizationForm.FormKC);
        var original = Clock().Matches(left);
        if (original.Count > 0 && left.Contains('時')) right = BareHour().Replace(right, "$1 $2:00");
        var result = Clock().Matches(right);
        if (original.Count != result.Count) return false;
        int a = 0, b = 0;
        for (int i = 0; i < original.Count; i++)
        {
            var x = original[i];
            var y = result[i];
            if (Minutes(x) != Minutes(y) || !PreservesAssignments(left[a..x.Index], right[b..y.Index])) return false;
            int from = Purpose(left, x), to = Purpose(right, y);
            if (from != to && (from >= 2 || to >= 2 || from != 0 && to != 0)) return false;
            a = x.Index + x.Length;
            b = y.Index + y.Length;
        }
        return PreservesAssignments(left[a..], right[b..]);

        static int Minutes(Match m) => int.Parse(m.Groups["hour"].Value) * 60 +
            (m.Groups["half"].Success ? 30 : m.Groups["minutes"].Success ? int.Parse(m.Groups["minutes"].Value) : 0);

        static int Purpose(string s, Match m)
        {
            var after = AfterClock().Match(s[(m.Index + m.Length)..]);
            var cue = after.Success ? after : BeforeClock().Match(s[..m.Index]);
            if (cue.Groups["meridiem"].Success)
                return char.ToUpperInvariant(cue.Groups["meridiem"].Value[0]) == 'A' ? 2 : 3;
            return cue.Groups["start"].Success ? 1 : cue.Groups["end"].Success ? -1 : 0;
        }
    }

    internal static IEnumerable<string> Tokens(string text)
    {
        var normalized = text.Normalize(NormalizationForm.FormKC);
        foreach (Match match in Token().Matches(normalized))
        {
            // Split only complete runs of adjacent role labels, never the ST inside "just".
            if (match.Length > 2 && char.IsAsciiLetter(match.Value[0]))
            {
                for (int i = 0; i < match.Length; i += 2) yield return match.Value.Substring(i, 2);
                continue;
            }
            if (char.IsAsciiLetter(match.Value[0]) && char.IsAsciiLetter(match.Value[1]) &&
                (match.Index > 0 && char.IsAsciiLetter(normalized[match.Index - 1]) ||
                 match.Index + match.Length < normalized.Length &&
                 char.IsAsciiLetter(normalized[match.Index + match.Length])))
                continue;
            yield return match.Value;
        }
    }
}
