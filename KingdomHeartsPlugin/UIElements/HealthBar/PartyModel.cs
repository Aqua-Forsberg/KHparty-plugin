using System;
using System.Collections.Generic;
using System.Linq;
using KingdomHeartsPlugin.Configuration;

namespace KingdomHeartsPlugin.UIElements.HealthBar;

internal sealed record PartyMemberInfo(ulong ContentId, uint EntityId, string Name, uint WorldId,
    string WorldName, uint JobId, uint Hp, uint MaxHp, byte Shield, bool InCombat = false,
    uint Mp = 0, uint MaxMp = 0, IReadOnlyList<PartyStatusInfo>? Statuses = null, bool StatusesAvailable = false)
{
    public string Key => ContentId != 0 ? $"cid:{ContentId}" : $"world:{WorldId}:{Name}";
    public float HpFraction => ResourceFraction(Hp, MaxHp);
    public float MpFraction => ResourceFraction(Mp, MaxMp);
    internal static float ResourceFraction(uint current, uint maximum) =>
        maximum == 0 ? 0 : Math.Min(current, maximum) / (float)maximum;
}

internal static class PartyModel
{
    public static List<PartyMemberInfo> SelectMembers(IEnumerable<PartyMemberInfo> party,
        ulong localContentId, uint localEntityId) => party
        .Where(m => !(localContentId != 0 && m.ContentId == localContentId) &&
                    !(ValidEntity(localEntityId) && m.EntityId == localEntityId))
        .Where(m => !string.IsNullOrWhiteSpace(m.Name))
        .DistinctBy(m => m.Key).Take(PartyLayouts.MaximumMembers).ToList();

    internal static bool ValidEntity(uint id) => id != 0 && id != 0xE0000000;

    internal static bool SameMember(PartyMemberInfo a, PartyMemberInfo b) =>
        a.ContentId != 0 && b.ContentId != 0 ? a.ContentId == b.ContentId :
        a.Name == b.Name && ((a.WorldId != 0 && a.WorldId == b.WorldId) ||
            (ValidEntity(a.EntityId) && a.EntityId == b.EntityId && (a.WorldId == 0 || b.WorldId == 0)));

    public static IReadOnlyList<PartyMemberInfo> MergeRoster(IReadOnlyList<PartyMemberInfo> live,
        IReadOnlyList<PartyMemberInfo> crossWorld, bool inDuty = false)
    {
        if (inDuty)
        {
            // The duty party includes matched players and replacements. The cross-world
            // list may still describe only the pre-queued group (even a different alliance).
            // It may supplement identity, but must never add/remove duty members or reorder them.
            return live.Select(member =>
            {
                var known = crossWorld.FirstOrDefault(c => SameMember(c, member));
                return known == null ? member : member with
                {
                    ContentId = member.ContentId != 0 ? member.ContentId : known.ContentId,
                    WorldId = member.WorldId != 0 ? member.WorldId : known.WorldId,
                    WorldName = member.WorldId != 0 ? member.WorldName : known.WorldName,
                };
            }).DistinctBy(m => m.Key).ToArray();
        }
        if (crossWorld.Count == 0) return live;
        // Outside a duty the cross-world roster defines membership; normal data supplies vitals.
        // Prefer normal roster order as a fallback until the HUD has its display indices.
        var order = crossWorld.All(c => live.Any(n => SameMember(c, n)))
            ? live.Where(n => crossWorld.Any(c => SameMember(c, n))).ToArray() : crossWorld;
        return order.Select(member =>
        {
            var roster = crossWorld.First(c => SameMember(c, member));
            var data = live.FirstOrDefault(n => SameMember(roster, n));
            return data == null ? roster : data with
            {
                ContentId = roster.ContentId != 0 ? roster.ContentId : data.ContentId,
                Name = roster.Name, WorldId = roster.WorldId != 0 ? roster.WorldId : data.WorldId,
                WorldName = roster.WorldId != 0 ? roster.WorldName : data.WorldName,
                JobId = data.JobId != 0 ? data.JobId : roster.JobId,
            };
        }).DistinctBy(m => m.Key).ToArray();
    }

    public static string ChoosePortraitPath(PartyPortrait entry, bool hurt, bool danger, bool combat) =>
        hurt && !string.IsNullOrWhiteSpace(entry.HurtImagePath) ? entry.HurtImagePath :
        danger && !string.IsNullOrWhiteSpace(entry.DangerImagePath) ? entry.DangerImagePath :
        combat && !string.IsNullOrWhiteSpace(entry.CombatImagePath) ? entry.CombatImagePath : entry.ImagePath;

    public static PartyPortrait? FindPortrait(IEnumerable<PartyPortrait> portraits, PartyMemberInfo member)
    {
        var list = portraits as IList<PartyPortrait> ?? portraits.ToList();
        var exact = member.ContentId == 0 ? null : list.FirstOrDefault(p => p.ContentId == member.ContentId);
        // Never use a name alone, or match a different known content ID.
        return exact ?? list.FirstOrDefault(p => (p.ContentId == 0 || member.ContentId == 0) &&
            member.WorldId != 0 && p.WorldId == member.WorldId &&
            string.Equals(p.Name, member.Name, StringComparison.Ordinal));
    }
}

internal readonly record struct PartyBarGeometry(float Maximum, float Current, float LongMaximum,
    float LongCurrent, float FullRing, float PixelsPerHp, float Multiplier)
{
    public static PartyBarGeometry Create(uint hp, uint maxHp, int fullRing, int minHp, int maxLengthHp, float hpPerPixel)
    {
        float ring = Math.Max(1, fullRing);
        float perPixel = float.IsFinite(hpPerPixel) ? Math.Max(1, hpPerPixel) : 100;
        if (maxHp == 0) return new(1, 0, 0, 0, ring, perPixel, 0);
        // Keep extreme/hand-edited configuration from producing unbounded windows.
        float effectiveMax = Math.Clamp((float)maxHp, Math.Max(1, minHp), Math.Max(Math.Max(1, minHp), maxLengthHp));
        effectiveMax = Math.Min(effectiveMax, ring + perPixel * 600);
        float multiplier = maxHp == 0 ? 0 : effectiveMax / maxHp;
        float effectiveHp = Math.Min(hp, maxHp) * multiplier;
        return new(effectiveMax / ring, effectiveHp / ring,
            Math.Max(0, (effectiveMax - ring) / perPixel),
            Math.Max(0, (effectiveHp - ring) / perPixel), ring, perPixel, multiplier);
    }

    public float FractionFor(uint hp) => Math.Clamp(hp * Multiplier / FullRing, 0, Maximum);
    public float LongFor(uint hp) => Math.Clamp((hp * Multiplier - FullRing) / PixelsPerHp, 0, LongMaximum);
}
