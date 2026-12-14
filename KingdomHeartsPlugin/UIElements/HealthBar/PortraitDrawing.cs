using System.Numerics;
using Dalamud.Bindings.ImGui;
using KingdomHeartsPlugin.Configuration;

namespace KingdomHeartsPlugin.UIElements.HealthBar;

internal static class PortraitDrawing
{
    // The HUD calls both passes around its ring drawing. Only loaded custom
    // images receive framing; automatic duty captures always use the lower pass.
    public static void DrawInFrame(ImDrawListPtr draw, ImTextureID texture, int width, int height,
        Vector2 position, float diameter, PartyPortrait? framing, bool aboveRing,
        Vector2 viewportPosition, Vector2 viewportSize)
    {
        if ((framing?.DrawOverRing == true) != aboveRing) return;
        if (aboveRing) draw.PushClipRect(viewportPosition, viewportPosition + viewportSize, false);
        Draw(draw, texture, width, height, position, diameter, framing);
        if (aboveRing) draw.PopClipRect();
    }

    public static void Draw(ImDrawListPtr draw, ImTextureID texture, int width, int height,
        Vector2 position, float diameter, PartyPortrait? framing)
    {
        if (width <= 0 || height <= 0) return;
        if (framing?.DrawOverRing != true && PortraitGeometry.Zoom(framing) == 1 && PortraitGeometry.Offset(framing) == Vector2.Zero)
        {
            var uv = Vector2.One;
            if (width > height) uv.X = (float)height / width;
            else uv.Y = (float)width / height;
            draw.AddImageRounded(texture, position, position + new Vector2(diameter),
                (Vector2.One - uv) / 2, (Vector2.One + uv) / 2, uint.MaxValue, diameter / 2);
            return;
        }
        var vertices = PortraitGeometry.Create(width, height, diameter, framing);
        if (framing?.DrawOverRing == true && vertices.Count == 4)
        {
            draw.AddImageQuad(texture, position + vertices[0].Position, position + vertices[1].Position,
                position + vertices[2].Position, position + vertices[3].Position,
                vertices[0].Uv, vertices[1].Uv, vertices[2].Uv, vertices[3].Uv, uint.MaxValue);
            return;
        }
        for (int i = 1; i + 1 < vertices.Count; i++)
        {
            var a = vertices[0]; var b = vertices[i]; var c = vertices[i + 1];
            draw.AddImageQuad(texture, position + a.Position, position + b.Position, position + c.Position, position + c.Position,
                a.Uv, b.Uv, c.Uv, c.Uv, uint.MaxValue);
        }
    }
}
