using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using KingdomHeartsPlugin.Configuration;

namespace KingdomHeartsPlugin.UIElements.HealthBar;

internal sealed class PartyStatusWindow
{
    private Vector2 grabOffset;
    private bool dirty;
    public void SaveIfReleased(Action save)
    {
        if (!dirty || ImGui.IsMouseDown(ImGuiMouseButton.Left)) return;
        dirty = false; save();
    }

    public Vector2 Draw(PartyLayout layout, int slot, bool debuffs, IReadOnlyList<PartyStatusInfo> statuses,
        bool available, Vector2 ringCenter, bool editing, Vector2 viewportPosition, Vector2 viewportSize,
        Action<ImDrawListPtr, uint, Vector2, float> drawIcon)
    {
        PartyStatusLayout.Normalize(layout);
        var options = PartyStatusLayout.Options(layout, slot, debuffs);
        var size = PartyStatusLayout.Size(options, statuses.Count);
        if (statuses.Count == 0) size = new(Math.Max(size.X, available ? 80 : 150), 24);
        var position = viewportPosition + PartyFrameLayout.Clamp(ringCenter + PartyStatusLayout.Offset(layout, slot, debuffs) - viewportPosition, size, viewportSize);
        if (!options.Enabled || (available && statuses.Count == 0 && !editing)) return position;
        ImGui.SetNextWindowPos(position, ImGuiCond.Always); ImGui.SetNextWindowSize(size);
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoBringToFrontOnFocus;
        if (!editing && !options.Tooltips) flags |= ImGuiWindowFlags.NoMouseInputs;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        if (ImGui.Begin($"KH Party Edition Slot {slot + 1} {(debuffs ? "debuffs" : "buffs")}", flags))
        {
            if (editing)
            {
                ImGui.SetCursorScreenPos(position);
                ImGui.InvisibleButton("Move statuses", size);
                if (ImGui.IsItemActivated()) grabOffset = ImGui.GetMousePos() - position;
                if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0))
                {
                    position = viewportPosition + PartyFrameLayout.Clamp(ImGui.GetMousePos() - grabOffset - viewportPosition, size, viewportSize);
                    PartyStatusLayout.SetOffset(layout, slot, debuffs, position - ringCenter);
                    ImGui.SetWindowPos(position, ImGuiCond.Always); dirty = true;
                }
                if (ImGui.IsItemHovered() || ImGui.IsItemActive()) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
            }
            else ImGui.Dummy(size);
            var draw = ImGui.GetForegroundDrawList();
            draw.PushClipRect(position, position + size, false);
            uint color = debuffs ? 0xFF7777FF : 0xFF88DD88;
            if (editing) draw.AddRect(position + Vector2.One, position + size - Vector2.One, color, 2);
            Label(draw, position + new Vector2(2, 1), (debuffs ? "Debuffs" : "Buffs") + (available ? "" : " unavailable"), color, 13);
            int count = Math.Min(statuses.Count, options.MaximumIcons);
            for (int i = 0; i < count; i++)
            {
                var status = statuses[i];
                var p = position + new Vector2(2, 19) + PartyStatusLayout.Cell(options, i);
                drawIcon(draw, status.Icon, p + new Vector2(options.IconSize / 2), options.IconSize);
                draw.AddRect(p, p + new Vector2(options.IconSize), color);
                if (status.Dispellable && debuffs) draw.AddLine(p + new Vector2(2, 2), p + new Vector2(options.IconSize - 2, 2), uint.MaxValue, 2);
                if (status.Stacks > 1) Label(draw, p + new Vector2(options.IconSize - 11, 0), status.Stacks.ToString(), uint.MaxValue, 13);
                if (options.ShowTimers) Label(draw, p + new Vector2(0, options.IconSize), PartyStatusModel.Duration(status.Remaining), uint.MaxValue, 13);
                if (!editing && options.Tooltips && ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(p, p + new Vector2(options.IconSize)))
                {
                    ImGui.BeginTooltip();
                    ImGui.TextUnformatted(status.Name);
                    ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 320);
                    ImGui.TextUnformatted(status.Description);
                    ImGui.PopTextWrapPos();
                    if (status.Dispellable && debuffs) ImGui.TextUnformatted("Can be dispelled");
                    if (status.Stacks > 1) ImGui.TextUnformatted($"Stacks: {status.Stacks}");
                    if (status.Remaining > 0) ImGui.TextUnformatted($"Remaining: {status.Remaining:F1}s");
                    ImGui.EndTooltip();
                }
            }
            if (statuses.Count > count)
                Label(draw, position + new Vector2(2, 19) + PartyStatusLayout.Cell(options, count), $"+{statuses.Count - count}", uint.MaxValue, 16);
            draw.PopClipRect();
        }
        ImGui.End(); ImGui.PopStyleVar(2);
        return position;
    }

    private static void Label(ImDrawListPtr draw, Vector2 p, string text, uint color, float size)
    {
        var font = ImGui.GetFont();
        for (int x = -1; x <= 1; x++)
        for (int y = -1; y <= 1; y++)
            if (x != 0 || y != 0) draw.AddText(font, size, p + new Vector2(x, y), 0xFF000000, text);
        draw.AddText(font, size, p, color, text);
    }
}
