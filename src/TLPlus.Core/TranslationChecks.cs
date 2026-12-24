using System.Text.RegularExpressions;

namespace TLPlus.Core;

internal static class TranslationChecks
{
    internal static string? CheckLocal(string text, string? result, ChatChannel channel,
        string target, out string display, bool protectedSource = false, bool allowPartyPhrasing = false)
    {
        display = result ?? "";
        if (result == null || !ChatText.IsSafeLocal(result)) return "Unsafe, empty or oversized translation.";
        int length = text.Trim().Length;
        if (length <= 12 && result.Trim().Length > 24 + 6 * length)
            return "Translation is unusually long for this message.";
        if (channel is ChatChannel.Party or ChatChannel.PartyFinder &&
            target.Equals("English", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                if (!protectedSource && result.Contains("[TLAMT_", StringComparison.OrdinalIgnoreCase))
                    return Payment.MarkerWarning;
                if (Payment.NeedsCheck(text, result)) return Payment.Verify(text, result, out display, protectedSource);
                if (RaidLanguage.PreservesIncoming(text, result)) return null;
                if (allowPartyPhrasing && channel == ChatChannel.Party &&
                    (PartyPhrasing.RestoreCue(text, result, out display) || PartyPhrasing.Equivalent(text, result)))
                    return null;
                return "Numbers or roles changed.";
            }
            catch (RegexMatchTimeoutException)
            {
                return text.Contains('万') ? Payment.Warning : "Could not verify the numbers or roles.";
            }
        }
        return RaidLanguage.PreservesAssignments(text, result) ? null : "Numbers or roles changed.";
    }
}
