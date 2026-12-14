using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.Gui.ContextMenu;
using KingdomHeartsPlugin.Configuration;
using KingdomHeartsPlugin.UIElements.HealthBar;

namespace KingdomHeartsPlugin;

public partial class PluginUI
{
    private PartyPortrait? selectedPortrait;
    private string portraitFilter = "";
    private bool openPortraitLibrary;
    private int selectedPartySlot;
    private int selectedPartyValue;
    private int selectedStatusGroup;
    private readonly string[] previewCharacterFilters = Enumerable.Repeat("", PartyLayouts.MaximumMembers).ToArray();

    private void PartySettings()
    {
        if (!ImGui.BeginTabItem("Party")) return;
        var c = Configuration;
        bool changed = false;
        var enabled = c.PartyEnabled;
        if (ImGui.Checkbox("Show party members (up to seven)", ref enabled)) { c.PartyEnabled = enabled; changed = true; }
        ImGui.TextWrapped("The HUD switches from Light Party to Full Party at five players, including cross-world groups.");
        ImGui.TextWrapped("You're party member 1. Slots 1–7 follow members 2–8 in your FFXIV party list, including any manual reordering. Preview characters only affect the preview.");
        int layoutChoice = c.PartyPreviewFullParty ? 1 : 0;
        if (ImGui.Combo("Layout to edit / preview", ref layoutChoice, "Light Party (4 players / 3 other bars)\0Full Party (8 players / 7 other bars)\0"))
        { c.PartyPreviewFullParty = layoutChoice == 1; _partyHud.Preview = true; changed = true; }
        var layout = PartyLayouts.Get(c, c.PartyPreviewFullParty);
        selectedPartySlot = Math.Min(selectedPartySlot, layout.SlotCount - 1);
        ImGui.TextWrapped($"Live layout   {_partyHud.LiveLayoutName} · {_partyHud.RosterSource}");
        if (_partyHud.Members.Count > 0 && ImGui.CollapsingHeader("Live party slots"))
        {
            var live = _partyHud.Members;
            for (int i = 0; i < live.Count; i++)
                ImGui.TextUnformatted($"Slot {i + 1}   /   Party {i + 2}     {live[i].Name}   {live[i].WorldName}");
        }
        var locked = layout.PartyLocked;
        if (ImGui.Checkbox("Lock party frames", ref locked)) { layout.PartyLocked = locked; changed = true; }
        var targeting = c.PartyClickToTarget;
        if (ImGui.Checkbox("Click party members to target", ref targeting)) { c.PartyClickToTarget = targeting; changed = true; }
        ImGui.TextWrapped("Lock the frames to target a nearby player by clicking their ring, portrait, name, job icon or HP/MP. Unlock to move frames. Preview clicks never change your target.");
        var preview = _partyHud.Preview;
        if (ImGui.Checkbox("Preview selected party layout", ref preview)) _partyHud.Preview = preview;
        var editValues = _partyHud.EditValues;
        if (ImGui.Checkbox("Drag HP / MP values instead of rings", ref editValues))
        {
            _partyHud.EditValues = editValues;
            if (editValues) { _partyHud.Preview = true; _partyHud.EditJobIcons = false; _partyHud.EditStatuses = false; }
        }
        var editJobIcons = _partyHud.EditJobIcons;
        if (ImGui.Checkbox("Drag / resize job icons instead of rings", ref editJobIcons))
        {
            _partyHud.EditJobIcons = editJobIcons;
            if (editJobIcons)
            {
                _partyHud.Preview = true; _partyHud.EditValues = false; _partyHud.EditStatuses = false;
                c.PartyShowJobBadge = true; changed = true;
            }
        }
        var editStatuses = _partyHud.EditStatuses;
        if (ImGui.Checkbox("Drag buff / debuff groups instead of rings", ref editStatuses))
        {
            _partyHud.EditStatuses = editStatuses;
            if (editStatuses) { _partyHud.Preview = true; _partyHud.EditValues = false; _partyHud.EditJobIcons = false; }
        }
        ImGui.TextWrapped("Drag any preview frame to place that slot before forming a party. Positions save when you release the mouse and apply to the real party. HP fills the left half; MP fills the right half.");
        if (_partyHud.Preview && ImGui.CollapsingHeader("Preview characters", ImGuiTreeNodeFlags.DefaultOpen))
            changed |= DrawPartyPreviewCharacters(c);
        var scale = layout.PartyScale;
        if (ImGui.SliderFloat("Party scale", ref scale, .25f, 2f)) { layout.PartyScale = scale; changed = true; }
        var spacing = layout.PartySpacing;
        if (ImGui.SliderFloat("Spacing for vertical arrangement", ref spacing, 0, 100)) { layout.PartySpacing = spacing; changed = true; }
        var viewport = ImGui.GetMainViewport();
        if (ImGui.Button("Arrange in columns to fit screen")) { PartyFrameLayout.ArrangeVertically(layout, viewport.Size); changed = true; }
        ImGui.SameLine();
        if (ImGui.Button("Reset all slot positions"))
        { layout.PartySlotPositions.Clear(); layout.PartyX = -1; layout.PartyY = 60; changed = true; }
        ImGui.Combo("Position of slot", ref selectedPartySlot, string.Join('\0', Enumerable.Range(1, layout.SlotCount).Select(i => $"Slot {i} / Party {i + 1}")) + '\0');
        var pos = PartyFrameLayout.GetPosition(layout, selectedPartySlot, viewport.Size);
        if (ImGui.InputFloat2("Slot position (X / Y)", ref pos) && float.IsFinite(pos.X) && float.IsFinite(pos.Y))
        { PartyFrameLayout.SetPosition(layout, selectedPartySlot, pos, viewport.Size); changed = true; }
        var names = c.PartyShowNames;
        if (ImGui.Checkbox("Member names", ref names)) { c.PartyShowNames = names; changed = true; }
        var hp = c.PartyShowHp;
        if (ImGui.Checkbox("Current / maximum HP", ref hp)) { c.PartyShowHp = hp; changed = true; }
        var mp = c.PartyShowMp;
        if (ImGui.Checkbox("Current / maximum MP", ref mp)) { c.PartyShowMp = mp; changed = true; }
        var hpSize = PartyValueLayout.FontSize(layout, false);
        if (ImGui.SliderFloat("HP text size", ref hpSize, 12, 48, "%.0f px")) { layout.PartyHpFontSize = hpSize; changed = true; }
        var mpSize = PartyValueLayout.FontSize(layout, true);
        if (ImGui.SliderFloat("MP text size", ref mpSize, 12, 48, "%.0f px")) { layout.PartyMpFontSize = mpSize; changed = true; }
        ImGui.TextWrapped("Text size is independent of ring size. In value-drag mode, drag the HP or MP text itself; the rings stay fixed. Each slot saves its own text positions relative to its ring.");
        ImGui.Combo("Value to position", ref selectedPartyValue, "HP\0MP\0");
        var valueOffset = PartyValueLayout.Offset(layout, selectedPartySlot, selectedPartyValue == 1);
        if (ImGui.InputFloat2("Text offset from ring center", ref valueOffset))
        { PartyValueLayout.SetOffset(layout, selectedPartySlot, selectedPartyValue == 1, valueOffset); changed = true; }
        if (ImGui.Button("Reset this slot's text positions"))
        { layout.PartyValuePlacements[selectedPartySlot] = new(); changed = true; }
        ImGui.SameLine();
        if (ImGui.Button("Apply these text positions to all slots"))
        { PartyValueLayout.CopyToAll(layout, selectedPartySlot); changed = true; }
        var recovery = c.ShowHpRecovery;
        if (ImGui.Checkbox("Player-style HP recovery animation", ref recovery)) { c.ShowHpRecovery = recovery; changed = true; }
        ImGui.TextWrapped("HP uses the player's damage flash and cyan-to-green healing refill. MP updates directly to its current value.");
        var badges = c.PartyShowJobBadge;
        if (ImGui.Checkbox("Separate job icon when a portrait is displayed", ref badges)) { c.PartyShowJobBadge = badges; changed = true; }
        ImGui.TextWrapped("With no portrait, the central placeholder shows the member's current job. With a portrait, a separate icon takes over. Both follow job changes and whoever occupies that slot. Icon editing also shows example icons without portraits so you can arrange them before grouping.");
        ImGui.Text($"Job icon for slot {selectedPartySlot + 1} (choose Position of slot above)");
        var iconSize = PartyJobIconLayout.Size(layout, selectedPartySlot);
        if (ImGui.SliderFloat("Job icon size", ref iconSize, 16, 128, "%.0f px"))
        { PartyJobIconLayout.SetSize(layout, selectedPartySlot, iconSize); changed = true; }
        var iconOffset = PartyJobIconLayout.Offset(layout, selectedPartySlot);
        if (ImGui.InputFloat2("Job icon offset from ring center", ref iconOffset))
        { PartyJobIconLayout.SetOffset(layout, selectedPartySlot, iconOffset); changed = true; }
        ImGui.TextWrapped("In job-icon edit mode, drag an icon to move it or scroll over it to resize. Each slot saves its own position and size. The icon moves with its ring; its size is independent of ring scale and portrait framing.");
        if (ImGui.Button("Reset this slot's job icon"))
        { layout.PartyJobIconPlacements[selectedPartySlot] = new(); changed = true; }
        ImGui.SameLine();
        if (ImGui.Button("Apply this job icon layout to all slots"))
        { PartyJobIconLayout.CopyToAll(layout, selectedPartySlot); changed = true; }
        changed |= DrawPartyStatusSettings(layout);
        ImGui.TextWrapped("Cross-world members outside your area can remain visible with unavailable values. Only players loaded in your area can be targeted.");
        var shield = c.PartyShowShields;
        if (ImGui.Checkbox("Party shields (gold indicator)", ref shield)) { c.PartyShowShields = shield; changed = true; }
        var playerShield = c.PlayerShowShields;
        if (ImGui.Checkbox("Player shield (gold indicator)", ref playerShield)) { c.PlayerShowShields = playerShield; changed = true; }
        ImGui.TextWrapped("Shield values are available for nearby, loaded characters. HP and MP come from the party list when a character is out of view.");
        if (ImGui.Button("Open party portrait library")) openPortraitLibrary = true;
        if (!c.Enabled) ImGui.TextColored(new Vector4(1, .7f, .3f, 1), "The local HUD is hidden. Enable General > Visible or use /khparty.");
        if (changed) c.Save();
        ImGui.EndTabItem();
    }

    private bool DrawPartyStatusSettings(PartyLayout layout)
    {
        PartyStatusLayout.Normalize(layout);
        if (!ImGui.CollapsingHeader("Buff / debuff display and layout", ImGuiTreeNodeFlags.DefaultOpen)) return false;
        bool changed = false;
        var placement = layout.PartyStatusPlacements[selectedPartySlot];
        bool custom = placement.BuffOptions != null || placement.DebuffOptions != null;
        if (ImGui.Checkbox($"Custom buff/debuff settings for slot {selectedPartySlot + 1}", ref custom))
        {
            placement.BuffOptions = custom ? layout.Buffs.Copy() : null;
            placement.DebuffOptions = custom ? layout.Debuffs.Copy() : null;
            changed = true;
        }
        ImGui.TextWrapped(custom ? $"Editing slot {selectedPartySlot + 1} only in this party layout." : "Editing defaults for all slots without custom settings in this party layout. Group positions are always independent per slot.");
        foreach (bool debuffs in new[] { false, true })
        {
            var options = PartyStatusLayout.Options(layout, selectedPartySlot, debuffs);
            ImGui.PushID(debuffs ? "Debuffs" : "Buffs");
            var enabled = options.Enabled;
            if (ImGui.Checkbox(debuffs ? "Show debuffs" : "Show buffs", ref enabled)) { options.Enabled = enabled; changed = true; }
            var size = options.IconSize;
            if (ImGui.SliderFloat("Icon size", ref size, 16, 64, "%.0f px")) { options.IconSize = size; changed = true; }
            int direction = options.Vertical ? 1 : 0;
            if (ImGui.Combo("Fill direction", ref direction, "Horizontal: across rows\0Vertical: down columns\0")) { options.Vertical = direction == 1; changed = true; }
            var perLine = options.IconsPerLine;
            if (ImGui.SliderInt(options.Vertical ? "Icons per column" : "Icons per row", ref perLine, 1, 20)) { options.IconsPerLine = perLine; changed = true; }
            var maximum = options.MaximumIcons;
            if (ImGui.SliderInt("Maximum visible icons", ref maximum, 1, 60)) { options.MaximumIcons = maximum; changed = true; }
            var timers = options.ShowTimers;
            if (ImGui.Checkbox("Remaining-time labels", ref timers)) { options.ShowTimers = timers; changed = true; }
            var tips = options.Tooltips;
            if (ImGui.Checkbox("Hover details", ref tips)) { options.Tooltips = tips; changed = true; }
            var mine = options.OnlyMine;
            if (ImGui.Checkbox("Only effects applied by me", ref mine)) { options.OnlyMine = mine; changed = true; }
            if (debuffs)
            {
                var dispel = options.OnlyDispellable;
                if (ImGui.Checkbox("Only dispellable debuffs", ref dispel)) { options.OnlyDispellable = dispel; changed = true; }
            }
            ImGui.PopID();
        }
        ImGui.TextWrapped("Buffs and debuffs are separate movable groups for each member. Horizontal fills across a row, then wraps down; vertical fills down a column, then wraps right. Dispellable debuffs appear first with a white marker. +N shows effects beyond your visible-icon limit. Preview icons and timers are samples.");
        ImGui.Combo("Group to position", ref selectedStatusGroup, "Buffs\0Debuffs\0");
        var offset = PartyStatusLayout.Offset(layout, selectedPartySlot, selectedStatusGroup == 1);
        if (ImGui.InputFloat2("Status group offset from ring center", ref offset))
        { PartyStatusLayout.SetOffset(layout, selectedPartySlot, selectedStatusGroup == 1, offset); changed = true; }
        if (ImGui.Button("Reset this slot's status positions")) { placement.Buffs = new(); placement.Debuffs = new(); changed = true; }
        ImGui.SameLine();
        if (ImGui.Button("Apply these status positions to all slots")) { PartyStatusLayout.CopyToAll(layout, selectedPartySlot); changed = true; }
        return changed;
    }

    private bool DrawPartyPreviewCharacters(Settings c)
    {
        PartyPreviewModel.Normalize(c);
        bool changed = false;
        ImGui.TextWrapped("Choose saved characters for these preview slots, even while solo. Preview jobs are examples you choose; real parties always show each member's actual job. Your selections are remembered. HP/MP remain example values.");
        if (c.PartyPortraits.Count == 0)
            ImGui.TextWrapped("Your portrait library is empty. Add a targeted player or use the player context menu to save a character first.");
        if (!c.PartyUseCustomPortraits)
        {
            ImGui.TextWrapped("Custom portraits are disabled, so these previews currently use job placeholders.");
            if (ImGui.Button("Enable saved custom portraits")) { c.PartyUseCustomPortraits = true; changed = true; }
        }
        var jobs = KingdomHeartsPlugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>();
        for (int i = 0; i < (c.PartyPreviewFullParty ? PartyLayouts.MaximumMembers : 3); i++)
        {
            ImGui.PushID($"PartyPreview{i}");
            var slot = c.PartyPreviewSlots[i];
            var portrait = PartyPreviewModel.Portrait(c, i);
            var label = portrait != null ? $"{portrait.Name} @ {portrait.WorldName}" :
                slot.PortraitId == Guid.Empty ? "Example member (job placeholder)" : "Saved character removed (example)";
            ImGui.Text($"Preview slot {i + 1} / Party {i + 2}");
            if (ImGui.BeginCombo("Saved character", label))
            {
                ImGui.InputText("Search", ref previewCharacterFilters[i], 128);
                if (ImGui.Selectable("Example member (job placeholder)", slot.PortraitId == Guid.Empty))
                { slot.PortraitId = Guid.Empty; changed = true; }
                foreach (var entry in c.PartyPortraits)
                {
                    if (!entry.Name.Contains(previewCharacterFilters[i], StringComparison.OrdinalIgnoreCase) &&
                        !entry.WorldName.Contains(previewCharacterFilters[i], StringComparison.OrdinalIgnoreCase)) continue;
                    if (ImGui.Selectable($"{entry.Name} @ {entry.WorldName}##{entry.LibraryId}", slot.PortraitId == entry.LibraryId))
                    { slot.PortraitId = entry.LibraryId; changed = true; }
                }
                ImGui.EndCombo();
            }
            var jobName = jobs.Where(j => j.RowId == slot.JobId).Select(j => j.Name.ToString()).FirstOrDefault();
            if (ImGui.BeginCombo("Preview job", string.IsNullOrWhiteSpace(jobName) ? $"Job {slot.JobId}" : jobName))
            {
                foreach (var job in jobs)
                {
                    if (job.RowId == 0 || string.IsNullOrWhiteSpace(job.Name.ToString())) continue;
                    if (ImGui.Selectable($"{job.Name} ({job.Abbreviation})##{job.RowId}", slot.JobId == job.RowId))
                    { slot.JobId = job.RowId; changed = true; }
                }
                ImGui.EndCombo();
            }
            portrait = PartyPreviewModel.Portrait(c, i);
            if (portrait != null)
            {
                int state = (int)slot.PortraitState;
                if (ImGui.Combo("Portrait image state", ref state, "Normal\0Hurt\0Danger\0Combat\0"))
                { slot.PortraitState = (PartyPreviewPortraitState)state; changed = true; }
                if (ImGui.Button("Edit this character's portrait / fit"))
                { selectedPortrait = portrait; portraitFilter = ""; openPortraitLibrary = true; }
            }
            ImGui.PopID();
        }
        ImGui.TextWrapped("Portrait zoom and position are saved for the character and update these previews immediately. Rings, values and job-icon positions belong to their slots. Choosing a preview character never binds that slot in a real party.");
        ImGui.Separator();
        return changed;
    }

    private void PortraitSettings()
    {
        if (!ImGui.BeginTabItem("Portraits", openPortraitLibrary ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None)) return;
        if (ImGui.BeginTabBar("PortraitOwnerTabs"))
        {
            SelfPortraitSettings();
            if (ImGui.BeginTabItem("Party portrait library", openPortraitLibrary ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None))
            {
                openPortraitLibrary = false;
                DrawPortraitLibrary();
                ImGui.EndTabItem();
            }
            ImGui.EndTabBar();
        }
        ImGui.EndTabItem();
    }

    private void DrawPortraitLibrary()
    {
        var custom = Configuration.PartyUseCustomPortraits;
        if (ImGui.Checkbox("Use saved custom portraits", ref custom)) { Configuration.PartyUseCustomPortraits = custom; Configuration.Save(); }
        var automatic = Configuration.PartyUseGamePortraits;
        if (ImGui.Checkbox("Capture in-game duty portraits (experimental)", ref automatic))
        { Configuration.PartyUseGamePortraits = automatic; _partyHud.ClearGamePortraits(); Configuration.Save(); }
        ImGui.TextWrapped("Custom image > captured duty portrait > HD job icon. Captures survive loading screens and duty transitions while players remain in your party. The next displayed duty portraits replace them once captured successfully. Leaving the party, logging out, disabling capture or clearing this cache removes automatic images; your custom library stays saved.");
        if (automatic) ImGui.TextWrapped(_partyHud.PortraitCaptureStatus);
        if (automatic && ImGui.Button("Clear duty portrait cache")) _partyHud.ClearGamePortraits();
        ImGui.Separator();
        var target = KingdomHeartsPlugin.TargetManager.Target as IPlayerCharacter;
        ImGui.BeginDisabled(target == null);
        if (ImGui.Button("Add targeted player") && target != null) AddPortraitCharacter(FromPlayer(target));
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.BeginCombo("##AddPartyMember", "Add from current party..."))
        {
            foreach (var member in _partyHud.Members)
                if (ImGui.Selectable($"{member.Name} @ {member.WorldName}##{member.Key}")) AddPortraitCharacter(member);
            ImGui.EndCombo();
        }
        ImGui.TextWrapped("You can also right-click a player and choose 'KH: Edit party portrait'. Saved entries are independent of party slots and remain after you leave the party.");
        ImGui.InputText("Search saved characters", ref portraitFilter, 128);
        if (ImGui.BeginListBox("##SavedPortraits", new Vector2(-1, 145)))
        {
            foreach (var entry in Configuration.PartyPortraits.ToArray())
            {
                if (!entry.Name.Contains(portraitFilter, StringComparison.OrdinalIgnoreCase) &&
                    !entry.WorldName.Contains(portraitFilter, StringComparison.OrdinalIgnoreCase)) continue;
                ImGui.PushID($"{entry.ContentId}:{entry.WorldId}:{entry.Name}");
                if (ImGui.Selectable($"{entry.Name} @ {entry.WorldName}", ReferenceEquals(entry, selectedPortrait))) selectedPortrait = entry;
                if (ImGui.BeginPopupContextItem("CharacterActions"))
                {
                    if (ImGui.MenuItem("Edit portrait images")) selectedPortrait = entry;
                    if (ImGui.MenuItem("Forget this character"))
                    {
                        Configuration.PartyPortraits.Remove(entry);
                        if (ReferenceEquals(selectedPortrait, entry)) selectedPortrait = null;
                        Configuration.Save();
                    }
                    ImGui.EndPopup();
                }
                ImGui.PopID();
            }
            ImGui.EndListBox();
        }
        ImGui.Text($"{Configuration.PartyPortraits.Count} saved character(s)");
        if (selectedPortrait == null) return;
        var selected = selectedPortrait;
        ImGui.Separator();
        ImGui.Text($"Images for {selected.Name} @ {selected.WorldName}");
        ImGui.TextWrapped("Portrait settings are saved for this CHARACTER and follow them between party slots. Normal, Hurt, Danger and Combat share these adjustments. Images keep their aspect ratio; PNG transparency is supported.");
        PortraitPath("Normal", selected.ImagePath, path => selected.ImagePath = path);
        PortraitPath("Hurt", selected.HurtImagePath, path => selected.HurtImagePath = path);
        PortraitPath("Danger", selected.DangerImagePath, path => selected.DangerImagePath = path);
        PortraitPath("Combat", selected.CombatImagePath, path => selected.CombatImagePath = path);
        var overRing = selected.DrawOverRing;
        if (ImGui.Checkbox("Draw custom portrait over HP / MP ring", ref overRing))
        { selected.DrawOverRing = overRing; Configuration.Save(); }
        ImGui.TextWrapped("When enabled, the full custom image can extend outside the circle and cover the ring. Transparent PNGs work best. Automatic duty portraits always stay inside the circle. Use the party layout preview to adjust this character at HUD size.");
        var zoom = PortraitGeometry.Zoom(selected);
        if (ImGui.SliderFloat("Portrait zoom", ref zoom, .25f, 4, "%.2fx")) { selected.Zoom = zoom; Configuration.Save(); }
        var offset = PortraitGeometry.Offset(selected);
        if (ImGui.SliderFloat2("Portrait position (% of circle)", ref offset, -100, 100, "%.0f%%"))
        { selected.OffsetX = offset.X; selected.OffsetY = offset.Y; Configuration.Save(); }
        if (ImGui.Button("Reset this character's portrait fit"))
        { selected.Zoom = 1; selected.OffsetX = selected.OffsetY = 0; Configuration.Save(); }
        if (PartyHud.CustomImage(selected.ImagePath) is { } texture)
        {
            // Fit the whole illustration and circle into a bounded library thumbnail.
            // The live party preview still uses the saved, unscaled HUD transform.
            var min = Vector2.Zero; var max = new Vector2(160);
            foreach (var vertex in PortraitGeometry.Create(texture.Width, texture.Height, 160, selected))
            { min = Vector2.Min(min, vertex.Position); max = Vector2.Max(max, vertex.Position); }
            float previewScale = Math.Min(1, 240 / Math.Max(max.X - min.X, max.Y - min.Y));
            var p = ImGui.GetCursorScreenPos() + new Vector2(8) - min * previewScale;
            ImGui.Dummy((max - min) * previewScale + new Vector2(16));
            var d = ImGui.GetWindowDrawList();
            d.AddCircleFilled(p + new Vector2(80 * previewScale), 80 * previewScale, 0xFF161616, 64);
            if (!overRing) PartyHud.DrawAvatar(d, texture, p, 160 * previewScale, selected);
            d.AddCircle(p + new Vector2(80 * previewScale), 80 * previewScale, 0xFF66DD99, 64, 2);
            if (overRing) PartyHud.DrawAvatar(d, texture, p, 160 * previewScale, selected);
        }
    }

    private void PortraitPath(string label, string value, Action<string> assign)
    {
        ImGui.PushID(label);
        ImGui.Text(label);
        var path = value;
        ImGui.SetNextItemWidth(Math.Max(100, ImGui.GetContentRegionAvail().X - 150));
        if (ImGui.InputText("##Path", ref path, 2048)) { assign(path.Trim('"')); Configuration.Save(); }
        ImGui.SameLine();
        if (ImGui.Button("Browse..."))
        {
            string? directory = null;
            try { if (File.Exists(value)) directory = Path.GetDirectoryName(value); } catch (ArgumentException) { }
            _dialogManager.OpenFileDialog($"Choose {label} party portrait", ".png,.jpg,.jpeg,.bmp",
                (success, paths) => { if (success && paths.Count > 0) { assign(paths[0]); Configuration.Save(); } }, 1, directory);
        }
        ImGui.SameLine();
        if (ImGui.Button("Clear")) { assign(""); Configuration.Save(); }
        if (!string.IsNullOrWhiteSpace(value) && !File.Exists(value))
            ImGui.TextColored(new Vector4(1, .7f, .3f, 1), "File not found; the fallback will be used.");
        ImGui.PopID();
    }

    private PartyMemberInfo FromPlayer(IPlayerCharacter player)
    {
        var member = _partyHud.Members.FirstOrDefault(m => m.EntityId == player.EntityId);
        return member ?? new(0, player.EntityId, player.Name.TextValue, player.HomeWorld.RowId,
            player.HomeWorld.Value.Name.ToString(), player.ClassJob.RowId, player.CurrentHp, player.MaxHp, player.ShieldPercentage);
    }

    private void AddPortraitCharacter(PartyMemberInfo character)
    {
        if (string.IsNullOrWhiteSpace(character.Name) || character.WorldId == 0) return;
        var entry = PartyModel.FindPortrait(Configuration.PartyPortraits, character);
        if (entry == null)
        {
            entry = new PartyPortrait { ContentId = character.ContentId, Name = character.Name,
                WorldId = character.WorldId, WorldName = character.WorldName };
            Configuration.PartyPortraits.Add(entry);
        }
        else if (entry.ContentId == 0 && character.ContentId != 0) entry.ContentId = character.ContentId;
        selectedPortrait = entry;
        portraitFilter = "";
        openPortraitLibrary = true;
        SettingsVisible = true;
        Configuration.Save();
    }

    internal void OnContextMenuOpened(IMenuOpenedArgs args)
    {
        if (args.Target is not MenuTargetDefault target) return;
        PartyMemberInfo? character = null;
        if (target.TargetObject is IPlayerCharacter player) character = FromPlayer(player);
        else if (!string.IsNullOrWhiteSpace(target.TargetName) && target.TargetHomeWorld.RowId != 0)
            character = new(target.TargetContentId, 0, target.TargetName, target.TargetHomeWorld.RowId,
                target.TargetHomeWorld.Value.Name.ToString(), 0, 0, 0, 0);
        if (character == null) return;
        var snapshot = character;
        args.AddMenuItem(new MenuItem { Name = "KH: Edit party portrait", OnClicked = _ => AddPortraitCharacter(snapshot) });
    }
}
