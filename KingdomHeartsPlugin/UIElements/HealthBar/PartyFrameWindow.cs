using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using KingdomHeartsPlugin.Configuration;

namespace KingdomHeartsPlugin.UIElements.HealthBar;

// All visible parts of a live slot share one occupant and one selection action.
internal readonly record struct PartyClickTarget(string Key, Action? Select)
{
    public bool Enabled => Select != null;

    public void Button(Vector2 position, Vector2 size)
    {
        ImGui.SetCursorScreenPos(position);
        // A release after a party reorder cannot select the new occupant.
        ImGui.PushID(Key);
        bool clicked = ImGui.InvisibleButton("Target member", size);
        if (ImGui.IsItemHovered()) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        ImGui.PopID();
        if (clicked) Select?.Invoke();
    }
}

internal sealed class PartyFrameWindow
{
    private Vector2 grabOffset;
    private bool dirty;

    public void SaveIfReleased(Action save)
    {
        if (!dirty || ImGui.IsMouseDown(ImGuiMouseButton.Left)) return;
        dirty = false;
        save();
    }

    public void Draw(PartyLayout c, int slot, bool preview, Vector2 viewportPosition, Vector2 viewportSize,
        Action<ImDrawListPtr, Vector2> drawMember, bool allowDragging = true,
        PartyClickTarget target = default, string? label = null, PartyPortraitHit? portrait = null)
    {
        bool editable = allowDragging && (preview || !c.PartyLocked);
        var size = PartyFrameLayout.Size(c);
        var position = PartyFrameLayout.GetPosition(c, slot, viewportSize);
        // ImGui picks the hovered window before it tests the button. In a
        // tight formation a neighbour's transparent label margin can cover
        // the centre of a ring. Only the targeting window needs a smaller box.
        bool targeting = !preview && c.PartyLocked && target.Enabled;
        var ringPosition = viewportPosition + position + PartyFrameLayout.RingOffset(c);
        var ringSize = new Vector2(256 * PartyFrameLayout.Scale(c));
        Vector2 labelPosition = default, labelSize = default;
        var targetMin = ringPosition;
        var targetMax = ringPosition + ringSize;
        if (targeting && portrait is { } image)
        {
            var imageMin = ringPosition + image.Offset;
            targetMin = Vector2.Max(viewportPosition, Vector2.Min(targetMin, imageMin));
            targetMax = Vector2.Min(viewportPosition + viewportSize, Vector2.Max(targetMax, imageMin + image.Size));
        }
        var mouse = ImGui.GetMousePos() - ringPosition;
        bool hit = targeting && (Vector2.DistanceSquared(mouse, ringSize / 2) <= ringSize.X * ringSize.X / 4 ||
            portrait?.Contains(mouse) == true);
        ImGui.SetNextWindowPos(targeting ? targetMin : viewportPosition + position, ImGuiCond.Always);
        ImGui.SetNextWindowSize(targeting ? targetMax - targetMin : size);
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground |
                    ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoNav |
                    ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoMove |
                    ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoBringToFrontOnFocus;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        var ringFlags = !editable && !hit ? flags | ImGuiWindowFlags.NoMouseInputs : flags;
        if (ImGui.Begin($"KH Party Edition Slot {slot + 1}", ringFlags))
        {
            if (editable)
            {
                // Explicit mouse capture avoids fighting ImGui's built-in window movement.
                ImGui.SetCursorScreenPos(viewportPosition + position);
                ImGui.InvisibleButton("Move slot", size);
                if (ImGui.IsItemActivated()) grabOffset = ImGui.GetMousePos() - viewportPosition - position;
                if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0))
                {
                    PartyFrameLayout.SetPosition(c, slot, ImGui.GetMousePos() - viewportPosition - grabOffset, viewportSize);
                    position = PartyFrameLayout.GetPosition(c, slot, viewportSize);
                    ImGui.SetWindowPos(viewportPosition + position, ImGuiCond.Always);
                    dirty = true;
                }
                if (ImGui.IsItemHovered() || ImGui.IsItemActive()) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
            }
            else if (hit) target.Button(targetMin, targetMax - targetMin);
            else ImGui.Dummy(size);
            var draw = ImGui.GetWindowDrawList();
            // SetWindowPos does not refresh the draw-list clip established by Begin.
            // Use the moved bounds immediately so fast drags cannot clip the frame away.
            draw.PushClipRect(viewportPosition + position, viewportPosition + position + size, false);
            if (editable)
                draw.AddRect(viewportPosition + position + Vector2.One,
                    viewportPosition + position + size - Vector2.One, 0xA633CCFF, 5);
            ringPosition = viewportPosition + position + PartyFrameLayout.RingOffset(c);
            drawMember(draw, ringPosition);
            if (!string.IsNullOrEmpty(label))
            {
                var font = ImGui.GetFont();
                float height = Math.Clamp(22 * PartyFrameLayout.Scale(c), 13, 18);
                labelSize = ImGui.CalcTextSize(label) * (height / ImGui.GetFontSize());
                labelPosition = ringPosition + new Vector2((ringSize.X - labelSize.X) / 2, -22);
                draw.AddText(font, height, labelPosition + Vector2.One, 0xFF000000, label);
                draw.AddText(font, height, labelPosition, uint.MaxValue, label);
            }
            draw.PopClipRect();
        }
        ImGui.End();
        // Only the visible name is clickable. Do not expand the ring window
        // into the gaps between neighbouring bars.
        if (targeting && labelSize.X > 0)
        {
            labelPosition.X = Math.Max(labelPosition.X, viewportPosition.X + position.X);
            labelSize.X = Math.Min(labelSize.X, size.X);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
            ImGui.SetNextWindowPos(labelPosition, ImGuiCond.Always);
            ImGui.SetNextWindowSize(labelSize, ImGuiCond.Always);
            if (ImGui.Begin($"KH Party Edition Slot {slot + 1} name", flags))
                target.Button(labelPosition, labelSize);
            ImGui.End();
            ImGui.PopStyleVar();
        }
        ImGui.PopStyleVar();
    }
}
