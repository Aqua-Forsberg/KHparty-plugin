using KingdomHeartsPlugin.Configuration;

namespace KingdomHeartsPlugin.UIElements.HealthBar;

internal static class PartyLayouts
{
    public const int MaximumMembers = 7;
    public static bool IsFullParty(int otherMembers) => otherMembers > 3;
    public static PartyLayout Get(Settings c, bool fullParty)
    {
        // Existing flat layout fields remain the light-party layout for migration.
        c.FullPartyLayout ??= new() { PartyScale = .45f };
        c.SlotCount = 3; c.FullPartyLayout.SlotCount = MaximumMembers;
        return fullParty ? c.FullPartyLayout : c;
    }

    public static void Normalize(Settings c)
    {
        foreach (var full in new[] { false, true })
        {
            var layout = Get(c, full);
            PartyFrameLayout.Normalize(layout);
            PartyValueLayout.Normalize(layout);
            PartyJobIconLayout.Normalize(layout);
            PartyStatusLayout.Normalize(layout);
        }
    }
}
