using System;
using System.Numerics;
using KingdomHeartsPlugin.Configuration;

namespace KingdomHeartsPlugin.UIElements.HealthBar;

internal static class PartyFrameLayout
{
    public static float Scale(PartyLayout c) => float.IsFinite(c.PartyScale) ? Math.Clamp(c.PartyScale, .25f, 2) : .65f;
    public static float Spacing(PartyLayout c) => float.IsFinite(c.PartySpacing) ? Math.Clamp(c.PartySpacing, 0, 100) : 12;
    // Reserve the name and both value rows even when hidden, so the ring stays put.
    public static Vector2 Size(PartyLayout c) => new(Math.Max(180, 256 * Scale(c) + 16), 256 * Scale(c) + 72);
    public static Vector2 RingOffset(PartyLayout c) => new((Size(c).X - 256 * Scale(c)) / 2, 26);

    public static void Normalize(PartyLayout c)
    {
        c.PartySlotPositions ??= new();
        while (c.PartySlotPositions.Count < PartyLayouts.MaximumMembers) c.PartySlotPositions.Add(new());
        for (int i = 0; i < PartyLayouts.MaximumMembers; i++)
        {
            var p = c.PartySlotPositions[i];
            if (p == null || !float.IsFinite(p.X) || !float.IsFinite(p.Y)) c.PartySlotPositions[i] = new();
        }
    }

    public static Vector2 Clamp(Vector2 position, Vector2 size, Vector2 viewportSize) =>
        Vector2.Clamp(position, Vector2.Zero, Vector2.Max(Vector2.Zero, viewportSize - size));

    public static Vector2 GetPosition(PartyLayout c, int slot, Vector2 viewportSize)
    {
        Normalize(c);
        var saved = c.PartySlotPositions[slot];
        var size = Size(c);
        if (saved.IsPlaced) return Clamp(new(saved.X, saved.Y), size, viewportSize);
        float x = float.IsFinite(c.PartyX) && c.PartyX >= 0 ? c.PartyX : viewportSize.X - size.X - 40;
        float y = float.IsFinite(c.PartyY) ? c.PartyY : 60;
        int rows = Rows(c, viewportSize);
        float step = Step(c);
        float groupHeight = step * rows - Spacing(c);
        y = Math.Clamp(y, 0, Math.Max(0, viewportSize.Y - groupHeight));
        return Clamp(new(x - slot / rows * (Math.Max(size.X, StatusWidth(c)) + Spacing(c)), y + slot % rows * step), size, viewportSize);
    }

    public static void SetPosition(PartyLayout c, int slot, Vector2 position, Vector2 viewportSize)
    {
        Normalize(c);
        position = Clamp(position, Size(c), viewportSize);
        c.PartySlotPositions[slot] = new() { IsPlaced = true, X = position.X, Y = position.Y };
    }

    public static void ArrangeVertically(PartyLayout c, Vector2 viewportSize)
    {
        var first = GetPosition(c, 0, viewportSize);
        int rows = Rows(c, viewportSize);
        float step = Step(c);
        float y = Math.Min(first.Y, Math.Max(0, viewportSize.Y - step * rows + Spacing(c)));
        for (int i = 0; i < c.SlotCount; i++)
            SetPosition(c, i, new(first.X - i / rows * (Math.Max(Size(c).X, StatusWidth(c)) + Spacing(c)), y + i % rows * step), viewportSize);
    }

    private static float StatusWidth(PartyLayout c)
    {
        PartyStatusLayout.Normalize(c);
        float width = 0;
        for (int i = 0; i < c.SlotCount; i++)
        foreach (bool debuffs in new[] { false, true })
        {
            var options = PartyStatusLayout.Options(c, i, debuffs);
            if (options.Enabled) width = Math.Max(width, PartyStatusLayout.Size(options, 8).X);
        }
        return width;
    }
    private static float Step(PartyLayout c)
    {
        PartyStatusLayout.Normalize(c);
        float height = 0;
        for (int i = 0; i < c.SlotCount; i++)
        {
            var buffs = PartyStatusLayout.Options(c, i, false); var debuffs = PartyStatusLayout.Options(c, i, true);
            height = Math.Max(height, (buffs.Enabled ? PartyStatusLayout.Size(buffs, 8).Y + 6 : 0) +
                (debuffs.Enabled ? PartyStatusLayout.Size(debuffs, 8).Y + 6 : 0));
        }
        return Size(c).Y + Spacing(c) + height;
    }
    private static int Rows(PartyLayout c, Vector2 viewportSize) => Math.Max(1, Math.Min(c.SlotCount, (int)((viewportSize.Y + Spacing(c)) / Step(c))));
}
