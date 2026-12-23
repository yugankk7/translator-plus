using System.Text.RegularExpressions;

namespace TLPlus.Core;

internal static class TranslationChecks
{
    internal static string? CheckLocal(string text, string? result, ChatChannel channel,
        string target, out string display, bool protectedSource = false)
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
                if (Payment.NeedsCheck(text, result)) return Payment.Verify(text, result, out display, protectedSource);
            }
            catch (RegexMatchTimeoutException) { return Payment.Warning; }
        }
        return RaidLanguage.PreservesAssignments(text, result) ? null : "Numbers or roles changed.";
    }
}
