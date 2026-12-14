using System;
using System.Numerics;
using KingdomHeartsPlugin.Configuration;

namespace KingdomHeartsPlugin.UIElements.HealthBar;

internal static class PartyStatusLayout
{
    public static void Normalize(PartyLayout c)
    {
        c.Buffs ??= new(); c.Debuffs ??= new();
        foreach (var o in new[] { c.Buffs, c.Debuffs })
            NormalizeOptions(o);
        c.PartyStatusPlacements ??= new();
        while (c.PartyStatusPlacements.Count < PartyLayouts.MaximumMembers) c.PartyStatusPlacements.Add(new());
        for (int i = 0; i < PartyLayouts.MaximumMembers; i++)
        {
            var p = c.PartyStatusPlacements[i] ??= new();
            if (p.BuffOptions != null) NormalizeOptions(p.BuffOptions);
            if (p.DebuffOptions != null) NormalizeOptions(p.DebuffOptions);
            if (p.Buffs == null || !float.IsFinite(p.Buffs.X) || !float.IsFinite(p.Buffs.Y)) p.Buffs = new();
            if (p.Debuffs == null || !float.IsFinite(p.Debuffs.X) || !float.IsFinite(p.Debuffs.Y)) p.Debuffs = new();
        }
    }

    private static void NormalizeOptions(PartyStatusOptions o)
    {
        o.IconSize = float.IsFinite(o.IconSize) ? Math.Clamp(o.IconSize, 16, 64) : 24;
        o.IconsPerLine = Math.Clamp(o.IconsPerLine, 1, 20);
        o.MaximumIcons = Math.Clamp(o.MaximumIcons, 1, 60);
    }

    public static PartyStatusOptions Options(PartyLayout c, int slot, bool debuffs) => debuffs
        ? c.PartyStatusPlacements[slot].DebuffOptions ?? c.Debuffs
        : c.PartyStatusPlacements[slot].BuffOptions ?? c.Buffs;

    public static Vector2 CellSize(PartyStatusOptions o) => new(o.IconSize + 4, o.IconSize + (o.ShowTimers ? 16 : 4));
    public static Vector2 Cell(PartyStatusOptions o, int index)
    {
        int line = index / o.IconsPerLine, within = index % o.IconsPerLine;
        return new Vector2(o.Vertical ? line : within, o.Vertical ? within : line) * CellSize(o);
    }
    public static Vector2 Size(PartyStatusOptions o, int count)
    {
        int cells = Math.Max(1, Math.Min(count, o.MaximumIcons) + (count > o.MaximumIcons ? 1 : 0));
        int across = Math.Min(o.IconsPerLine, cells), lines = (cells + o.IconsPerLine - 1) / o.IconsPerLine;
        return new Vector2(o.Vertical ? lines : across, o.Vertical ? across : lines) * CellSize(o) + new Vector2(4, 20);
    }
    // Top-left anchor is stable as buffs appear/disappear or wrap to another line.
    public static Vector2 Offset(PartyLayout c, int slot, bool debuffs)
    {
        Normalize(c);
        var p = debuffs ? c.PartyStatusPlacements[slot].Debuffs : c.PartyStatusPlacements[slot].Buffs;
        if (p.IsPlaced) return new Vector2(p.X, p.Y) * PartyFrameLayout.Scale(c);
        float y = 128 * PartyFrameLayout.Scale(c) + 16 + PartyValueLayout.FontSize(c, false) + PartyValueLayout.FontSize(c, true);
        var buffs = Options(c, slot, false);
        if (debuffs && buffs.Enabled) y += Size(buffs, Math.Min(8, buffs.MaximumIcons)).Y + 6;
        return new(-128 * PartyFrameLayout.Scale(c), y);
    }
    public static void SetOffset(PartyLayout c, int slot, bool debuffs, Vector2 pixels)
    {
        Normalize(c);
        if (!float.IsFinite(pixels.X) || !float.IsFinite(pixels.Y)) return;
        var p = debuffs ? c.PartyStatusPlacements[slot].Debuffs : c.PartyStatusPlacements[slot].Buffs;
        var offset = Vector2.Clamp(pixels / PartyFrameLayout.Scale(c), new(-2048), new(2048));
        p.IsPlaced = true; p.X = offset.X; p.Y = offset.Y;
    }
    public static void CopyToAll(PartyLayout c, int slot)
    {
        Normalize(c); var p = c.PartyStatusPlacements[slot];
        for (int i = 0; i < PartyLayouts.MaximumMembers; i++) c.PartyStatusPlacements[i] = new()
        {
            BuffOptions = c.PartyStatusPlacements[i].BuffOptions,
            DebuffOptions = c.PartyStatusPlacements[i].DebuffOptions,
            Buffs = new() { IsPlaced = p.Buffs.IsPlaced, X = p.Buffs.X, Y = p.Buffs.Y },
            Debuffs = new() { IsPlaced = p.Debuffs.IsPlaced, X = p.Debuffs.X, Y = p.Debuffs.Y },
        };
    }
}
