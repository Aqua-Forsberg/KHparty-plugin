using System;
using System.Collections.Generic;
using System.Linq;
using KingdomHeartsPlugin.Configuration;

namespace KingdomHeartsPlugin.UIElements.HealthBar;

internal static class PartyPreviewModel
{
    private static readonly PartyMemberInfo[] Examples =
    {
        new(1, 1, "Example member 1", 0, "", 19, 160000, 160000, 0, Mp: 10000, MaxMp: 10000),
        new(2, 2, "Example member 2", 0, "", 24, 65000, 100000, 0, Mp: 0, MaxMp: 10000),
        new(3, 3, "Example member 3", 0, "", 20, 55000, 110000, 0, Mp: 5000, MaxMp: 10000),
        new(4, 4, "Example member 4", 0, "", 21, 140000, 160000, 0, Mp: 8000, MaxMp: 10000),
        new(5, 5, "Example member 5", 0, "", 28, 70000, 100000, 0, Mp: 6000, MaxMp: 10000),
        new(6, 6, "Example member 6", 0, "", 38, 90000, 110000, 0, Mp: 10000, MaxMp: 10000),
        new(7, 7, "Example member 7", 0, "", 42, 30000, 100000, 0, Mp: 3000, MaxMp: 10000),
    };

    public static void Normalize(Settings c)
    {
        c.PartyPortraits ??= new();
        var ids = new HashSet<Guid>();
        foreach (var portrait in c.PartyPortraits)
        {
            if (portrait.LibraryId == Guid.Empty || !ids.Add(portrait.LibraryId))
            {
                portrait.LibraryId = Guid.NewGuid();
                ids.Add(portrait.LibraryId);
            }
        }
        c.PartyPreviewSlots ??= new();
        while (c.PartyPreviewSlots.Count < PartyLayouts.MaximumMembers) c.PartyPreviewSlots.Add(new());
        for (int i = 0; i < PartyLayouts.MaximumMembers; i++)
        {
            var slot = c.PartyPreviewSlots[i] ??= new();
            if (slot.JobId == 0) slot.JobId = Examples[i].JobId;
            if (!Enum.IsDefined(slot.PortraitState)) slot.PortraitState = PartyPreviewPortraitState.Normal;
        }
    }

    public static PartyPortrait? Portrait(Settings c, int slot) =>
        c.PartyPreviewSlots[slot].PortraitId == Guid.Empty ? null :
            c.PartyPortraits.FirstOrDefault(p => p.LibraryId == c.PartyPreviewSlots[slot].PortraitId);

    public static IReadOnlyList<PartyMemberInfo> Members(Settings c)
    {
        Normalize(c);
        return Enumerable.Range(0, c.PartyPreviewFullParty ? PartyLayouts.MaximumMembers : 3).Select(i =>
        {
            var portrait = Portrait(c, i);
            // Synthetic identities stay unique per preview slot even if the same
            // saved character appears twice. Never feed these into live matching.
            return Examples[i] with { Name = portrait?.Name ?? Examples[i].Name, JobId = c.PartyPreviewSlots[i].JobId };
        }).ToArray();
    }
}

internal static class PartyPortraitImages
{
    public static T? LoadPreview<T>(PartyPortrait? entry, PartyPreviewPortraitState state, Func<string, T?> load) where T : class =>
        Load(entry, state == PartyPreviewPortraitState.Hurt, state == PartyPreviewPortraitState.Danger,
            state == PartyPreviewPortraitState.Combat, load);

    // Share the same state/normal-image fallback between previews and live frames.
    public static T? Load<T>(PartyPortrait? entry, bool hurt, bool danger, bool combat, Func<string, T?> load) where T : class
    {
        if (entry == null) return null;
        var path = PartyModel.ChoosePortraitPath(entry, hurt, danger, combat);
        var image = string.IsNullOrWhiteSpace(path) ? null : load(path);
        return image ?? (path != entry.ImagePath && !string.IsNullOrWhiteSpace(entry.ImagePath) ? load(entry.ImagePath) : null);
    }
}
