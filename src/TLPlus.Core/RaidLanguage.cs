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
