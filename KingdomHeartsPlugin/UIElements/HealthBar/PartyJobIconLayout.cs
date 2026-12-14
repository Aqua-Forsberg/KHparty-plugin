using System;
using System.Numerics;
using KingdomHeartsPlugin.Configuration;

namespace KingdomHeartsPlugin.UIElements.HealthBar;

internal static class PartyJobIconLayout
{
    public static bool ShouldShow(Settings c, bool hasPortrait, bool editing) =>
        c.PartyShowJobBadge && (hasPortrait || editing);

    public static void Normalize(PartyLayout c)
    {
        c.PartyJobIconPlacements ??= new();
        while (c.PartyJobIconPlacements.Count < PartyLayouts.MaximumMembers) c.PartyJobIconPlacements.Add(new());
        for (int i = 0; i < PartyLayouts.MaximumMembers; i++)
        {
            var icon = c.PartyJobIconPlacements[i] ??= new();
            if (icon.Position == null || !float.IsFinite(icon.Position.X) || !float.IsFinite(icon.Position.Y))
                icon.Position = new();
            icon.Size = float.IsFinite(icon.Size) ? Math.Clamp(icon.Size, 16, 128) : 40;
        }
    }

    public static float Size(PartyLayout c, int slot)
    {
        Normalize(c);
        return c.PartyJobIconPlacements[slot].Size;
    }

    public static Vector2 Offset(PartyLayout c, int slot)
    {
        Normalize(c);
        var p = c.PartyJobIconPlacements[slot].Position;
        return (p.IsPlaced ? new Vector2(p.X, p.Y) : new Vector2(0, 104)) * PartyFrameLayout.Scale(c);
    }

    public static void SetOffset(PartyLayout c, int slot, Vector2 pixels)
    {
        Normalize(c);
        if (!float.IsFinite(pixels.X) || !float.IsFinite(pixels.Y)) return;
        var p = c.PartyJobIconPlacements[slot].Position;
        var relative = Vector2.Clamp(pixels / PartyFrameLayout.Scale(c), new(-2048), new(2048));
        p.X = relative.X; p.Y = relative.Y; p.IsPlaced = true;
    }

    public static void SetSize(PartyLayout c, int slot, float pixels)
    {
        Normalize(c);
        if (float.IsFinite(pixels)) c.PartyJobIconPlacements[slot].Size = Math.Clamp(pixels, 16, 128);
    }

    public static void CopyToAll(PartyLayout c, int slot)
    {
        Normalize(c);
        var source = c.PartyJobIconPlacements[slot];
        for (int i = 0; i < PartyLayouts.MaximumMembers; i++)
            c.PartyJobIconPlacements[i] = new()
            {
                Size = source.Size,
                Position = new() { X = source.Position.X, Y = source.Position.Y, IsPlaced = source.Position.IsPlaced },
            };
    }
}
