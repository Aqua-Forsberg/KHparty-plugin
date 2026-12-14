using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace KingdomHeartsPlugin.Commands;

internal sealed partial class MenuController
{
    private string search = "", alias = "", category = "";
    private bool allJobs, editedOnly, previewBattle, previewDuty, previewPower;
    private MenuEntry? editing;
    private static readonly string[] CategoryLabels = Enum.GetNames<MenuCategory>();
    private static readonly MenuCue[] Cues = Enum.GetValues<MenuCue>();
    private static readonly Vector4 Gold = new(1, .83f, .4f, 1);

    private bool save;
    private void Toggle(string label, bool value, Action<bool> set)
    {
        if (!ImGui.Checkbox(label, ref value)) return;
        set(value);
        save = true;
    }

    private void Slider(string label, float value, float min, float max, Action<float> set, string format = "%.2f")
    {
        if (ImGui.SliderFloat(label, ref value, min, max, format))
        {
            set(value);
            ConfigureAudio();
        }
        if (ImGui.IsItemDeactivatedAfterEdit()) save = true;
    }

    private static void Tab(string name, Action body)
    {
        if (!ImGui.BeginTabItem(name)) return;
        try { body(); }
        finally { ImGui.EndTabItem(); }
    }

    public void DrawSettings()
    {
        save = false;
        Toggle("Show command menu", Options.Enabled, x =>
        {
            Options.Enabled = x;
            if (!x) StopPreview();
        });
        ImGui.SameLine();
        bool demoOn = preview;
        if (ImGui.Checkbox("Preview and move", ref demoOn))
        {
            if (demoOn) StartPreview(); else StopPreview();
        }
        if (preview)
        {
            ImGui.SameLine();
            if (ImGui.Button(runningDemo ? "Pause demo" : "Play demo"))
            {
                runningDemo = !runningDemo;
                SetSampleRoster();
                demoAt = Now;
            }
            if (ImGui.Checkbox("Stay in combat", ref previewBattle) && !previewBattle)
                previewDuty = previewPower = false;
            ImGui.SameLine();
            if (ImGui.Checkbox("Duty fight", ref previewDuty) && previewDuty) previewBattle = true;
            if (Options.PowerColors)
            {
                ImGui.SameLine();
                if (ImGui.Checkbox("Power", ref previewPower) && previewPower) previewBattle = true;
            }
        }
        if (!config.Enabled) ImGui.TextWrapped("The Party Edition HUD is hidden. Use /khparty to show it.");
        if (!string.IsNullOrEmpty(error)) ImGui.TextWrapped(error);
        if (ImGui.BeginTabBar("CommandMenuPreferences"))
        {
            try
            {
                Tab("Display", DisplaySettings);
                Tab("Worlds", ThemeSettings);
                Tab("Sound", AudioSettings);
                Tab("Actions", ActionSettings);
                Tab("Activity", Diagnostics);
            }
            finally { ImGui.EndTabBar(); }
        }
        if (save)
        {
            Options.Normalize();
            ConfigureAudio();
            config.Save();
        }
    }

    private void StartPreview()
    {
        preview = true;
        demo.SetStartingPage(Options.AlternateIdlePage, Now);
    }

    private void DisplaySettings()
    {
        var o = Options;
        Toggle("Power colours", o.PowerColors, enabled =>
        {
            o.PowerColors = enabled;
            if (!enabled) previewPower = false;
        });
        ImGui.TextWrapped("During a job power-up, yellow turns orange in the open world and red turns purple in duties. The mode label has its own setting.");
        ImGui.Separator();
        ImGui.TextWrapped("Use your usual hotbars or controller. The menu follows your actions. Drag it in preview or unlock it to move it during play.");
        ImGui.TextWrapped("Items stay in the order you first used them this login. Empty stacks return to their place when restocked and used again.");
        Toggle("Lock position", o.Locked, x => o.Locked = x);
        ImGui.SameLine();
        Toggle("Combat only", o.CombatOnly, x => o.CombatOnly = x);
        if (o.CornerOffsets)
        {
            var position = new Vector2(o.X, o.Y);
            if (ImGui.DragFloat2("Left / bottom (px)", ref position, 1, 0, 100000, "%.0f"))
            {
                o.X = Math.Max(0, position.X);
                o.Y = Math.Max(0, position.Y);
            }
            if (ImGui.IsItemDeactivatedAfterEdit()) save = true;
        }
        if (ImGui.Button("Snap to lower left")) { o.CornerOffsets = true; o.X = o.Y = 0; save = true; }
        ImGui.SameLine();
        if (ImGui.Button("Reset scale")) { o.Scale = 1; save = true; }
        Slider("Menu scale", o.Scale, .45f, 4f, x => o.Scale = x, "%.2fx");
        Slider("Text scale", o.TextScale, .75f, 1.35f, x => o.TextScale = x, "%.2fx");
        Slider("Opacity", o.Opacity, .2f, 1, x => o.Opacity = x);
        Slider("Selection hold", o.HoldSeconds, .35f, 4, x => o.HoldSeconds = x, "%.2f seconds");
        Toggle("Animate transitions", o.Animated, x => o.Animated = x);
        Toggle("Show the action name in Attack", o.ShowAttackName, x => o.ShowAttackName = x);
        Toggle("Show active job modes and painted canvases", o.ShowMode, x => o.ShowMode = x);
        Toggle("Start on the alternate page", o.AlternateIdlePage, x =>
        {
            o.AlternateIdlePage = x;
            live.SetStartingPage(x, Now, !preview);
            demo.SetStartingPage(x, Now, preview);
        });
        ImGui.TextWrapped("Opening Summon or Limit selects the alternate page. Opening Magic, Items or Drive selects the main page. Attack, reactions and cancellations keep the current page.");
        Toggle("PlayStation confirm and cancel prompts", o.ShowGlyphs, x => o.ShowGlyphs = x);
        Toggle("Green reaction commands", o.Reactions, x => { o.Reactions = x; RefreshMapping(); });
        if (o.Reactions)
        {
            Toggle("Show a reaction when ready", o.ReadyStrip, x => o.ReadyStrip = x);
            ImGui.TextWrapped("Role actions, Sprint, Return and Teleport only appear when you press them. The triangle taps during casts with Animate transitions enabled.");
            ImGui.TextWrapped("The most-used duty action gets the ready banner. Press either button to show it. During a cast the triangle taps automatically for visual feedback.");
        }
        ImGui.Separator();
        ImGui.TextColored(Gold, "Try a command");
        ImGui.TextWrapped("These samples only animate the menu. Close settings to resume the live display.");
        foreach (var (index, label) in new (int, string)[] { (0, "Attack"), (3, "Magic"), (8, "Items"), (10, "Drive"), (12, "Summon"), (14, "Limit"), (16, "Reaction"), (15, "Limit Break") })
        {
            if (index != 0 && index != 12) ImGui.SameLine();
            if (ImGui.Button(label + "##demo"))
            {
                runningDemo = false;
                int sample = index == 8 && lastSampleItem == Samples[8].Id ? 9 : index;
                Simulate(Samples[sample], MenuActionStage.Confirmed, Now);
            }
        }
        if (ImGui.Button("Unavailable##demo")) { runningDemo = false; Simulate(Samples[4], MenuActionStage.Unavailable, Now); }
        ImGui.SameLine();
        if (ImGui.Button("Cast##demo")) { runningDemo = false; Simulate(Samples[3], MenuActionStage.Casting, Now, 3); }
        ImGui.SameLine();
        if (ImGui.Button("Cancel cast##demo") && simulatedCast != null)
        {
            runningDemo = false;
            Simulate(simulatedCast, MenuActionStage.Cancelled, Now);
        }
        if (o.Reactions)
        {
            if (ImGui.Button("Mega Potion##demo")) { runningDemo = false; Simulate(Samples[18], MenuActionStage.Confirmed, Now); }
            ImGui.SameLine();
            if (ImGui.Button("Duty cast##demo")) { runningDemo = false; Simulate(Samples[17], MenuActionStage.Casting, Now, 3); }
        }
    }

    private void ThemeSettings()
    {
        var o = Options;
        ImGui.TextColored(Gold, areas.ThemeName(CurrentTheme));
        ImGui.TextWrapped(areas.CurrentLocation);
        ImGui.TextWrapped(areas.Status);
        Toggle("Match the current area automatically", o.AutomaticThemes, x =>
        {
            if (!x) o.Theme = CurrentTheme;
            o.AutomaticThemes = x;
            previewTheme = "";
        });
        if (ImGui.Button("Lock current design"))
        {
            o.Theme = preview && previewTheme.Length != 0 ? previewTheme : CurrentTheme;
            o.AutomaticThemes = false;
            save = true;
        }
        ImGui.SameLine();
        if (ImGui.Button("Follow area")) { o.AutomaticThemes = true; previewTheme = ""; save = true; }
        ImGui.TextWrapped("Select a design to preview it. Lock it to keep it across area changes.");
        if (ImGui.BeginListBox("##themeList", new Vector2(-1, 210)))
        {
            foreach (var id in areas.Themes)
            {
                bool active = (preview && previewTheme.Length > 0 ? previewTheme : CurrentTheme) == id;
                if (ImGui.Selectable(areas.ThemeName(id) + "  [" + id + "]##" + id, active))
                {
                    StartPreview();
                    previewTheme = id;
                    audio.Play(MenuCue.Page);
                }
            }
            ImGui.EndListBox();
        }
        if (ImGui.Button("Reload area rules")) { areas.Reload(); areaCheck = 0; }
        ImGui.TextWrapped("Optional personal area rules");
        ImGui.TextWrapped(areas.OverridePath);
    }

    private void AudioSettings()
    {
        var o = Options;
        Toggle("Mute menu sounds", o.Muted, x => { o.Muted = x; ConfigureAudio(); });
        Slider("Master", o.Volume, 0, 1, x => o.Volume = x);
        Slider("Navigation", o.Navigation, 0, 1, x => o.Navigation = x);
        Slider("Confirmation", o.Confirmation, 0, 1, x => o.Confirmation = x);
        Slider("Reaction commands", o.ReactionVolume, 0, 1, x => o.ReactionVolume = x);
        ImGui.TextWrapped(audio.Status);
        ImGui.Separator();
        ImGui.TextColored(Gold, "Audition cues");
        for (int i = 0; i < Cues.Length; i++)
        {
            if (i % 3 != 0) ImGui.SameLine();
            var label = Cues[i] switch
            {
                MenuCue.ReactionReady => "Reaction ready", MenuCue.ReactionConfirm => "Reaction used",
                MenuCue.LimitBreak => "Limit Break", _ => Cues[i].ToString(),
            };
            if (ImGui.Button(label + "##cue", new Vector2(151, 0))) audio.Play(Cues[i], 0, true);
        }
    }

    private void RefreshMapping()
    {
        catalog.Reload();
        live.Reset(keepPage: true);
        live.SetRoster(catalog.Entries, true);
    }

    private void Edit(MenuEntry entry)
    {
        editing = entry;
        Options.Overrides.TryGetValue(entry.Key, out var saved);
        alias = saved?.Alias ?? "";
        category = saved?.Category ?? "";
    }

    private void ActionSettings()
    {
        ToggleFilter("All jobs and levels", ref allJobs);
        ImGui.SameLine();
        ToggleFilter("My edits", ref editedOnly);
        ImGui.InputText("Name or ID", ref search, 100);
        if (live.LastEntry is { } recent && ImGui.Button("Edit last action")) Edit(recent);
        var data = editedOnly ? EditedEntries() : allJobs ?
            catalog.Entries.Where(x => x.Relation == "Duty").Concat(catalog.All)
                .Concat(catalog.Entries.Where(x => x.IsItem)).DistinctBy(x => x.Key) : catalog.Entries;
        if (ImGui.BeginListBox("##actionList", new Vector2(-1, 146)))
        {
            foreach (var entry in data)
            {
                bool changed = Options.Overrides.ContainsKey(entry.Key);
                if (search.Length > 0 && !entry.Name.Contains(search, StringComparison.OrdinalIgnoreCase) &&
                    !entry.OriginalName.Contains(search, StringComparison.OrdinalIgnoreCase) &&
                    !(entry.Relation == "Roleplay" && entry.Detail.Contains(search, StringComparison.OrdinalIgnoreCase)) &&
                    !entry.Key.Contains(search, StringComparison.OrdinalIgnoreCase) &&
                    !(changed && (Options.Overrides[entry.Key]?.Alias ?? "").Contains(search, StringComparison.OrdinalIgnoreCase))) continue;
                var e = MenuTimeline.ApplyOverride(entry, Options);
                string actor = entry.Relation == "Roleplay" ? $"   {entry.Detail}" : "";
                var label = $"{(changed ? "* " : "")}{e.Name}   /   {e.Category}   [{e.Key}]{actor}";
                if (ImGui.Selectable(label + "##" + e.Key, editing?.Key == e.Key)) Edit(entry);
            }
            ImGui.EndListBox();
        }
        if (editing is { } action)
        {
            ImGui.TextColored(Gold, (string.IsNullOrEmpty(action.OriginalName) ? action.Name : action.OriginalName) + "   " + action.Key);
            string relation = action.Relation switch
            {
                "RoleAction" => "Role action (on press)",
                "GeneralAction" => "General action (on press)",
                _ => action.Relation
            };
            ImGui.TextWrapped(relation + "  " + action.Detail);
            if (ImGui.BeginCombo("Category", category.Length == 0 ? "Use catalogue" : category))
            {
                if (ImGui.Selectable("Use catalogue", category.Length == 0)) category = "";
                foreach (var value in CategoryLabels)
                    if (ImGui.Selectable(value, value == category)) category = value;
                ImGui.EndCombo();
            }
            ImGui.InputText("Display name", ref alias, 96);
            if (ImGui.Button("Apply to this action"))
            {
                if (string.IsNullOrWhiteSpace(alias) && category.Length == 0) Options.Overrides.Remove(action.Key);
                else Options.Overrides[action.Key] = new() { Alias = alias.Trim(), Category = category };
                RefreshMapping();
                save = true;
            }
            ImGui.SameLine();
            if (ImGui.Button("Restore default"))
            {
                Options.Overrides.Remove(action.Key);
                Edit(action);
                RefreshMapping();
                save = true;
            }
            ImGui.SameLine();
            if (ImGui.Button("Preview action"))
            {
                runningDemo = false;
                var sample = action.IsItem || action.Relation is "Pet" or "Duty" ? MenuTimeline.ApplyOverride(action, Options)
                    : catalog.Resolve(action.Id) with { Unlocked = true };
                demo.SetRoster(catalog.PreviewRoster(sample), true);
                Simulate(sample, MenuActionStage.Confirmed, Now, useSamples: false);
            }
        }
        ImGui.TextWrapped("Leave the display name empty to use its original mapping. Overrides follow the action ID across level sync and plugin updates.");
        if (ImGui.Button("Reload catalogue")) RefreshMapping();
        ImGui.TextWrapped(catalog.PathOnDisk);
    }

    // Keep edits accessible after leaving a duty, switching pets or using the last item.
    // Stored identifiers are for display only. Do not query live action state with them.
    private IEnumerable<MenuEntry> EditedEntries()
    {
        foreach (var e in catalog.All)
            if (Options.Overrides.ContainsKey(e.Key)) yield return e;
        foreach (var key in Options.Overrides.Keys.OrderBy(x => x))
        {
            if (key.StartsWith("action:", StringComparison.Ordinal))
            {
                if (!uint.TryParse(key.AsSpan(7), out uint action) || action == 0 || catalog.Contains(action)) continue;
                yield return catalog.Entries.FirstOrDefault(e => e.Key == key) ??
                    new(action, $"Action {action}", MenuCategory.Reaction, Relation: "Duty", Available: false);
                continue;
            }
            bool pet = key.StartsWith("pet:", StringComparison.Ordinal);
            if (!pet && !key.StartsWith("item:", StringComparison.Ordinal)) continue;
            if (!uint.TryParse(key.AsSpan(pet ? 4 : 5), out var id) || id == 0) continue;
            var existing = catalog.Entries.FirstOrDefault(e => e.Key == key);
            yield return existing ?? (pet ? new(id, $"Pet command {id}", MenuCategory.Summon, Relation: "Pet")
                : new(id, $"Item {id}", MenuCategory.Items, Quantity: 0, Relation: "Item", IsItem: true));
        }
    }

    private static void ToggleFilter(string label, ref bool enabled) => ImGui.Checkbox(label, ref enabled);

    private void Diagnostics()
    {
        ImGui.TextColored(Gold, "Last live action");
        ImGui.TextWrapped(live.Last);
        if (live.LastEntry is { } e)
        {
            ImGui.TextWrapped(lastObservation);
            ImGui.TextWrapped(e.Relation + "  " + e.Detail);
            if (ImGui.Button("Copy last action")) ImGui.SetClipboardText(live.Last + " / " + lastObservation + " / " + e.Detail);
        }
        ImGui.Separator();
        ImGui.TextWrapped(observer.Status);
        ImGui.TextWrapped(catalog.Status);
        if (catalog.Mode.Length > 0) ImGui.TextWrapped(catalog.Mode);
        ImGui.TextWrapped(renderer.Status);
        ImGui.TextWrapped(audio.Status);
        ImGui.TextWrapped(areas.Status);
        ImGui.TextWrapped(areas.CurrentLocation);
        ImGui.TextWrapped("The demo uses sample events. It never issues gameplay commands.");
    }
}
