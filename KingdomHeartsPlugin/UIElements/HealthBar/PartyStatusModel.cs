using System;
using System.Collections.Generic;
using System.Linq;
using KingdomHeartsPlugin.Configuration;

namespace KingdomHeartsPlugin.UIElements.HealthBar;

internal sealed record PartyStatusInfo(uint Id, uint Icon, string Name, string Description,
    bool Debuff, bool Dispellable, float Remaining, int Stacks, uint SourceId, byte Priority = 0);

internal static class PartyStatusModel
{
    public static IReadOnlyList<PartyStatusInfo> Filter(IEnumerable<PartyStatusInfo>? statuses, bool debuffs,
        PartyStatusOptions options, uint localEntityId) => (statuses ?? Array.Empty<PartyStatusInfo>())
        .Where(s => s.Id != 0 && s.Icon != 0 && s.Debuff == debuffs &&
            (!debuffs || !options.OnlyDispellable || s.Dispellable) &&
            (!options.OnlyMine || (PartyModel.ValidEntity(localEntityId) && s.SourceId == localEntityId)))
        .OrderByDescending(s => s.Dispellable && debuffs).ThenByDescending(s => s.Priority).ToArray();

    public static string Duration(float seconds)
    {
        if (!float.IsFinite(seconds) || seconds <= 0) return "";
        if (seconds >= 3600) return $"{Math.Ceiling(seconds / 3600)}h";
        if (seconds >= 60) return $"{Math.Ceiling(seconds / 60)}m";
        return Math.Ceiling(seconds).ToString("0");
    }
}
