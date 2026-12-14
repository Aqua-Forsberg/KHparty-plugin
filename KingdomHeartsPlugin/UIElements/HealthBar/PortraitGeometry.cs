using System;
using System.Collections.Generic;
using System.Numerics;
using KingdomHeartsPlugin.Configuration;

namespace KingdomHeartsPlugin.UIElements.HealthBar;

internal readonly record struct PortraitVertex(Vector2 Position, Vector2 Uv);

internal static class PortraitGeometry
{
    public static float Zoom(PartyPortrait? portrait) => portrait != null && float.IsFinite(portrait.Zoom)
        ? Math.Clamp(portrait.Zoom, .25f, 4) : 1;
    public static Vector2 Offset(PartyPortrait? portrait) => new(
        portrait != null && float.IsFinite(portrait.OffsetX) ? Math.Clamp(portrait.OffsetX, -100, 100) : 0,
        portrait != null && float.IsFinite(portrait.OffsetY) ? Math.Clamp(portrait.OffsetY, -100, 100) : 0);

    public static (Vector2 Min, Vector2 Size) ImageBounds(int width, int height, float diameter, PartyPortrait? portrait)
    {
        // Cover the circular opening at 1x. Apply one uniform scale to preserve aspect ratio.
        var imageSize = new Vector2(width, height) * (diameter / Math.Min(width, height) * Zoom(portrait));
        return (new Vector2(diameter / 2) + Offset(portrait) * (diameter / 100) - imageSize / 2, imageSize);
    }

    public static List<PortraitVertex> Create(int width, int height, float diameter, PartyPortrait? portrait)
    {
        if (width <= 0 || height <= 0 || !float.IsFinite(diameter) || diameter <= 0) return new();
        var center = new Vector2(diameter / 2);
        var (imageMin, imageSize) = ImageBounds(width, height, diameter, portrait);
        var imageMax = imageMin + imageSize;
        // Custom cutouts can keep their entire image, including transparent edges.
        // Use the same transform as the masked version so toggling never shifts it.
        if (portrait?.DrawOverRing == true)
            return new()
            {
                new(imageMin, Vector2.Zero),
                new(new(imageMax.X, imageMin.Y), Vector2.UnitX),
                new(imageMax, Vector2.One),
                new(new(imageMin.X, imageMax.Y), Vector2.UnitY)
            };
        var polygon = new List<Vector2>(64);
        for (int i = 0; i < 64; i++)
        {
            float angle = i * MathF.Tau / 64;
            polygon.Add(center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * (diameter / 2));
        }
        // Intersect the circular mask with the actual image rectangle. Zooming out or
        // panning never repeats edge pixels, and zooming in never spills across the ring.
        polygon = Clip(polygon, p => p.X - imageMin.X);
        polygon = Clip(polygon, p => imageMax.X - p.X);
        polygon = Clip(polygon, p => p.Y - imageMin.Y);
        polygon = Clip(polygon, p => imageMax.Y - p.Y);
        var result = new List<PortraitVertex>(polygon.Count);
        foreach (var p in polygon) result.Add(new(p, Vector2.Clamp((p - imageMin) / imageSize, Vector2.Zero, Vector2.One)));
        return result;
    }

    private static List<Vector2> Clip(List<Vector2> input, Func<Vector2, float> distance)
    {
        var output = new List<Vector2>();
        if (input.Count == 0) return output;
        var previous = input[^1];
        float previousDistance = distance(previous);
        foreach (var point in input)
        {
            float currentDistance = distance(point);
            if ((previousDistance >= 0) != (currentDistance >= 0))
                output.Add(Vector2.Lerp(previous, point, previousDistance / (previousDistance - currentDistance)));
            if (currentDistance >= 0) output.Add(point);
            previous = point;
            previousDistance = currentDistance;
        }
        return output;
    }
}
