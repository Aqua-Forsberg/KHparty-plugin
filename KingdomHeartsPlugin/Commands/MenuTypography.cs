using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text.Json;
using Dalamud.Bindings.ImGui;

namespace KingdomHeartsPlugin.Commands;

internal sealed partial class MenuRenderer
{
    private sealed record Glyph(int Code, int X, int Y, int Width, int Height, int Advance, int OffsetY);
    private readonly Dictionary<int, Glyph> glyphs = new();
    private Image fontImage;

    private void ReadFont()
    {
        glyphs.Clear();
        var path = Path.Combine(art, "Glyphs", "Font.json");
        if (!File.Exists(path)) return;
        try
        {
            foreach (var glyph in JsonSerializer.Deserialize<Glyph[]>(File.ReadAllText(path)) ?? Array.Empty<Glyph>())
                if (glyph.Advance > 0) glyphs[glyph.Code] = glyph;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            glyphs.Clear();
        }
    }

    private bool CanSet(string text)
    {
        if (fontImage.Width == 0) return false;
        foreach (var c in text) if (!glyphs.ContainsKey(c)) return false;
        return true;
    }

    // Work in the same design units as the art. The original bitmap's capital height
    // is 28 pixels. The fallback handles scripts outside the KH2 US font.
    private float WordWidth(string text, float cap, bool bitmap)
    {
        if (!bitmap) return ImGui.CalcTextSize(text).X * (1.3f * cap / ImGui.GetFontSize());
        float width = 0;
        foreach (var c in text) width += glyphs[c].Advance;
        return width * (cap / 28);
    }

    private void Label(string text, float centerX, float centerY, float maxWidth,
        float cap, uint color, bool wrap = true, bool leftAlign = false)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        bool bitmap = CanSet(text);
        // Long menu labels can occupy two balanced lines. Scale down modestly before
        // wrapping for unbroken words and use a real ellipsis only as a last resort.
        if (wrap && WordWidth(text, cap, bitmap) > maxWidth * 1.32f)
        {
            int best = -1;
            float bestWidth = float.MaxValue;
            for (int i = 1; i < text.Length - 1; i++)
            {
                if (text[i] != ' ' && text[i] != '-') continue;
                float width = Math.Max(WordWidth(text[..i], cap, bitmap), WordWidth(text[(i + 1)..], cap, bitmap));
                if (width < bestWidth) { bestWidth = width; best = i; }
            }
            if (best > 0)
            {
                float lineCap = Math.Min(16, cap * .78f);
                Label(text[..(best + (text[best] == '-' ? 1 : 0))], centerX, centerY - lineCap * .69f, maxWidth, lineCap, color, false, leftAlign);
                Label(text[(best + 1)..], centerX, centerY + lineCap * .69f, maxWidth, lineCap, color, false, leftAlign);
                return;
            }
        }
        float widthAtCap = WordWidth(text, cap, bitmap);
        if (widthAtCap <= 0) return;
        float shrink = Math.Clamp(maxWidth / widthAtCap, .80f, 1);
        cap *= shrink;
        var widthNow = widthAtCap * shrink;
        if (widthNow > maxWidth * (bitmap ? 1.33f : 1f))
        {
            int stop = text.Length;
            float dots = WordWidth("...", cap, bitmap);
            while (stop > 0 && WordWidth(text[..stop], cap, bitmap) + dots > maxWidth * (bitmap ? 1.33f : 1f))
                stop--;
            if (stop > 0 && char.IsHighSurrogate(text[stop - 1])) stop--;
            text = text[..stop] + "...";
            widthNow = WordWidth(text, cap, bitmap);
        }
        float stretch = Math.Min(1, maxWidth / widthNow);
        float left = centerX - (leftAlign ? maxWidth : widthNow * stretch) / 2;
        float top = centerY - cap / 2;
        if (!bitmap)
        {
            var p = Pos(left, top - cap * .18f);
            var font = ImGui.GetFont();
            var size = cap * 1.3f * scale;
            draw.AddText(font, size, p + new Vector2(scale, 2 * scale), Tint(0xFF000000), text);
            draw.AddText(font, size, p, color, text);
            return;
        }

        // Draw the entire outline before the fill so glyphs never shadow their neighbours.
        float unit = cap / 28;
        float stroke = Math.Clamp(cap / 14, .9f, 1.65f);
        for (int pass = 0; pass < 6; pass++)
        {
            var offset = pass switch
            {
                0 => new Vector2(stroke * .5f, stroke * 1.85f),
                1 => new Vector2(-stroke, 0), 2 => new Vector2(stroke, 0),
                3 => new Vector2(0, -stroke), 4 => new Vector2(0, stroke),
                _ => Vector2.Zero
            };
            var ink = pass == 5 ? color : Tint(0xED000000);
            float x = left;
            foreach (var c in text)
            {
                var g = glyphs[c];
                if (c != ' ')
                {
                    var p = Pos(x + offset.X, top + g.OffsetY * unit + offset.Y);
                    var size = new Vector2(g.Width * stretch, g.Height) * unit * scale;
                    var uv0 = new Vector2(g.X, g.Y) / fontImage.Size;
                    var uv1 = new Vector2(g.X + g.Width, g.Y + g.Height) / fontImage.Size;
                    draw.AddImage(fontImage.Id, p, p + size, uv0, uv1, ink);
                }
                x += g.Advance * unit * stretch;
            }
        }
    }
}
