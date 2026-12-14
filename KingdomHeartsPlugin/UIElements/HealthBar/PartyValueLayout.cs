using System;
using System.Numerics;
using KingdomHeartsPlugin.Configuration;

namespace KingdomHeartsPlugin.UIElements.HealthBar;

internal static class PartyValueLayout
{
    public static float FontSize(PartyLayout c, bool mp)
    {
        float size = mp ? c.PartyMpFontSize : c.PartyHpFontSize;
        return float.IsFinite(size) ? Math.Clamp(size, 12, 48) : 22;
    }

    public static void Normalize(PartyLayout c)
    {
        c.PartyValuePlacements ??= new();
        while (c.PartyValuePlacements.Count < PartyLayouts.MaximumMembers) c.PartyValuePlacements.Add(new());
        for (int i = 0; i < PartyLayouts.MaximumMembers; i++)
        {
            var p = c.PartyValuePlacements[i] ??= new();
            if (p.Hp == null || !float.IsFinite(p.Hp.X) || !float.IsFinite(p.Hp.Y)) p.Hp = new();
            if (p.Mp == null || !float.IsFinite(p.Mp.X) || !float.IsFinite(p.Mp.Y)) p.Mp = new();
        }
    }

    public static Vector2 Offset(PartyLayout c, int slot, bool mp)
    {
        Normalize(c);
        var p = mp ? c.PartyValuePlacements[slot].Mp : c.PartyValuePlacements[slot].Hp;
        float scale = PartyFrameLayout.Scale(c);
        if (p.IsPlaced) return new Vector2(p.X, p.Y) * scale;
        float y = 128 * scale + 8 + FontSize(c, mp) / 2;
        if (mp) y += FontSize(c, false) + 6;
        return new(0, y);
    }

    public static void SetOffset(PartyLayout c, int slot, bool mp, Vector2 pixels)
    {
        Normalize(c);
        if (!float.IsFinite(pixels.X) || !float.IsFinite(pixels.Y)) return;
        var p = mp ? c.PartyValuePlacements[slot].Mp : c.PartyValuePlacements[slot].Hp;
        // Store relative to the ring, never as a screen coordinate or character identity.
        var relative = Vector2.Clamp(pixels / PartyFrameLayout.Scale(c), new(-2048), new(2048));
        p.X = relative.X; p.Y = relative.Y; p.IsPlaced = true;
    }

    public static Vector2 ClampCenter(Vector2 center, Vector2 textBoxSize, Vector2 viewportPosition, Vector2 viewportSize) =>
        viewportPosition + PartyFrameLayout.Clamp(center - viewportPosition - textBoxSize / 2, textBoxSize, viewportSize) + textBoxSize / 2;

    public static void CopyToAll(PartyLayout c, int slot)
    {
        Normalize(c);
        var source = c.PartyValuePlacements[slot];
        for (int i = 0; i < PartyLayouts.MaximumMembers; i++)
            c.PartyValuePlacements[i] = new()
            {
                Hp = new() { X = source.Hp.X, Y = source.Hp.Y, IsPlaced = source.Hp.IsPlaced },
                Mp = new() { X = source.Mp.X, Y = source.Mp.Y, IsPlaced = source.Mp.IsPlaced },
            };
    }
}
