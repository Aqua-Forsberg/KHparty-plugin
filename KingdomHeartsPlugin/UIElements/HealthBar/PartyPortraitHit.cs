using System;
using System.Collections;
using System.Numerics;
using KingdomHeartsPlugin.Configuration;

namespace KingdomHeartsPlugin.UIElements.HealthBar;

// Only custom portraits drawn beyond the ring need an alpha mask. Retain
// one bit per pixel and reuse the exact same zoom and offsets as the artwork.
internal sealed class PartyPortraitMask
{
    private readonly BitArray visible;
    public int Width { get; }
    public int Height { get; }

    public PartyPortraitMask(int width, int height, int pitch, int format, ReadOnlySpan<byte> pixels)
    {
        if (width <= 0 || height <= 0 || width > 8192 || height > 8192 ||
            pitch < width * 4 || pixels.Length < (long)pitch * height)
            throw new ArgumentException("Invalid portrait pixels");
        if (format is not (28 or 29 or 87 or 88 or 91 or 93))
            throw new NotSupportedException($"Unsupported portrait format {format}");
        Width = width;
        Height = height;
        bool opaque = format is 88 or 93;
        visible = new BitArray(width * height, opaque);
        if (opaque) return;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
            if (pixels[y * pitch + x * 4 + 3] != 0) visible[y * width + x] = true;
    }

    public bool Contains(Vector2 uv) => uv.X >= 0 && uv.Y >= 0 && uv.X < 1 && uv.Y < 1 &&
        visible[(int)(uv.Y * Height) * Width + (int)(uv.X * Width)];
}

internal readonly record struct PartyPortraitHit(PartyPortraitMask Mask, Vector2 Offset, Vector2 Size)
{
    public static PartyPortraitHit Create(PartyPortraitMask mask, float scale, PartyPortrait framing)
    {
        var (min, size) = PortraitGeometry.ImageBounds(mask.Width, mask.Height, 180 * scale, framing);
        return new(mask, min + new Vector2(38 * scale), size);
    }

    public bool Contains(Vector2 relative) => Mask.Contains((relative - Offset) / Size);
}
