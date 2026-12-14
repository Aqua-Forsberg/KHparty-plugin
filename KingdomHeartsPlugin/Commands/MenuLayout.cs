using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text.Json;
using KingdomHeartsPlugin.Configuration;

namespace KingdomHeartsPlugin.Commands;

internal sealed partial class MenuRenderer
{
    // All distances refer to the centre of Attack, before applying the HUD scale.
    // The full texture includes transparent padding on all four sides.
    private const float ReactionWidthScale = 1.15f;
    private const float ReactionHeightScale = 1.05f;
    // In all 31 menu archives sequence 7 places row centres at 0, 22,
    // 44 and 66. The exported canvases are at 2x. The title settles at
    // -44 in those units, six below the standalone header's -50.
    private const float RowPitch = 44;
    private const float HeaderOffset = 6;
    private const float BannerOffset = 60;
    private const float SelectedAdvance = 18;
    private const float CursorBob = 3;
    private readonly record struct Layout(float Left, float Bottom, float ModeOffset,
        float ReactionTop, float ReactionX, float ReactionRight, float NarrowEnd, float WideEnd,
        float CursorX = -120, float CursorY = 0)
    {
        public static float StripHeight(int rows) => BannerOffset - HeaderOffset + Math.Max(0, rows - 4) * RowPitch;
        public float RaisedMode => Math.Max(ModeOffset + 12, ReactionTop + 29);

        // Reserve headroom *above* the menu for the tallest list, strip and mode.
        // Screen fitting and the drag handle stay stable while commands change.
        public float Headroom => StripHeight(6) + RaisedMode + 26;
        public float Right => Math.Max(ReactionRight, WideEnd + 84 + 50);
    }

    private static readonly Layout DefaultLayout = new(140, 176, 44, 30, 40, 290, 110, 150);
    private readonly Dictionary<string, Layout> layouts = new(StringComparer.Ordinal);
    private Layout layout;
    private void ReadLayouts()
    {
        var path = Path.Combine(art, "art-manifest.json");
        if (!File.Exists(path)) return;
        try
        {
            using var manifest = JsonDocument.Parse(File.ReadAllBytes(path));
            foreach (var design in manifest.RootElement.EnumerateObject())
            {
                var parts = design.Value.GetProperty("components");
                float Ink(string part, int edge) => parts.GetProperty(part).GetProperty("ink")[edge].GetSingle();
                float left = 240 - Ink("Preview", 0);
                // The idle moon in Halloween Town swings past the static preview.
                if (design.Name == "nm0") left = Math.Max(left, 151);
                // Reconstruct the cropped cursor's centre relative to the selected
                // plate. Wide ornaments overlap its trim by design.
                var cursor = parts.GetProperty("Cursor");
                var selected = parts.GetProperty("Selected");
                float CursorOffset(int axis) =>
                    selected.GetProperty("anchor")[axis].GetSingle() - selected.GetProperty("size")[axis].GetSingle() / 2
                    + cursor.GetProperty("cropBounds")[axis].GetSingle() - cursor.GetProperty("anchor")[axis].GetSingle()
                    + cursor.GetProperty("size")[axis].GetSingle() / 2;
                float cursorX = CursorOffset(0), cursorY = CursorOffset(1);
                float cursorLeft = SelectedAdvance + cursorX - cursor.GetProperty("size")[0].GetSingle() / 2;
                left = Math.Max(left, Math.Max(142, CursorBob - cursorLeft));
                // Preview.png was assembled at a different pitch. Measure the
                // bottom from the actual footer, last row and page indicator.
                float bottom = 3 * RowPitch + cursorY + cursor.GetProperty("size")[1].GetSingle() / 2;
                if (parts.GetProperty("Footer").GetProperty("ink").ValueKind == JsonValueKind.Array)
                    bottom = Math.Max(bottom, Ink("Footer", 3) - 280);
                foreach (string palette in new[] { "", "Battle", "Power" })
                foreach (string row in new[] { "Row", "Selected", "SubRow", "SubSelected" })
                    bottom = Math.Max(bottom, 3 * RowPitch + Ink(palette + row, 3) - 64);
                // Allow the moving teeth and ornaments to clear the edges.
                if (design.Name == "hb0") { left = Math.Max(left, 143); bottom = Math.Max(bottom, 187); }
                if (design.Name == "lm0") bottom = Math.Max(bottom, 186);
                if (design.Name == "tr0") left = Math.Max(left, 140);
                // Place Triangle 72 units from the left edge, except where a
                // wider flourish needs extra room. Scale the art around it.
                float rx = Math.Max(72 + 95 * ReactionWidthScale,
                    (240 - Ink("Reaction", 0)) * ReactionWidthScale) - left;
                float modeOffset = Math.Min(108, 280 - Ink("Header", 1)) + 26 - BannerOffset;
                layouts[design.Name] = new(left, bottom, modeOffset,
                    (90 - Ink("Reaction", 1)) * ReactionHeightScale, rx,
                    rx + (Ink("Reaction", 2) - 240) * ReactionWidthScale,
                    Ink("Selected", 2) - 160, Ink("SubSelected", 2) - 220,
                    cursorX, cursorY);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
            InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException or FormatException)
        {
            // Unavailable/partial art packs can still use the geometric menu.
            layouts.Clear();
        }
    }

    private void MigratePosition(CommandSettings settings, Vector2 viewport)
    {
        if (settings.CornerOffsets) return;
        // Recreate the 1.1.0.0 drag bounds so edge-aligned layouts stay snapped
        // and custom positions retain their screen offsets.
        float oldScale = Math.Min(.81f * Math.Clamp(settings.Scale, .45f, 3),
            Math.Min(viewport.X / 438, viewport.Y / 500));
        float oldBottom = viewport.Y - 500 * oldScale;
        bool atLeft = settings.X <= .5f || settings.Y < 0 && settings.X == 32;
        bool atBottom = settings.Y < 0 || settings.Y >= oldBottom - .5f;
        settings.X = atLeft ? 0 : Math.Max(0, settings.X + 176 * oldScale - layout.Left * scale);
        settings.Y = atBottom ? 0 : Math.Max(0, viewport.Y - settings.Y - 252 * oldScale - layout.Bottom * scale);
        settings.CornerOffsets = true;
    }
}
