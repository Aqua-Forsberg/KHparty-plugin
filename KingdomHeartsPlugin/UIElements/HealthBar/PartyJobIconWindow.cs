using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using KingdomHeartsPlugin.Configuration;

namespace KingdomHeartsPlugin.UIElements.HealthBar;

internal sealed class PartyJobIconWindow
{
    private Vector2 grabOffset;
    private bool dirty;

    public void SaveIfReleased(Action save)
    {
        if (!dirty || ImGui.IsMouseDown(ImGuiMouseButton.Left)) return;
        dirty = false;
        save();
    }

    public Vector2 Draw(PartyLayout c, int slot, uint job, Vector2 ringCenter, bool editable,
        Vector2 viewportPosition, Vector2 viewportSize, Action<ImDrawListPtr, uint, Vector2, float> drawJob,
        PartyClickTarget target = default)
    {
        var size = new Vector2(PartyJobIconLayout.Size(c, slot));
        var center = PartyValueLayout.ClampCenter(ringCenter + PartyJobIconLayout.Offset(c, slot), size, viewportPosition, viewportSize);
        ImGui.SetNextWindowPos(center - size / 2, ImGuiCond.Always);
        ImGui.SetNextWindowSize(size);
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground |
            ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoFocusOnAppearing |
            ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoBringToFrontOnFocus;
        if (!editable && !target.Enabled) flags |= ImGuiWindowFlags.NoMouseInputs;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        if (ImGui.Begin($"KH Party Edition Slot {slot + 1} job icon", flags))
        {
            if (editable)
            {
                ImGui.SetCursorScreenPos(center - size / 2);
                ImGui.InvisibleButton("Move job icon", size);
                if (ImGui.IsItemActivated()) grabOffset = ImGui.GetMousePos() - center;
                if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0))
                {
                    center = PartyValueLayout.ClampCenter(ImGui.GetMousePos() - grabOffset, size, viewportPosition, viewportSize);
                    PartyJobIconLayout.SetOffset(c, slot, center - ringCenter);
                    center = PartyValueLayout.ClampCenter(ringCenter + PartyJobIconLayout.Offset(c, slot), size, viewportPosition, viewportSize);
                    ImGui.SetWindowPos(center - size / 2, ImGuiCond.Always);
                    dirty = true;
                }
                if (ImGui.IsItemHovered())
                {
                    var wheel = ImGui.GetIO().MouseWheel;
                    if (wheel != 0)
                    {
                        PartyJobIconLayout.SetSize(c, slot, size.X + wheel * 4);
                        size = new(PartyJobIconLayout.Size(c, slot));
                        center = PartyValueLayout.ClampCenter(ringCenter + PartyJobIconLayout.Offset(c, slot), size, viewportPosition, viewportSize);
                        ImGui.SetWindowPos(center - size / 2, ImGuiCond.Always);
                        ImGui.SetWindowSize(size, ImGuiCond.Always);
                        dirty = true;
                    }
                    ImGui.SetTooltip("Drag to move; mouse wheel to resize. Position and size belong to this slot.");
                }
                if (ImGui.IsItemHovered() || ImGui.IsItemActive()) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
            }
            else if (target.Enabled) target.Button(center - size / 2, size);
            else ImGui.Dummy(size);
            // Independent window for input, foreground artwork above portraits and rings.
            // The caller draws HP/MP values afterwards so they remain above the icon too.
            var draw = ImGui.GetForegroundDrawList();
            draw.PushClipRect(center - size / 2, center + size / 2, false);
            drawJob(draw, job, center, size.X);
            if (editable) draw.AddRect(center - size / 2 + Vector2.One, center + size / 2 - Vector2.One, 0xFF45DCFF, 3);
            draw.PopClipRect();
        }
        ImGui.End();
        ImGui.PopStyleVar(2);
        return center;
    }
}
