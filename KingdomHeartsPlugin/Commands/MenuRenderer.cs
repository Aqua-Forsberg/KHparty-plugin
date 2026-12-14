using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using KingdomHeartsPlugin.Configuration;

namespace KingdomHeartsPlugin.Commands;

/// <summary>Presentation only. The command window never invokes a game action or takes keyboard focus.</summary>
internal sealed partial class MenuRenderer : IDisposable
{
    private readonly string art;
    private readonly Dictionary<string, ISharedImmediateTexture?> textures = new(StringComparer.Ordinal);
    private readonly record struct Image(ImTextureID Id, int Width, int Height)
    {
        public Vector2 Size => new(Width, Height);
    }
    private ImDrawListPtr draw;
    private float scale, opacity, time;
    private Vector2 origin, grabOffset;
    private bool dragged;
    private string theme = "", reaction = "", lastMode = "";
    private float reactionStart, modeChanged, liftStart, liftFrom, liftTarget;
    private float stripY;
    private bool modeLeaving;
    public string Status { get; private set; } = "Waiting for menu artwork";

    public MenuRenderer(string pluginDirectory)
    {
        art = Path.Combine(pluginDirectory, "CommandAssets", "Art");
        ReadFont();
        ReadLayouts();
    }

    public void Dispose()
    {
        // Dalamud retains ownership of ISharedImmediateTexture and its current-frame wraps.
        textures.Clear();
        glyphs.Clear();
        fontImage = default;
    }

    private Image Load(string key)
    {
        try
        {
            if (!textures.TryGetValue(key, out var shared))
            {
                string path = Path.Combine(art, key + ".png");
                textures[key] = shared = File.Exists(path) ? KingdomHeartsPlugin.Tp.GetFromFile(path) : null;
            }
            if (shared != null && shared.TryGetWrap(out var wrap, out _) && wrap.Width > 0 && wrap.Height > 0)
                return new(wrap.Handle, wrap.Width, wrap.Height);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            textures[key] = null;
        }
        return default;
    }

    // Only the three-character world resource code is ever used as a path component.
    private static bool ValidTheme(string name) => name is { Length: 3 } &&
        char.IsAsciiLetter(name[0]) && char.IsAsciiLetter(name[1]) && char.IsAsciiDigit(name[2]);
    // Legacy asset names describe the original three sheets. "Power" is yellow
    // and "Battle" is red. Job power now modifies the current encounter colour.
    private static string Palette(MenuFrame f) => (f.InCombat, f.InDuty, f.Empowered) switch
    {
        (false, _, _) => "",
        (true, false, false) => "Power",
        (true, false, true) => "Orange",
        (true, true, false) => "Battle",
        (true, true, true) => "Purple"
    };

    // Only the layers with colour changes have derivatives. Reuse the exact
    // encounter layer for the rest, and while a powered sheet is loading.
    private Image Piece(string name, string variant = "")
    {
        // Atlantica's water is almost transparent in every source palette.
        // Keep the original pose as a fallback while the coloured row loads.
        if (theme == "lm0" && name is "Row" or "Selected" or "SubRow" or "SubSelected")
        {
            // Idle ripples stay white. Only the wide yellow pose differs.
            string prefix = name switch
            {
                "Row" => "",
                "SubRow" => variant is "Power" or "Orange" ? "Power" : "",
                _ => variant
            };
            var wave = Load("lm0/Waves/" + prefix + name);
            if (wave.Width != 0) return wave;
        }
        if (variant is "Orange" or "Purple")
        {
            var powered = Load(theme + "/" + variant + name);
            if (powered.Width != 0) return powered;
            variant = variant == "Orange" ? "Power" : "Battle";
        }
        if (variant.Length != 0)
        {
            var image = Load(theme + "/" + variant + name);
            if (image.Width != 0) return image;
        }
        return Load(theme + "/" + name);
    }
    private Vector2 Pos(float x, float y) => origin + new Vector2(x, y) * scale;
    private uint Tint(uint abgr, float strength = 1) =>
        (abgr & 0x00FFFFFFu) | ((uint)Math.Clamp((abgr >> 24) * opacity * strength, 0, 255) << 24);

    private bool Blit(Image image, float x, float y, float width, float height, uint color = 0xFFFFFFFF, float alpha = 1)
    {
        if (image.Width == 0) return false;
        draw.AddImage(image.Id, Pos(x - width / 2, y - height / 2), Pos(x + width / 2, y + height / 2),
            Vector2.Zero, Vector2.One, Tint(color, alpha));
        return true;
    }

    private static float Ease(float t) => 1 - MathF.Pow(1 - Math.Clamp(t, 0, 1), 3);

    public bool Draw(MenuFrame frame, CommandSettings settings, bool preview)
    {
        bool save = dragged && !ImGui.IsMouseDown(ImGuiMouseButton.Left);
        if (save) dragged = false;
        var viewport = ImGui.GetMainViewport();
        if (viewport.Size.X < 1 || viewport.Size.Y < 1) return save;

        bool move = preview || !settings.Locked;
        theme = ValidTheme(frame.Theme) ? frame.Theme.ToLowerInvariant() : "zz0";
        layout = layouts.GetValueOrDefault(theme, DefaultLayout);
        var bounds = new Vector2(layout.Left + layout.Right, layout.Headroom + layout.Bottom);
        scale = Math.Min(Math.Clamp(settings.Scale, .45f, 4f) * .81f,
            Math.Min(viewport.Size.X / bounds.X, viewport.Size.Y / bounds.Y));
        MigratePosition(settings, viewport.Size);
        var size = bounds * scale;
        var travel = Vector2.Max(Vector2.Zero, viewport.Size - size);
        var local = Vector2.Clamp(new Vector2(settings.X, travel.Y - settings.Y), Vector2.Zero, travel);
        var position = viewport.Pos + local;
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings |
            ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoFocusOnAppearing |
            ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoScrollWithMouse;
        if (!move) flags |= ImGuiWindowFlags.NoMouseInputs;
        ImGui.SetNextWindowPos(position, ImGuiCond.Always);
        ImGui.SetNextWindowSize(size);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        bool visible = ImGui.Begin("KH Party Edition Commands###KhPartyCommands", flags);
        try
        {
            if (!visible) return save;
            if (move)
            {
                ImGui.SetCursorScreenPos(position);
                ImGui.InvisibleButton("Move command menu", size);
                if (ImGui.IsItemActivated()) grabOffset = ImGui.GetMousePos() - position;
                if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0))
                {
                    local = Vector2.Clamp(ImGui.GetMousePos() - grabOffset - viewport.Pos, Vector2.Zero, travel);
                    settings.X = local.X; settings.Y = travel.Y - local.Y;
                    position = viewport.Pos + local;
                    ImGui.SetWindowPos(position, ImGuiCond.Always);
                    dragged = true;
                }
                if (ImGui.IsItemActive() || ImGui.IsItemHovered()) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
            }
            else ImGui.Dummy(size);
            draw = ImGui.GetWindowDrawList();
            draw.PushClipRect(viewport.Pos, viewport.Pos + viewport.Size, false);
            try
            {
                origin = position + new Vector2(layout.Left, layout.Headroom) * scale;
                time = (float)ImGui.GetTime();
                if (reaction != frame.Reaction) { reaction = frame.Reaction; reactionStart = time; }
                stripY = -Layout.StripHeight(string.IsNullOrEmpty(frame.Submenu) ? 0 : frame.Rows.Length);
                fontImage = Load("Glyphs/Font");
                opacity = Math.Clamp(frame.Opacity, 0, 1);
                if (settings.Animated) opacity *= .56f + .44f * Ease(frame.ThemeAge / .22f);
                Paint(frame, settings);
                Mode(frame.Mode, settings);
                if (move)
                {
                    draw.AddRect(position + Vector2.One, position + size - Vector2.One, 0xAF45CCFF, 5);
                    draw.AddText(position + new Vector2(5, 3), 0xFFFFFFFF, "Drag to move");
                }
            }
            finally { draw.PopClipRect(); }
        }
        finally { ImGui.End(); ImGui.PopStyleVar(2); }
        return save;
    }

    private void Mode(string value, CommandSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            if (lastMode != value || modeLeaving) { lastMode = value; modeChanged = time; modeLeaving = false; }
        }
        else if (lastMode.Length == 0) return;
        else if (!modeLeaving) { modeLeaving = true; modeChanged = time; }

        float progress = settings.Animated ? Ease((time - modeChanged) / .2f) : 1;
        float alpha = modeLeaving ? 1 - progress : progress;
        if (modeLeaving && alpha <= 0) { lastMode = ""; return; }
        opacity *= alpha;
        // Slide out of the reaction lane. The strip takes priority even on
        // the first frame of a proc or a rapid sequence of dance steps.
        float lift = liftFrom + (liftTarget - liftFrom) * Ease((time - liftStart) / .16f);
        float target = reaction.Length == 0 ? layout.ModeOffset : layout.RaisedMode;
        if (target != liftTarget) { liftFrom = lift; liftStart = time; liftTarget = target; }
        if (!settings.Animated || progress == 0) lift = liftFrom = liftTarget;
        float y = stripY - lift;
        float cap = Math.Clamp(17 * settings.TextScale, 14, 19);
        float half = Math.Clamp(WordWidth(lastMode, cap, CanSet(lastMode)) / 2 + 29, 66, 161);
        var anchor = origin;
        origin.X += scale * Math.Max(0, half + 2 - layout.Left);
        bool reveal = reaction.Length != 0 && lift < layout.ReactionTop + 26;
        if (reveal) draw.PushClipRect(Pos(-half - 2, y - 24), Pos(half + 2, Math.Max(y - 24, stripY - layout.ReactionTop - 4)), true);
        try
        {
            draw.AddRectFilled(Pos(-half, y - 22), Pos(half, y + 22), Tint(0xBE130E0B), 18 * scale);
            draw.AddLine(Pos(-half + 20, y - 21), Pos(half - 20, y - 21), Tint(0xBB4AB4FF), scale);
            var icon = Piece("IconDrive");
            if (icon.Width != 0)
            {
                float fit = 24f / Math.Max(icon.Width, icon.Height);
                Blit(icon, -half + 18, y, icon.Width * fit, icon.Height * fit);
            }
            Label(lastMode, 11, y, half * 2 - 46, cap, Tint(0xFF9EDFFF));
        }
        finally
        {
            if (reveal) draw.PopClipRect();
            origin = anchor;
        }
    }

    private void Paint(MenuFrame f, CommandSettings settings)
    {
        bool popup = f.Submenu is "Magic" or "Items" or "Drive" or "Summon" or "Limit";
        string variant = Palette(f);
        float confirm = f.Phase == MenuPhase.Confirmed ?
            1 - Ease(f.PhaseAge / (f.LimitBreak ? .82f : .45f)) : 0;
        float failed = f.Phase is MenuPhase.Unavailable or MenuPhase.Cancelled ? 1 - Ease(f.PhaseAge / .44f) : 0;
        float wobble = settings.Animated ? failed * MathF.Sin(f.PhaseAge * 68) * 9 : 0;

        var anchor = origin;
        float mainAge = settings.Animated ? f.MainPageAge : 1;
        if (!popup) origin.X += scale * wobble;
        var header = Piece("Header", variant);
        bool artwork = header.Width != 0 && Piece("Row", variant).Width != 0;
        Status = artwork
            ? fontImage.Width > 0 && glyphs.Count != 0 ? "KH2 artwork and font loaded" : "KH2 artwork with fallback text"
            : "Waiting for theme layers. Using the built-in menu drawing.";
        if (artwork)
        {
            if (!settings.Animated || !AnimatedFooter(f.ThemeAge, variant))
                Blit(Piece("Footer"), 0, 0, 480, 560);
            // Transparent ripples cannot mask a second COMMANDS title.
            if (!(popup && theme == "lm0" && f.Rows.Length >= 3) &&
                (!settings.Animated || !AnimatedHeader(variant, f.ThemeAge)))
                Blit(header, 0, HeaderOffset, 480, 560);
        }
        else PlainHeader("COMMANDS", 0);
        DrawRows(f, settings, popup ? f.MainRows ?? Array.Empty<MenuRow>() : f.Rows,
            variant, false, !popup, mainAge, confirm, failed);
        origin = anchor;

        if (popup)
        {
            // The submenu grows upward from Drive. The visible left edges align
            // across header and row sprites with different canvas widths.
            float age = settings.Animated ? f.PageAge : 1;
            origin += new Vector2(36 + wobble + 18 * (1 - Ease(age / .16f)), (4 - f.Rows.Length) * RowPitch) * scale;
            var title = Piece(f.Submenu);
            if (title.Width == 0) PlainHeader(f.Submenu, 0);
            else DrawTitle(title, variant, Vector2.Zero, Vector2.One);
            DrawRows(f, settings, f.Rows, variant, true, true, age, confirm, failed);
            origin = anchor;
        }
        if (!string.IsNullOrEmpty(reaction)) Reaction(f, settings, confirm, failed);
    }

    private void DrawRows(MenuFrame f, CommandSettings settings, MenuRow[] rows, string variant,
        bool popup, bool active, float age, float confirm, float failed)
    {
        // Magic uses the short plates. The other categories have room for a
        // quantity or a longer name. The selected plate slides forward.
        bool wide = popup && f.Submenu != "Magic";
        var row = Piece(wide ? "SubRow" : "Row", variant);
        var selected = Piece(wide ? "SubSelected" : "Selected", variant);
        float plateX = wide ? 28 : popup ? -12 : 0;
        float end = wide ? layout.WideEnd : layout.NarrowEnd;
        float width = wide ? 256 : 182;
        float chosenX = plateX + (popup ? 20 : SelectedAdvance);
        if (settings.Animated) chosenX += 6 * (1 - Ease(f.PhaseAge / .09f)) + confirm * 4;
        float markerX = chosenX;
        for (int pass = 0; pass < 2; pass++)
        for (int i = 0; i < rows.Length; i++)
        {
            bool chosen = active && f.Selected == i && !f.ReactionSelected;
            if (chosen != (pass == 1)) continue;
            var entry = rows[i];
            float x = chosen ? chosenX : plateX;
            // Only the three changing rows slide. Keep Attack and the world
            // artwork anchored, including when snapped to the screen edge.
            if (popup || i > 0)
            {
                float travel = popup ? -10 : f.Alternate ? 20 : -10;
                x += (1 - Ease((age - i * .012f) / .14f)) * travel;
            }
            if (chosen) markerX = x;
            float y = i * RowPitch;
            bool available = entry.Assigned && (entry.Available || chosen && f.Phase == MenuPhase.Confirmed);
            uint tint = !active ? 0xFFBDBDBDu : !available ? 0xFF969696u : 0xFFFFFFFFu;
            bool covered = !active && i >= 4 - f.Rows.Length;
            // Transparent foreground water should reveal the shell, not a
            // second set of ripples and fragments of the parent label.
            if (theme == "lm0")
            {
                if (!active && i >= 4 - f.Rows.Length - 2) continue;
                if (!chosen) tint = 0xFFFFFFFF;
            }
            if (!Blit(chosen ? selected : row, x, y, wide ? 440 : 320, 128, tint))
                PlainRow(x, y, width, chosen);
            // Keep the gaps between Atlantica's ripples clear of the rectangular category wash.
            if (chosen && popup && theme != "lm0") Accent(f.Submenu, x, y, wide, end, variant);
            if (chosen) Feedback(f, settings, x, y, width, confirm, failed);
            float cap = Math.Min(30, (popup ? 24 : 27) * settings.TextScale);
            string label = entry.Assigned ? entry.Label : "?";
            uint ink = !active ? 0xFF868686u : !available ? 0xFFAAAAAAu : chosen ? 0xFFB6FCFFu : 0xFFFFFFFFu;
            if (popup) ink = !available ? 0xFF38A5DDu : chosen ? 0xFFFFFFFFu : 0xFFCACACAu;
            if (chosen && failed > .25f) ink = 0xFF9B9FFF;
            if (!popup)
            {
                // Some themes use translucent plates. Mask the portion of a
                // parent label directly behind the new rows to avoid double text.
                if (covered) draw.PushClipRect(Pos(-110, y - RowPitch / 2), Pos(-64, y + RowPitch / 2), true);
                try { Label(label, x, y - 1, 150, cap, Tint(ink)); }
                finally { if (covered) draw.PopClipRect(); }
                continue;
            }
            // Keep the text away from the raised end ornament, even on narrow themes.
            float left = x - (wide ? 103 : 69);
            float right = x + end - (chosen ? 52 : 35);
            if (entry.Quantity >= 0)
            {
                Label("x" + entry.Quantity, right - 25, y, 52, 19, Tint(0xFF36AFFF), false);
                right -= 59;
            }
            Label(label, (left + right) / 2, y - 1, Math.Max(48, right - left), cap, Tint(ink), leftAlign: true);
        }
        if (!active || f.ReactionSelected || rows.Length == 0) return;
        float cursorY = RowPitch * Math.Clamp(settings.Animated ? f.Cursor : f.Selected, 0, rows.Length - 1);
        if (popup)
        {
            var emblem = Piece("Icon" + f.Submenu);
            if (emblem.Width > 0 && f.Phase is not (MenuPhase.Unavailable or MenuPhase.Cancelled))
            {
                float fit = 49f / Math.Max(emblem.Width, emblem.Height);
                Blit(emblem, chosenX + end - 24, cursorY, emblem.Width * fit, emblem.Height * fit);
            }
            if (f.Total > rows.Length)
            {
                float rail = (rows.Length - 1) * RowPitch + 34;
                float thumb = Math.Max(12, rail * rows.Length / f.Total);
                float start = Math.Clamp(f.First / (float)(f.Total - rows.Length), 0, 1) * (rail - thumb);
                float x = plateX + end + 37;
                draw.AddRectFilled(Pos(x, -18), Pos(x + 7, -18 + rail), Tint(0xD91B1616), 4 * scale);
                draw.AddRectFilled(Pos(x + 1, -18 + start), Pos(x + 6, -18 + start + thumb), Tint(0xFF6ACFFF), 3 * scale);
            }
            return;
        }

        // The source left-page indicator follows the highlighted command in
        // this HUD. Use its own orientation, size and offset for each world.
        float arrowX = markerX + layout.CursorX + (settings.Animated ? MathF.Sin(time * 6f) * CursorBob : 0);
        var cursor = Piece("Cursor");
        arrowX = Math.Max(arrowX, cursor.Width * .5f - layout.Left);
        uint arrowTint = theme is "lm0" or "wm0" ? AccentColor(variant) : 0xFFFFFFFFu;
        if (!Blit(cursor, arrowX, cursorY + layout.CursorY, cursor.Width, cursor.Height, arrowTint))
            draw.AddTriangleFilled(Pos(arrowX - 9, cursorY), Pos(arrowX + 8, cursorY - 12),
                Pos(arrowX + 8, cursorY + 12), Tint(0xFF68E9FF));
    }

    private static uint AccentColor(string variant) => variant switch
    {
        "Orange" => 0xFF167EFF,
        "Purple" => 0xFFFF57BE,
        "Battle" => 0xFF4845FF,
        "Power" => 0xFF35EFFF,
        _ => 0xFFFFFFFF
    };

    private void Accent(string title, float x, float y, bool wide, float end, string variant)
    {
        // Fade the category colour into the plate so the world-specific bevel,
        // edge decoration and underlying palette remain visible.
        uint shade = title switch
        {
            "Items" => 0xFF18B723,
            "Magic" => 0xFFA00888,
            "Drive" => 0xFFB09804,
            "Summon" => 0xFF0099E6,
            _ => 0xFF1E47CC
        };
        float left = x - (wide ? 116 : 78);
        float right = x + end - 24;
        // The usual green Items or violet Magic wash would obscure the switch.
        // Keep the bevel visible and let the powered sheet supply the colour.
        bool powered = variant is "Orange" or "Purple";
        if (powered) shade = AccentColor(variant);
        uint top = Tint(shade, powered ? .06f : .22f), bottom = Tint(shade, powered ? .25f : .66f);
        draw.AddRectFilledMultiColor(Pos(left - 13, y - 18), Pos(left, y + 18), 0, top, bottom, 0);
        draw.AddRectFilledMultiColor(Pos(left, y - 18), Pos(right, y + 18), top, top, bottom, bottom);
        draw.AddRectFilledMultiColor(Pos(right, y - 18), Pos(right + 14, y + 18), top, 0, 0, bottom);
    }

    private bool AnimatedHeader(string variant, float age)
    {
        var sheet = Piece("HeaderMotion", variant);
        if (sheet.Width == 0) return false;
        // The extracted atlas holds four opening poses above four idle poses.
        // Compress the opening for combat and ping-pong the slower idle cycle.
        bool opening = age < .24f;
        int step = opening ? Math.Clamp((int)(age / .06f), 0, 3) : (int)((age - .24f) / .2f) % 6;
        int column = step <= 3 ? step : 6 - step;
        Vector2 cell = new(.25f, .5f);
        Vector2 uv = new Vector2(column, opening ? 0 : 1) * cell;
        DrawTitle(sheet, variant, uv, uv + cell);
        return true;
    }

    private static uint WaterColor(string variant) => variant == "" ? 0xFFFFAA36u : AccentColor(variant);

    private void DrawTitle(Image image, string variant, Vector2 min, Vector2 max)
    {
        float top = HeaderOffset - 280;
        if (theme == "lm0")
        {
            // The first 158 pixels of each 480x560 cell contain only bubbles.
            // Keep the title, shell and fish in the lower part untouched.
            float split = min.Y + (max.Y - min.Y) * (158f / 560);
            draw.AddImage(image.Id, Pos(-240, top), Pos(240, top + 158), min, new(max.X, split), Tint(WaterColor(variant)));
            min.Y = split;
            top += 158;
        }
        draw.AddImage(image.Id, Pos(-240, top), Pos(240, HeaderOffset + 280), min, max, Tint(0xFFFFFFFF));
    }

    private void Feedback(MenuFrame f, CommandSettings settings, float x, float y, float width, float confirm, float failed)
    {
        float half = width / 2 - 15;
        if (f.Phase == MenuPhase.Casting)
        {
            float end = x - half + Math.Clamp(f.CastProgress, 0, 1) * 2 * half;
            draw.AddLine(Pos(x - half, y + 20), Pos(x + half, y + 20), Tint(0xFF1E1415), 4 * scale);
            draw.AddLine(Pos(x - half, y + 20), Pos(end, y + 20), Tint(0xFFFFED8A), 3 * scale);
            draw.AddCircleFilled(Pos(end, y + 20), 3 * scale, Tint(0xFFFFFFFF));
        }
        if (f.Phase == MenuPhase.Queued)
        {
            float strength = settings.Animated ? .75f + .25f * MathF.Sin(time * 12) : 1;
            draw.AddLine(Pos(x - half, y + 20), Pos(x + half, y + 20), Tint(0xFF5FD4FF, strength), 3 * scale);
        }
        if (confirm > 0 || failed > 0)
        {
            uint feedback = failed > 0 ? 0xFF332AFFu : f.LimitBreak ? 0xFF43D6FFu : 0xFFF9FFFFu;
            float strength = Math.Max(confirm, failed);
            draw.AddRectFilled(Pos(x - half, y - 16), Pos(x + half, y + 16),
                Tint(feedback, strength * (f.LimitBreak ? .76f : .45f)), 13 * scale);
            if (settings.Animated && confirm > 0)
            {
                float sweepX = x - half + 2 * half * Ease(f.PhaseAge / .29f);
                draw.AddQuadFilled(Pos(sweepX - 7, y + 15), Pos(sweepX + 6, y - 15),
                    Pos(sweepX + 17, y - 15), Pos(sweepX + 4, y + 15), Tint(0xFFFFFFFF, confirm * .6f));
                if (f.LimitBreak)
                    for (int i = 0; i < 10; i++)
                    {
                        float dx = MathF.Cos(MathF.Tau * i / 10) * (width / 2 + 25 * (1 - confirm));
                        float dy = MathF.Sin(MathF.Tau * i / 10) * (28 + 28 * (1 - confirm));
                        Spark(x + dx, y + dy, 7 * confirm, 0xFF79EDFF);
                    }
            }
            if (settings.ShowGlyphs && f.Phase is MenuPhase.Confirmed or MenuPhase.Cancelled)
                Blit(Load(failed > 0 ? "Glyphs/Circle" : "Glyphs/Cross"), x + half + 39, y,
                    34, 34, 0xFFFFFFFF, Math.Min(1, strength * 2));
        }
    }

    private void Reaction(MenuFrame f, CommandSettings settings, float confirm, float failed)
    {
        float age = settings.Animated ? Math.Max(0, time - reactionStart) : 1;
        float flash = f.ReactionSelected ? confirm : 0;
        float y = stripY;
        float x = layout.ReactionX;
        // The extractor aligns the button track in all world strips. Keep the
        // socket in strip-local coordinates before applying the HUD transform.
        const float stripWidth = 480 * ReactionWidthScale, stripHeight = 180 * ReactionHeightScale;
        const float socketX = 145 * ReactionWidthScale, socketY = 90 * ReactionHeightScale;
        if (!Blit(Piece("Reaction"), x, y, stripWidth, stripHeight))
        {
            draw.AddRectFilled(Pos(x - 144, y - 23), Pos(x + 144, y + 23), Tint(0xF6105C02), 22 * scale);
            draw.AddRect(Pos(x - 144, y - 23), Pos(x + 144, y + 23), Tint(0xFF4CEC63), 22 * scale, ImDrawFlags.None, 3 * scale);
        }
        if (flash > 0) draw.AddRectFilled(Pos(x - 135, y - 20), Pos(x + 128, y + 20), Tint(0xFFCAFF96, flash * .6f), 18 * scale);
        // Triangle represents the reaction command on every input device.
        float gx = x - stripWidth / 2 + socketX;
        float gy = y - stripHeight / 2 + socketY;
        float width = theme is "wm0" or "lm0" ? 183 : 231;
        bool casting = f.BackgroundCast.HasValue || (f.ReactionSelected && f.Phase == MenuPhase.Casting);
        float press = 0;
        if (settings.Animated && (casting || (f.ReactionSelected && f.PhaseAge < .2f &&
            f.Phase is MenuPhase.Selecting or MenuPhase.Queued or MenuPhase.Confirmed)))
        {
            // Five visual taps a second. Only the button moves, never the text
            // or underlying command rows. No input or per-tap sounds.
            float beat = (f.BackgroundCast?.Elapsed ?? f.PhaseAge) * 5 % 1;
            press = MathF.Max(0, 1 - MathF.Abs(beat - .3f) * 2.5f);
            draw.AddCircle(Pos(gx, gy), (18 + 5 * beat) * scale, Tint(0xFFABFF8D, .75f * (1 - beat)), 32, 1.8f * scale);
            gy += 3 * press;
        }
        float size = 36 - 6 * press;
        if (!Blit(Load("Glyphs/Triangle"), gx, gy, size, size))
        {
            draw.AddCircleFilled(Pos(gx, gy), size * .52f * scale, Tint(0xFF131414), 32);
            draw.AddTriangle(Pos(gx, gy - 12), Pos(gx - 11, gy + 9), Pos(gx + 11, gy + 9), Tint(0xFF95FD51), 3 * scale);
        }
        if (casting)
        {
            float left = gx + 30, right = left + width;
            float tip = left + width * (f.BackgroundCast?.Progress ?? Math.Clamp(f.CastProgress, 0, 1));
            float track = y + 14;
            draw.AddLine(Pos(left, track), Pos(right, track), Tint(0xFF1E2811), 5 * scale);
            draw.AddLine(Pos(left, track), Pos(tip, track), Tint(0xFF82FF67), 3 * scale);
            draw.AddCircleFilled(Pos(tip, track), 2.7f * scale, Tint(0xFFE2FFDD));
        }
        Label(reaction, gx + 30 + width / 2, casting ? y - 3 : y, width, Math.Min(27, 24 * settings.TextScale),
            Tint(f.ReactionSelected && failed > 0 ? 0xFF9191FFu : 0xFFFFFFFFu), leftAlign: true);
        if (age < .4f) Spark(x + 112, y - 15, 11 * (1 - age / .4f), 0xFFA8FF94);
    }

    private void Spark(float x, float y, float r, uint tint)
    {
        draw.AddQuadFilled(Pos(x - r, y), Pos(x, y - 2), Pos(x + r, y), Pos(x, y + 2), Tint(tint));
        draw.AddQuadFilled(Pos(x - 2, y), Pos(x, y - r), Pos(x + 2, y), Pos(x, y + r), Tint(0xFFFFFFFF));
    }

    // A compact geometric fallback lets the HUD function while a texture is loading.
    private void PlainHeader(string heading, float x)
    {
        draw.AddRectFilled(Pos(x - 110, -74), Pos(x + 110, -23), Tint(0xEB120C0E), 9 * scale);
        draw.AddLine(Pos(x - 108, -28), Pos(x + 108, -28), Tint(0xFF4497FB), 3 * scale);
        Label(heading, x, -49, 202, 20, Tint(0xFF67CCFF), false);
    }

    private void PlainRow(float x, float y, float width, bool chosen)
    {
        var left = x - width / 2; var right = x + width / 2;
        uint edge = chosen ? 0xFF52BEFFu : 0xFF736F78u;
        uint fill = chosen ? 0xFF2222BBu : 0xEE151419u;
        draw.AddRectFilled(Pos(left, y - 22), Pos(right, y + 22), Tint(fill), 6 * scale);
        draw.AddTriangleFilled(Pos(right - 2, y - 22), Pos(right + 17, y), Pos(right - 2, y + 22), Tint(fill));
        draw.AddLine(Pos(left + 6, y - 21), Pos(right, y - 21), Tint(edge), 2 * scale);
        draw.AddLine(Pos(left + 6, y + 21), Pos(right, y + 21), Tint(edge), 2 * scale);
    }
}
