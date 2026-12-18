using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace TLPlus;

internal sealed record PartyFinderListing(string Recruiter, string Description)
{
    // Snapshot the listing while its native menu opens. The click handler keeps only managed text.
    public static unsafe PartyFinderListing? Read(nint address)
    {
        var addon = (AddonLookingForGroupDetail*)address;
        if (addon == null || !addon->DescriptionString.StringPtr.HasValue ||
            addon->DescriptionString.Length is <= 0 or > 4096) return null;
        var description = addon->DescriptionString.AsReadOnlySeStringSpan()
            .ExtractText(false, " ").ReplaceLineEndings(" ").Trim();
        if (description.Length == 0) return null;

        var leader = addon->PartyLeaderTextNode;
        var name = leader != null && leader->NodeText.StringPtr.HasValue && leader->NodeText.Length is > 0 and <= 512
            ? leader->NodeText.AsReadOnlySeStringSpan().ExtractText().Trim() : "";
        return new(name, description);
    }
}
