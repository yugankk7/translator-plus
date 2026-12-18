using Dalamud.Game.Chat;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;
using TLPlus.Core;

namespace TLPlus;

internal static class ChatAdapter
{
    public static ChatChannel? Channel(XivChatType kind) => kind switch
    {
        XivChatType.Party or XivChatType.CrossParty => ChatChannel.Party,
        XivChatType.Say => ChatChannel.Say,
        XivChatType.CrossLinkShell1 => ChatChannel.Cwls1,
        XivChatType.CrossLinkShell2 => ChatChannel.Cwls2,
        XivChatType.CrossLinkShell3 => ChatChannel.Cwls3,
        XivChatType.CrossLinkShell4 => ChatChannel.Cwls4,
        XivChatType.CrossLinkShell5 => ChatChannel.Cwls5,
        XivChatType.CrossLinkShell6 => ChatChannel.Cwls6,
        XivChatType.CrossLinkShell7 => ChatChannel.Cwls7,
        XivChatType.CrossLinkShell8 => ChatChannel.Cwls8,
        _ => null
    };

    public static string? OtherPlayer(IChatMessage line, string localName)
    {
        if (line.IsHandled || string.IsNullOrWhiteSpace(localName) ||
            line.SourceKind is not (XivChatRelationKind.None or XivChatRelationKind.OtherPlayer or
                XivChatRelationKind.PartyMember or XivChatRelationKind.AllianceMember))
            return null;

        var player = line.Sender.Payloads.OfType<PlayerPayload>().FirstOrDefault();
        if (player == null && line.SourceKind == XivChatRelationKind.None) return null;
        var name = player?.PlayerName ?? line.Sender.TextValue;
        if (string.IsNullOrWhiteSpace(name) || name.Contains(localName, StringComparison.OrdinalIgnoreCase))
            return null;
        return name;
    }

    public static string Command(ChatChannel destination, string text)
    {
        if (!ChatText.IsSafeOutgoing(text)) throw new ArgumentException("Unsafe message.");
        return destination switch
        {
            ChatChannel.Party => "/party " + text,
            ChatChannel.Say => "/say " + text,
            _ when destination.CwlsSlot() is int slot => $"/cwlinkshell{slot} {text}",
            _ => throw new ArgumentOutOfRangeException(nameof(destination))
        };
    }
}

// Read only on the game thread. Never pass player IDs or the roster to the translator.
internal sealed class GameSession(IClientState client, IPlayerState player, IPartyList party)
{
    private readonly ulong character = player.ContentId;
    private readonly uint world = player.CurrentWorld.RowId;
    private readonly uint territory = client.TerritoryType;
    private readonly uint instance = client.Instance;
    private readonly long partyId = party.PartyId;
    private readonly ulong[] roster = Enumerable.Range(0, party.Length)
        .Select(i => party[i]?.ContentId ?? 0).ToArray();

    public bool HasParty => partyId != 0 && roster.Length is >= 2 and <= 8 &&
        roster.Contains(character) && !roster.Contains(0UL) && roster.Distinct().Count() == roster.Length;

    public bool Current()
    {
        if (!client.IsLoggedIn || !player.IsLoaded || character == 0 || character != player.ContentId ||
            world != player.CurrentWorld.RowId || territory != client.TerritoryType || instance != client.Instance ||
            partyId != party.PartyId || roster.Length != party.Length) return false;
        for (var i = 0; i < roster.Length; i++)
            if (roster[i] != party[i]?.ContentId) return false;
        return true;
    }
}
