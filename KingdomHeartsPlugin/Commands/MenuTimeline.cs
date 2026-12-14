using System;
using System.Collections.Generic;
using System.Linq;
using KingdomHeartsPlugin.Configuration;

namespace KingdomHeartsPlugin.Commands;

// The clock and sound sink are supplied by the HUD or by the replay checks.
// No game API or graphics call is involved in accepting or completing an action.
internal sealed class MenuTimeline(Action<MenuCue, long> play, MenuItemSession? items = null)
{
    private readonly Dictionary<uint, double> completed = new();
    private readonly Dictionary<MenuCategory, int> offsets = new();
    private Dictionary<MenuCategory, List<MenuEntry>> groups = new(), previousGroups = new();
    private (List<MenuEntry> Rows, int Index)? pressedSlot;
    private IReadOnlyList<MenuEntry>? roster;
    private MenuEntry? current;
    private MenuEntry? ready;
    private MenuPhase phase;
    private uint sequence, announcedDuty;
    private long serial;
    private long eventId;
    private double started, phaseAt, pageAt, mainPageAt, movedAt, themeAt, lastReject = -10, lastMove = -10;
    private float from, castDuration;
    private int selected;
    private string theme = "", submenu = "";
    private bool alternate;
    private bool inParty, startingAlternate;
    private string lastRejected = "";
    private MenuCategory? activeGroup;
    private int first, total;
    private const int SubmenuCapacity = 6;
    private MenuRow[] mainRows = [], rows = [];
    private bool resetCursor;
    private bool dirty = true;
    private bool attackNames;
    public string Last { get; private set; } = "Waiting for a player action";
    public MenuEntry? LastEntry { get; private set; }
    public bool Active => current != null;

    public void SetParty(bool value)
    {
        if (inParty != value) { inParty = value; dirty = true; }
    }

    public void SetStartingPage(bool value, double now, bool sound = false)
    {
        // The controller reads the preference every frame. Reapplying the
        // same preference must not undo the last menu the player opened.
        if (startingAlternate == value) return;
        startingAlternate = value;
        if (current != null || alternate == value) return;
        eventId = ++serial;
        Navigate(null, value, now, sound);
    }

    public void Reset(bool keepPage = false)
    {
        completed.Clear();
        offsets.Clear();
        groups.Clear();
        previousGroups.Clear();
        pressedSlot = null;
        roster = null;
        current = ready = LastEntry = null;
        sequence = announcedDuty = 0;
        submenu = "";
        phase = MenuPhase.Idle;
        if (!keepPage) startingAlternate = alternate = false;
        selected = 0;
        from = 0;
        lastReject = lastMove = -10;
        phaseAt = started = pageAt = mainPageAt = movedAt = 0;
        resetCursor = true;
        activeGroup = null;
        Last = "Waiting for a player action";
        dirty = true;
    }

    public static MenuEntry ApplyOverride(MenuEntry e, CommandSettings settings)
    {
        if (settings.Overrides.TryGetValue(e.Key, out var change) && change != null)
        {
            if (Enum.TryParse<MenuCategory>(change.Category, true, out var cat) && Enum.IsDefined(cat))
                e = e with { Category = cat };
            if (!string.IsNullOrWhiteSpace(change.Alias)) e = e with { Name = change.Alias.Trim() };
        }
        if (e.Category == MenuCategory.Reaction && !settings.Reactions)
            e = e with { Category = MenuCategory.Attack };
        return e;
    }

    public void SetRoster(IReadOnlyList<MenuEntry> entries, bool force = false)
    {
        if (!force && ReferenceEquals(roster, entries)) return;
        roster = entries;
        // The controller refreshes the roster before delivering pending inputs.
        // Keep one previous snapshot in case a combo button has already changed.
        (groups, previousGroups) = (previousGroups, groups);
        groups.Clear();
        foreach (var e in entries)
        {
            if (!e.Unlocked) continue;
            if (!groups.TryGetValue(e.Category, out var list)) groups[e.Category] = list = new();
            list.Add(e);
        }
        dirty = true;
    }

    public void RefreshItemStock(IReadOnlyList<uint> inStock)
    {
        if (phase != MenuPhase.Confirmed || current is not { IsItem: true } item ||
            item.Quantity == 0 || inStock.Contains(item.Id)) return;
        current = item with { Quantity = 0 };
        dirty = true;
    }

    public void SetReaction(MenuEntry? action, double now)
    {
        if (action?.CanShowReady != true) action = null;
        // A cooldown or target change can briefly hide a duty button.
        // Restoring the same button leaves the ready chime silent.
        if (action != null && ready?.Key != action.Key)
        {
            bool duty = action.Relation == "Duty";
            if ((!duty || action.Id != announcedDuty) && (current?.Key != action.Key || (!duty && Final(phase))))
                play(MenuCue.ReactionReady, ++serial);
            if (duty) announcedDuty = action.Id;
        }
        ready = action;
    }

    private float Cursor(double now)
    {
        float t = Math.Clamp((float)(now - movedAt) / .115f, 0, 1);
        return from + (selected - from) * (1 - (1 - t) * (1 - t) * (1 - t));
    }

    private void Navigate(MenuCategory? group, bool second, double now, bool sound)
    {
        if (activeGroup == group && alternate == second) return;
        bool switchPage = alternate != second;
        // Start the flip on the first observation, even if an instant command
        // opens a popup in that frame. Later stages must not restart it.
        if (switchPage) mainPageAt = now;
        if (activeGroup != group) resetCursor = true;
        activeGroup = group;
        submenu = group?.ToString() ?? "";
        alternate = second;
        pageAt = group.HasValue ? now : mainPageAt;
        dirty = true;
        if (sound)
        {
            if (switchPage) play(MenuCue.Page, eventId);
            else if (group.HasValue) play(MenuCue.Open, eventId);
        }
    }

    private static bool IsSubmenu(MenuCategory cat) => cat is not (MenuCategory.Attack or MenuCategory.Reaction);
    private static bool IsSecond(MenuCategory cat) => cat is MenuCategory.Summon or MenuCategory.Limit;
    private static bool Final(MenuPhase p) => p is MenuPhase.Confirmed or MenuPhase.Unavailable or MenuPhase.Cancelled;

    private static int FindSlot(List<MenuEntry>? rows, MenuEntry entry)
    {
        if (rows == null) return -1;
        return rows.FindIndex(e => (e.Id == entry.Id && e.Key == entry.Key) ||
            (entry.RoleplaySlot > 0 && e.RoleplaySlot == entry.RoleplaySlot));
    }

    private void RememberSlot(MenuEntry entry)
    {
        // A second press while the same action is flashing should not move it.
        if (pressedSlot != null && current?.Category == entry.Category && current.Key == entry.Key) return;
        pressedSlot = null;
        if (entry.IsItem || !IsSubmenu(entry.Category)) return;
        var rows = groups.GetValueOrDefault(entry.Category);
        int index = FindSlot(rows, entry);
        if (index < 0)
        {
            rows = previousGroups.GetValueOrDefault(entry.Category);
            index = FindSlot(rows, entry);
        }
        if (index >= 0) pressedSlot = (rows!, index);
    }

    public void Observe(MenuEntry entry, MenuActionStage stage, uint seq, float duration, double now, CommandSettings settings)
    {
        if (seq != 0 && completed.TryGetValue(seq, out var done) && now - done < 10) return;
        if (entry.IsFailure && stage == MenuActionStage.Confirmed) stage = MenuActionStage.Unavailable;
        var next = stage switch
        {
            MenuActionStage.Queued => MenuPhase.Queued,
            MenuActionStage.Casting => MenuPhase.Casting,
            MenuActionStage.Confirmed => MenuPhase.Confirmed,
            MenuActionStage.Cancelled => MenuPhase.Cancelled,
            MenuActionStage.Unavailable => MenuPhase.Unavailable,
            _ => MenuPhase.Selecting,
        };
        bool same = current?.Key == entry.Key && (seq == 0 || sequence == 0 || seq == sequence);
        if (same && !Final(phase) && (next == phase ||
            (next == MenuPhase.Selecting && phase is MenuPhase.Queued or MenuPhase.Casting) ||
            (next == MenuPhase.Queued && phase == MenuPhase.Casting)))
        {
            if (seq != 0) sequence = seq;
            return;
        }
        if (same && phase == MenuPhase.Queued && next == MenuPhase.Unavailable && (seq == 0 || seq == sequence))
            return; // Another press of the queued key is not a failed execution.
        if (next == MenuPhase.Cancelled && current != null && !same) return;
        if (next == MenuPhase.Unavailable && entry.Key == lastRejected && now - lastReject < .24) return;
        if (Final(next) && seq != 0)
        {
            if (completed.Count >= 128)
                foreach (uint k in completed.Where(p => now - p.Value > 10).Select(p => p.Key).ToArray()) completed.Remove(k);
            completed[seq] = now;
        }
        bool newAction = !same || Final(phase);
        if (newAction)
        {
            eventId = ++serial;
            started = now;
            sequence = seq;
            castDuration = 0;
        }
        else if (seq != 0) sequence = seq;
        if (next == MenuPhase.Casting) castDuration = Math.Max(.01f, duration);
        phase = next;
        phaseAt = now;
        var cat = entry.Category;
        // Opening a submenu selects its page, even on cancellation or failure.
        // Attack and Reaction belong to both pages.
        bool hasSubmenu = IsSubmenu(cat);
        bool second = hasSubmenu ? IsSecond(cat) : alternate;
        bool inGroup = activeGroup == cat;
        if (newAction || current?.Category != cat) RememberSlot(entry);
        current = LastEntry = entry;
        Last = $"{stage} • {entry.Key} • {(string.IsNullOrEmpty(entry.OriginalName) ? entry.Name : entry.OriginalName)} → {cat} / {entry.Name}";
        if (newAction)
        {
            if (now - lastMove >= .095 && phase is not (MenuPhase.Cancelled or MenuPhase.Unavailable))
            {
                if (inGroup || !hasSubmenu || alternate == second) play(MenuCue.Move, eventId);
                lastMove = now;
            }
            // Briefly show the parent selection for an attempted input. An instant
            // execution can skip straight to the result, without queuing a replay.
            if (hasSubmenu && (inGroup || !settings.Animated || Final(next) || next == MenuPhase.Casting))
                Navigate(cat, second, now, true);
            else Navigate(null, second, now, true);
        }
        if (hasSubmenu && activeGroup != cat && (Final(next) || next == MenuPhase.Casting))
            Navigate(cat, second, now, true);
        dirty = true;
        switch (next)
        {
            case MenuPhase.Confirmed when entry.Relation == "Mudra":
                // A sign is preparatory. Reserve confirmation for the actual ninjutsu.
                break;
            case MenuPhase.Confirmed:
                play(entry.IsLimitBreak ? MenuCue.LimitBreak : cat switch
                {
                    MenuCategory.Drive => MenuCue.Drive,
                    MenuCategory.Limit => MenuCue.Limit,
                    MenuCategory.Summon => MenuCue.Summon,
                    MenuCategory.Reaction => MenuCue.ReactionConfirm,
                    _ => MenuCue.Confirm,
                }, eventId);
                break;
            case MenuPhase.Cancelled:
                play(MenuCue.Cancel, eventId);
                break;
            case MenuPhase.Unavailable:
                lastReject = now;
                lastRejected = entry.Key;
                play(MenuCue.Unavailable, eventId);
                break;
        }
    }

    public MenuFrame Frame(double now, string design, CommandSettings settings, MenuCast? liveCast = null)
    {
        if (theme != design) { theme = design; themeAt = now; }
        if (current != null)
        {
            float hold = phase switch
            {
                MenuPhase.Casting => Math.Max(1, castDuration + 1.5f),
                MenuPhase.Selecting => 1.5f,
                MenuPhase.Queued => 3,
                MenuPhase.Confirmed when current.Relation == "Duty" && ready != null => .5f,
                MenuPhase.Confirmed when current is { Category: MenuCategory.Reaction, PressOnly: true }
                    && ready?.Relation == "Duty" => .5f,
                // Give a new dance step the strip immediately after the previous flash.
                MenuPhase.Confirmed when current.Category == MenuCategory.Reaction && ready != null => .18f,
                MenuPhase.Cancelled or MenuPhase.Unavailable => .48f,
                _ => settings.HoldSeconds + (current.IsLimitBreak ? .65f : 0),
            };
            if (now - phaseAt > hold)
            {
                if (activeGroup.HasValue && phase == MenuPhase.Confirmed) play(MenuCue.Cancel, ++serial);
                current = null;
                pressedSlot = null;
                phase = MenuPhase.Idle;
                phaseAt = now;
                Navigate(null, alternate, now, false);
                dirty = true;
            }
            else if (IsSubmenu(current.Category) && activeGroup == null && now - started >= .075)
                Navigate(current.Category, IsSecond(current.Category), now, true);
        }
        if (dirty || attackNames != settings.ShowAttackName)
        {
            attackNames = settings.ShowAttackName;
            Rebuild(now);
        }
        bool reactionSelected = current?.Category == MenuCategory.Reaction;
        // A failed or queued job input can be shown on its own row while
        // the earlier duty cast is still running on the green strip.
        MenuCast? background = !reactionSelected && settings.Reactions &&
            liveCast is { Active: true, DutyName: not null } activeCast ? activeCast : null;
        string reaction = settings.Reactions ? reactionSelected ? current!.Name :
            background?.DutyName ?? (settings.ReadyStrip ? ready?.Name ?? "" : "") : "";
        float elapsed = Math.Max(0, (float)(now - phaseAt));
        var displayPhase = phase;
        float progress = phase == MenuPhase.Casting ? Math.Clamp(elapsed / castDuration, 0, 1) : 0;
        // A story character can already be partway through a cast on the
        // first observed frame. Match its sequence before using client time.
        if (phase == MenuPhase.Casting && liveCast is { } cast)
        {
            bool reactionCast = reactionSelected && (current!.Relation == "Duty" || current.PressOnly);
            if ((reactionCast || current!.Relation == "Roleplay") && cast.Active && cast.Sequence == sequence)
                progress = cast.Progress;
            else if (reactionCast)
            {
                // Clear the meter as soon as the cast stops. The request tracker
                // still has a short grace period for a delayed acknowledgement.
                displayPhase = MenuPhase.Selecting;
                progress = 0;
            }
        }
        return new(theme, rows, selected, settings.Animated ? Cursor(now) : selected, alternate,
            submenu, first, total, reaction, reactionSelected, displayPhase, elapsed, (float)(now - pageAt), progress,
            current?.IsLimitBreak == true, settings.Opacity, (float)(now - themeAt),
            MainRows: mainRows, MainPageAge: (float)(now - mainPageAt), BackgroundCast: background);
    }

    private MenuRow MainRow(MenuCategory cat)
    {
        bool acting = current?.Category == cat;
        bool assigned = groups.TryGetValue(cat, out var list) && list.Count > 0;
        bool available = assigned && list!.Any(e => e.Available);
        if (acting && (current!.Unlocked || phase == MenuPhase.Confirmed))
        {
            assigned = true;
            if (phase != MenuPhase.Unavailable) available = true;
        }
        // Magic and Summon keep their normal row styling even when the job
        // has no entries for the corresponding submenu.
        if (!assigned && cat is MenuCategory.Magic or MenuCategory.Summon)
            return new(cat.ToString(), cat);
        string label = !assigned ? "?" : acting && cat == MenuCategory.Attack && attackNames ? current!.Name : cat.ToString();
        return new(label, cat, available, assigned);
    }

    private void Rebuild(double now)
    {
        dirty = false;
        int previousLength = rows.Length;
        mainRows =
        [
            MainRow(MenuCategory.Attack),
            MainRow(alternate ? MenuCategory.Summon : MenuCategory.Magic),
            // A visual row only. There is deliberately no Party submenu or input.
            alternate ? new(inParty ? "Party" : "?", MenuCategory.Items, inParty, inParty) : MainRow(MenuCategory.Items),
            MainRow(alternate ? MenuCategory.Limit : MenuCategory.Drive)
        ];
        int target = 0;
        if (activeGroup is { } cat && current != null)
        {
            groups.TryGetValue(cat, out var list);
            int index = FindSlot(list, current);
            // An adjusted button can disappear or return as a separate follow-up.
            // Finish this input at its original position without adding a row.
            if (pressedSlot is { } slot && index != slot.Index)
                (list, index) = slot;
            else if (index >= 0 && !current.IsItem)
                pressedSlot = (list!, index);
            int count = list?.Count ?? 0;
            // Keep a just-used proc, spent item or transformed spell visible for
            // its confirmation even if the new game state has already removed it.
            bool transient = index < 0;
            if (transient)
            {
                // A restocked item can precede its bag update, and the final
                // zero flash can outlive it. Both belong in the original slot.
                index = count++;
                if (current.IsItem && items != null && list != null)
                {
                    int rank = items.Rank(current.Id);
                    int next = list.FindIndex(e => e.IsItem && items.Rank(e.Id) > rank);
                    if (next >= 0) index = next;
                }
                else if (current.RoleplaySlot > 0 && list != null)
                {
                    // A finishing spell can turn back into a physical button.
                    int next = list.FindIndex(e => e.RoleplaySlot > current.RoleplaySlot);
                    if (next >= 0) index = next;
                }
            }
            total = count;
            int visible = Math.Min(count, SubmenuCapacity);
            first = Math.Clamp(offsets.GetValueOrDefault(cat), Math.Max(0, index + 1 - visible), Math.Min(index, count - visible));
            offsets[cat] = first;
            target = index - first;
            rows = new MenuRow[visible];
            for (int i = 0; i < visible; i++)
            {
                int n = first + i;
                int source = transient && n > index ? n - 1 : n;
                var e = n == index ? current : list![source];
                int quantity = n == index && !transient && e.Quantity != 0 ? list![source].Quantity : e.Quantity;
                rows[i] = new(e.Name, cat, n == index ? phase is not (MenuPhase.Unavailable or MenuPhase.Cancelled) : e.Available, true, quantity);
            }
        }
        else
        {
            first = 0;
            rows = mainRows;
            total = rows.Length;
            target = current?.Category switch
            {
                MenuCategory.Magic or MenuCategory.Summon => 1,
                MenuCategory.Items => 2,
                MenuCategory.Drive or MenuCategory.Limit => 3,
                _ => 0,
            };
        }
        // Rows are bottom-aligned. Never interpolate from an index belonging
        // to a different layer or from a row that just disappeared.
        if (resetCursor || previousLength != rows.Length)
        {
            resetCursor = false;
            from = selected = target;
            movedAt = now;
            return;
        }
        if (selected == target) return;
        from = Cursor(now);
        movedAt = now;
        selected = target;
    }
}
