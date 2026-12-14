using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text.Json;

namespace KingdomHeartsPlugin.Commands;

internal sealed partial class MenuRenderer
{
    // Sequence 6, shared across palettes. These are local sprite rectangles,
    // transform keys and atlas coordinates, not pre-rendered animation frames.
    private sealed record FooterPart(float Left, float Top, float Right, float Bottom,
        float U, float V, float S, float T);
    private sealed record FooterPose(float X, float Y, float ScaleX, float ScaleY, float Radians, uint Color);
    private sealed record FooterTrack(int Start, int End, FooterPose From, FooterPose To, FooterPart[] Parts);
    private sealed record FooterLoop(int Last, int Loop, FooterTrack[] Tracks);
    private Dictionary<string, FooterLoop>? footers;

    private Dictionary<string, FooterLoop> ReadFooters()
    {
        var path = Path.Combine(art, "Motion", "Footer.json");
        if (!File.Exists(path)) return new();
        try
        {
            var data = JsonSerializer.Deserialize<Dictionary<string, FooterLoop>>(File.ReadAllBytes(path));
            if (data == null) return new();
            foreach (var loop in data.Values)
            {
                if (loop?.Tracks is not { Length: > 0 } || loop.Loop < 0 || loop.Loop > loop.Last)
                    return new();
                foreach (var track in loop.Tracks)
                {
                    if (track?.Parts is not { Length: > 0 } || track.From == null || track.To == null ||
                        track.Start < 0 || track.End < track.Start || track.End > loop.Last ||
                        Array.Exists(track.Parts, part => part == null)) return new();
                }
            }
            return data;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    private bool AnimatedFooter(float age, string variant)
    {
        footers ??= ReadFooters();
        if (!footers.TryGetValue(theme, out var loop)) return false;
        var sheet = Load("Motion/Footer");
        if (sheet.Width == 0) return false;

        // Keep sub-frame precision for smooth rotation. Source ranges include
        // their final frame, with adjacent tracks often beginning at end + 1.
        float frame = Math.Max(0, age) * 30;
        if (frame >= loop.Last + 1f)
            frame = loop.Loop + (frame - loop.Loop) % (loop.Last + 1f - loop.Loop);
        foreach (var track in loop.Tracks)
        {
            if (frame < track.Start || frame >= track.End + 1f) continue;
            float t = Math.Min(1, (frame - track.Start) / Math.Max(1, track.End - track.Start));
            var a = track.From;
            var b = track.To;
            float Lerp(float start, float end) => start + (end - start) * t;
            // Source color channels range from 0 to 128 for normal intensity.
            uint Channel(int shift) => (uint)Math.Clamp(MathF.Round(
                Lerp((a.Color >> shift) & 255, (b.Color >> shift) & 255) * (255f / 128)), 0, 255);
            uint color = Tint(Channel(0) | Channel(8) << 8 | Channel(16) << 16 | Channel(24) << 24);
            if ((color >> 24) == 0) continue;
            // The three rising bubble tracks are the only moving parts of
            // Atlantica's footer. Keep their source fade and the static shell and kelp.
            if (theme == "lm0" && b.Y < a.Y)
                color = (color & 0xFF000000) | (WaterColor(variant) & 0x00FFFFFF);
            var offset = Pos(Lerp(a.X, b.X), Lerp(a.Y, b.Y));
            var (sin, cos) = MathF.SinCos(Lerp(a.Radians, b.Radians));
            var right = new Vector2(cos, sin) * (scale * Lerp(a.ScaleX, b.ScaleX));
            var down = new Vector2(-sin, cos) * (scale * Lerp(a.ScaleY, b.ScaleY));
            Vector2 Point(float x, float y) => offset + x * right + y * down;
            foreach (var p in track.Parts)
            {
                var min = new Vector2(p.U, p.V) / sheet.Size;
                var max = new Vector2(p.S, p.T) / sheet.Size;
                draw.AddImageQuad(sheet.Id, Point(p.Left, p.Top), Point(p.Right, p.Top),
                    Point(p.Right, p.Bottom), Point(p.Left, p.Bottom),
                    min, new Vector2(max.X, min.Y), max, new Vector2(min.X, max.Y), color);
            }
        }
        return true;
    }
}
