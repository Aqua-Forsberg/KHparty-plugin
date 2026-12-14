using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using KingdomHeartsPlugin.Configuration;

namespace KingdomHeartsPlugin.UIElements.HealthBar;

internal sealed class PartyValueWindow
{
    private Vector2 grabOffset;
    private bool dirty;

    public void SaveIfReleased(Action save)
    {
        if (!dirty || ImGui.IsMouseDown(ImGuiMouseButton.Left)) return;
        dirty = false;
        save();
    }

    public Vector2 Draw(PartyLayout c, int slot, bool mp, string text, Vector2 ringCenter, bool editable,
        Vector2 viewportPosition, Vector2 viewportSize, PartyClickTarget target = default)
    {
        float fontSize = PartyValueLayout.FontSize(c, mp);
        var measured = ImGui.CalcTextSize(text) * (fontSize / ImGui.GetFontSize());
        var size = measured + new Vector2(8);
        var center = PartyValueLayout.ClampCenter(ringCenter + PartyValueLayout.Offset(c, slot, mp), size, viewportPosition, viewportSize);
        ImGui.SetNextWindowPos(center - size / 2, ImGuiCond.Always);
        ImGui.SetNextWindowSize(size);
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground |
            ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoFocusOnAppearing |
            ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoBringToFrontOnFocus;
        if (!editable && !target.Enabled) flags |= ImGuiWindowFlags.NoMouseInputs;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        if (ImGui.Begin($"KH Party Edition Slot {slot + 1} {(mp ? "MP" : "HP")} value", flags))
        {
            if (editable)
            {
                ImGui.SetCursorScreenPos(center - size / 2);
                ImGui.InvisibleButton("Move value", size);
                if (ImGui.IsItemActivated()) grabOffset = ImGui.GetMousePos() - center;
                if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0))
                {
                    center = PartyValueLayout.ClampCenter(ImGui.GetMousePos() - grabOffset, size, viewportPosition, viewportSize);
                    PartyValueLayout.SetOffset(c, slot, mp, center - ringCenter);
                    center = PartyValueLayout.ClampCenter(ringCenter + PartyValueLayout.Offset(c, slot, mp), size, viewportPosition, viewportSize);
                    ImGui.SetWindowPos(center - size / 2, ImGuiCond.Always);
                    dirty = true;
                }
                if (ImGui.IsItemHovered() || ImGui.IsItemActive()) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
            }
            else if (target.Enabled) target.Button(center - size / 2, size);
            else ImGui.Dummy(size);
            // Draw values in the foreground so
            // ring/portrait windows cannot cover them after focus or ordering changes.
            var draw = ImGui.GetForegroundDrawList();
            draw.PushClipRect(center - size / 2, center + size / 2, false);
            if (editable) draw.AddRect(center - size / 2 + Vector2.One, center + size / 2 - Vector2.One,
                mp ? 0xFFEEB866 : 0xFF66DD99, 3);
            var p = center - measured / 2;
            float stroke = Math.Clamp(fontSize / 12, 1, 3);
            var font = ImGui.GetFont();
            for (int x = -1; x <= 1; x++)
            for (int y = -1; y <= 1; y++)
                if (x != 0 || y != 0) draw.AddText(font, fontSize, p + new Vector2(x, y) * stroke, 0xFF000000, text);
            draw.AddText(font, fontSize, p, uint.MaxValue, text);
            draw.PopClipRect();
        }
        ImGui.End();
        ImGui.PopStyleVar(2);
        return center;
    }
}
