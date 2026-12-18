using System.Runtime.CompilerServices;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Info;

namespace TLPlus;

// Framework-thread snapshot. Keep the IDs local and copy no native pointers.
// Current() reads this every frame, so store up to eight IDs inline.
internal struct PartyRoster
{
    [InlineArray(8)]
    private struct Members { private ulong first; }

    private long partyId;
    private int? crossWorldGroup;
    private int count;
    private Members members;

    public static unsafe PartyRoster Read(IPartyList party, ICondition conditions)
    {
        if (!conditions[ConditionFlag.ParticipatingInCrossWorldPartyOrAlliance])
            return Regular(party);

        // Outside a duty, Party Finder can populate only the cross-world roster.
        // Do not fall back to an old local group while the proxy is loading.
        var proxy = InfoProxyCrossRealm.Instance();
        return proxy == null ? new PartyRoster { crossWorldGroup = -1 }
            : CrossWorld(ref *proxy, party.PartyId);
    }

    public static PartyRoster Regular(IPartyList party)
    {
        var result = new PartyRoster { partyId = party.PartyId, count = party.Length };
        if (result.count is >= 1 and <= 8)
            for (int i = 0; i < result.count; i++)
                result.members[i] = party[i]?.ContentId ?? 0;
        return result;
    }

    public static PartyRoster CrossWorld(ref InfoProxyCrossRealm proxy, long partyId)
    {
        int index = proxy.LocalPlayerGroupIndex;
        var result = new PartyRoster { partyId = partyId, crossWorldGroup = index };
        if (proxy.GroupCount > proxy.CrossRealmGroups.Length || index >= proxy.GroupCount) return result;

        ref var group = ref proxy.CrossRealmGroups[index];
        result.count = group.GroupMemberCount;
        if (result.count is >= 1 and <= 8)
            for (int i = 0; i < result.count; i++)
                result.members[i] = group.GroupMembers[i].ContentId;
        return result;
    }

    public readonly string? Error(ulong character)
    {
        if (crossWorldGroup == null && count < 2)
            return "Party selected, but no group was found. Join a party or select a CWLS. Nothing was sent.";
        if (count is < 2 or > 8)
            return "Party roster unavailable. Wait for the group to load and retry /tl --where. Nothing was sent.";
        if (crossWorldGroup == null && partyId == 0)
            return "Cannot verify Party ID. Wait for the party to load and retry /tl --where. Nothing was sent.";

        ReadOnlySpan<ulong> ids = members[..count];
        for (int i = 0; i < ids.Length; i++)
            if (ids[i] == 0 || ids[..i].Contains(ids[i]))
                return "Party roster incomplete. Retry /tl --where after it updates. Nothing was sent.";
        return ids.Contains(character) ? null
            : "Your character is missing from the Party roster. Retry /tl --where. Nothing was sent.";
    }

    public readonly bool Matches(in PartyRoster other) =>
        partyId == other.partyId && crossWorldGroup == other.crossWorldGroup &&
        count == other.count && members[..].SequenceEqual(other.members[..]);
}
