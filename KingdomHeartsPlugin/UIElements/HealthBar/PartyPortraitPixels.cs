using System;
using System.Buffers.Binary;

namespace KingdomHeartsPlugin.UIElements.HealthBar;

internal static class PartyPortraitPixels
{
    // CharaView stores mask data in the alpha channel. Normalizing it before
    // resizing preserves portrait colours in pixels with zero alpha.
    public static void MakeOpaque(Span<byte> pixels, int width, int height, int pitch, int dxgiFormat)
    {
        int bytesPerPixel = dxgiFormat switch
        {
            28 or 29 or 87 or 88 or 91 or 93 or 24 => 4, // RGBA/BGRA8, RGB10A2
            10 or 11 => 8, // RGBA16 float / UNORM
            2 => 16, // RGBA32 float
            _ => throw new NotSupportedException($"Duty portrait texture format {dxgiFormat} is unsupported."),
        };
        if (width <= 0 || height <= 0 || width > 4096 || height > 4096 ||
            pitch < (long)width * bytesPerPixel || pixels.Length < (long)pitch * height)
            throw new ArgumentException("Invalid duty portrait pixel dimensions or row pitch.");
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int offset = y * pitch + x * bytesPerPixel;
            switch (dxgiFormat)
            {
                case 24: pixels[offset + 3] |= 0xC0; break;
                case 10: BinaryPrimitives.WriteUInt16LittleEndian(pixels.Slice(offset + 6, 2), 0x3C00); break;
                case 11: BinaryPrimitives.WriteUInt16LittleEndian(pixels.Slice(offset + 6, 2), ushort.MaxValue); break;
                case 2: BinaryPrimitives.WriteSingleLittleEndian(pixels.Slice(offset + 12, 4), 1); break;
                default: pixels[offset + 3] = 255; break;
            }
        }
    }
}
