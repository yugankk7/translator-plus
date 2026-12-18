using FFXIVClientStructs.FFXIV.Client.UI.Info;
using FFXIVClientStructs.FFXIV.Client.UI.Shell;
using TLPlus.Core;
using AgentChatLog = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentChatLog;

namespace TLPlus;

// These are compose IDs, not XivChatType log values. Retain the CWLS identity
// only for the pending command, never in settings, diagnostics or API requests.
internal readonly record struct ChatSelection(int Input, int Shell, int Temporary,
    bool HasOverride = false, string? CwlsName = null, uint Foundation = 0, ushort Membership = 0)
{
    // Outside a /reply sequence the shell leaves TempChatType at -2.
    // During a reply it can hold the previous channel, even the selected one.
    private const int NoTemporaryChannel = -2;

    public ChatChannel? Resolve(out string? error)
    {
        error = null;
        if (Input != Shell)
            error = $"Chat input ({Input}) and game channel ({Shell}) disagree. Reselect the channel.";
        else if (Temporary != NoTemporaryChannel)
            error = $"Temporary chat target ({Temporary}). Select a regular channel first.";
        else if (HasOverride)
            error = "Temporary command or tell details present. Clear the reply and reselect your channel.";
        else if (Input == 1) return ChatChannel.Say;
        else if (Input == 2) return ChatChannel.Party;
        else if (Input is >= 9 and <= 16)
        {
            if (!string.IsNullOrWhiteSpace(CwlsName) && Membership is >= 1 and <= 3)
                return ChatChannel.Cwls1 + (Input - 9);
            error = $"Cannot verify membership in CWLS {Input - 8}. Check the selected slot.";
        }
        else
            error = "Unsupported chat channel. Select Party, Say (public) or CWLS 1–8 in FFXIV.";
        return null;
    }

    // Only called on the framework thread. No native pointers cross an await.
    public static unsafe ChatSelection? Read()
    {
        var agent = AgentChatLog.Instance();
        var shell = RaptureShellModule.Instance();
        if (agent == null || shell == null || agent->ChannelLabel.Length == 0) return null;

        int input = (int)agent->CurrentChannel;
        var selection = new ChatSelection(input, shell->ChatType, shell->TempChatType,
            shell->TempChatCommand.Length != 0 || shell->TempTellName.Length != 0 ||
            shell->TempTellWorld.Length != 0 || shell->TempTellWorldId != 0 ||
            shell->TempContentId != 0 || shell->TempAccountId != 0);
        if (input is < 9 or > 16) return selection;
        var proxy = InfoProxyCrossWorldLinkshell.Instance();
        if (proxy == null) return selection;
        ref var entry = ref proxy->CrossWorldLinkshells[input - 9];
        return selection with
        {
            CwlsName = entry.Name.ToString(),
            Foundation = entry.FoundationTime,
            Membership = entry.MembershipType
        };
    }
}
