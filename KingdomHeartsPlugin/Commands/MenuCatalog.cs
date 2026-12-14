using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.Game.Gauge;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using ActionRow = Lumina.Excel.Sheets.Action;
using ItemRow = Lumina.Excel.Sheets.Item;
using PetRow = Lumina.Excel.Sheets.PetAction;

namespace KingdomHeartsPlugin.Commands;

// All live reads happen on the framework thread. The renderer only sees managed
// snapshots. Nothing here assigns a hotbar slot, targets a character or uses an action.
internal sealed class MenuCatalog
{
    private readonly Dictionary<uint, string> itemNames = new();
    private Dictionary<uint, CatalogAction> byId = new();
    private Dictionary<uint, CatalogAction[]> byJob = new();
    private MenuRoleplay roleplay = new();
    private uint previousHit;
    private readonly Dictionary<uint, MenuEntry> active = new();
    private readonly HashSet<uint> equippedBlue = new();
    private readonly Dictionary<uint, string> horns = new();
    private Dictionary<uint, string> familiars = new();
    private readonly List<MenuEntry> items = new();
    public MenuItemSession ItemSession { get; } = new();
    public MenuDutyActions Duty { get; } = new();
    private long nextActions, nextInventory;
    private uint job;
    private int level;
    private bool pvp;
    private ulong owner;
    private string loadError = "";
    public string PathOnDisk { get; }
    public IReadOnlyList<MenuEntry> Entries { get; private set; } = Array.Empty<MenuEntry>();
    public IReadOnlyList<MenuEntry> All { get; private set; } = Array.Empty<MenuEntry>();
    public uint ReadyReactionId { get; private set; }
    public string Mode { get; private set; } = "";
    public bool Empowered { get; private set; }
    public string Status { get; private set; } = "";
    public Func<MenuEntry, MenuEntry>? Transform { get; set; }
    public int RoleplayId => roleplay.Current?.Transform ?? 0;
    public uint RoleplayLimit => roleplay.Current?.LimitBreakId ?? 0;
    public bool WaitingForRole => roleplay.WaitingForRole;
    public bool Contains(uint id) => byId.ContainsKey(id) || roleplay.ByAction.ContainsKey(id);
    public bool CanObserve(uint id) => roleplay.CanObserve(id, byId.ContainsKey(id));

    public MenuCatalog(string pluginDirectory)
    {
        PathOnDisk = Path.Combine(pluginDirectory, "CommandAssets", "Catalog", "actions.tsv");
        Reload();
    }

    public void Reload()
    {
        try
        {
            var rows = CatalogAction.Read(PathOnDisk);
            var nextById = rows.ToDictionary(r => r.Id);
            var roleFile = Path.Combine(Path.GetDirectoryName(PathOnDisk)!, "roleplay.tsv");
            var nextRoleplay = File.Exists(roleFile) ? MenuRoleplay.Read(roleFile) : new MenuRoleplay();
            if (nextRoleplay.ByAction.Keys.Any(nextById.ContainsKey))
                throw new InvalidDataException("Temporary character actions overlap the job catalogue");
            var petFile = Path.Combine(Path.GetDirectoryName(PathOnDisk)!, "familiars.tsv");
            var nextFamiliars = File.Exists(petFile)
                ? File.ReadLines(petFile).Skip(1).Where(line => !string.IsNullOrWhiteSpace(line) && !line.StartsWith('#'))
                    .Select(line => line.Split('\t')).ToDictionary(fields => uint.Parse(fields[0]), fields => fields[2].Trim())
                : new Dictionary<uint, string>();
            var nextByJob = rows.SelectMany(r => r.Jobs.Distinct().Select(j => (Job: j, Row: r)))
                .GroupBy(pair => pair.Job).ToDictionary(g => g.Key, g => g.Select(x => x.Row)
                    .OrderBy(x => x.Level).ThenBy(x => x.Id).ToArray());
            byId = nextById;
            byJob = nextByJob;
            familiars = nextFamiliars;
            roleplay = nextRoleplay;
            All = rows.Select(r => r.Entry).Concat(roleplay.All).ToArray();
            Reset();
            loadError = "";
            Status = $"{rows.Length} actions loaded";
        }
        catch (Exception ex)
        {
            // An invalid edit must not erase the last successfully loaded table.
            Status = loadError = $"Action table error: {ex.Message}";
        }
    }

    public void Reset()
    {
        owner = job = ReadyReactionId = 0;
        roleplay.Select(0, false, false);
        previousHit = 0;
        level = 0;
        Mode = "";
        Empowered = false;
        nextActions = nextInventory = 0;
        items.Clear();
        active.Clear();
        Duty.Reset();
        horns.Clear();
        equippedBlue.Clear();
        Entries = Array.Empty<MenuEntry>();
    }

    private MenuEntry Apply(MenuEntry e) => Transform?.Invoke(e) ?? e;

    public IReadOnlyList<MenuEntry> PreviewRoster(MenuEntry sample) => roleplay.Preview(sample, Entries, Apply);

    // The EX hotbars can be ready before TransformationId. Never infer a
    // character from a normal job bar, a pet or another actor's actions.
    private static unsafe RoleplayKit? TemporaryHotbar(MenuRoleplay roleplay)
    {
        var bars = RaptureHotbarModule.Instance();
        if (bars == null || !bars->ModuleReady) return null;
        for (int i = 0; i < 2; i++)
        {
            var slots = i == 0 ? bars->PetHotbar.Slots : bars->PetCrossHotbar.Slots;
            foreach (ref readonly var slot in slots)
            {
                var kit = slot.CommandType switch
                {
                    RaptureHotbarModule.HotbarSlotType.Action => roleplay.ByAction.GetValueOrDefault(slot.CommandId),
                    RaptureHotbarModule.HotbarSlotType.PvPCombo => roleplay.ByRoute.GetValueOrDefault(slot.CommandId),
                    _ => null
                };
                if (kit != null) return kit;
            }
        }
        return null;
    }

    public void IdentifyRole(uint actionId)
    {
        // A first input can also arrive before either bar is populated.
        if (!roleplay.Identify(actionId)) return;
        nextActions = 0;
        Update();
    }

    public unsafe void Update()
    {
        var state = KingdomHeartsPlugin.PlayerState;
        var cs = KingdomHeartsPlugin.Cs;
        var player = KingdomHeartsPlugin.Ot.LocalPlayer;
        if (!cs.IsLoggedIn || !state.IsLoaded || player == null || player.Address == 0 ||
            KingdomHeartsPlugin.Conditions[ConditionFlag.BetweenAreas] ||
            KingdomHeartsPlugin.Conditions[ConditionFlag.BetweenAreas51])
        {
            if (owner != 0 || Entries.Count != 0) Reset();
            return;
        }
        long now = Environment.TickCount64;
        ItemSession.Bind(state.ContentId);
        int currentLevel = state.IsLevelSynced ? state.EffectiveLevel : state.Level;
        if (owner != state.ContentId || job != state.ClassJob.RowId || level != currentLevel || pvp != cs.IsPvP)
        {
            Reset();
            owner = state.ContentId;
            job = state.ClassJob.RowId;
            level = currentLevel;
            pvp = cs.IsPvP;
        }
        Duty.EndFrame();
        if (now + 100 < nextActions) return; // Back off after an unavailable catalogue.
        try
        {
            // Read slot identities even between roster refreshes. An action can
            // be granted and pressed in the same frame, including outside duties.
            var duty = DutyActionManager.GetInstanceIfReady();
            var manager = ActionManager.Instance();
            if (manager == null) { Reset(); return; }
            var oldRole = roleplay.Current;
            roleplay.Select(((BattleChara*)player.Address)->TransformationId,
                KingdomHeartsPlugin.Conditions[ConditionFlag.RolePlaying], pvp, TemporaryHotbar);
            var role = roleplay.Current;
            uint hit = role != null && manager->Combo.Timer > 0 ? manager->Combo.Action : 0;
            if (role != oldRole || previousHit != hit)
            {
                previousHit = hit;
                nextActions = nextInventory = 0;
            }
            uint SlotId(ushort slot)
            {
                if (duty == null || !duty->ActionsPresent) return 0;
                uint id = DutyActionManager.GetDutyActionId(slot);
                return MenuDutySlot.ValidId(id) ? id : 0;
            }
            uint Adjust(uint id)
            {
                if (id == 0) return 0;
                uint adjusted = manager->GetAdjustedActionId(id);
                return MenuDutySlot.ValidId(adjusted) ? adjusted : id;
            }
            uint one = SlotId(0), two = SlotId(1);
            uint adjustedOne = Adjust(one), adjustedTwo = Adjust(two);
            if (now < nextActions && !Duty.Changed(one, two, adjustedOne, adjustedTwo)) return;
            nextActions = now + 100;
            var ui = UIState.Instance();
            if (ui == null) { Reset(); return; }
            if (role == null && job == 36)
            {
                equippedBlue.Clear();
                foreach (uint id in manager->BlueMageActions)
                    if (id != 0) equippedBlue.Add(id);
            }
            if (role == null && job == 43) ReadBattlehorns(manager);
            Mode = "";
            Empowered = false;
            uint danceStep = role == null ? ReadMode(manager) : 0;
            uint partyLimit = 0;
            bool limitCharged = false;
            var gauge = LimitBreakController.Instance();
            if (role == null && !pvp && gauge != null && !gauge->IsPvP && job != 0)
            {
                var classJob = state.ClassJob.Value;
                partyLimit = MenuCatalogRules.LimitTier(gauge->BarCount, gauge->CurrentUnits, gauge->BarUnits) switch
                {
                    1 => classJob.LimitBreak1.RowId,
                    2 => classJob.LimitBreak2.RowId,
                    3 => classJob.LimitBreak3.RowId,
                    _ => 0u
                };
                limitCharged = gauge->CurrentUnits >= gauge->BarUnits;
            }
            var sheet = KingdomHeartsPlugin.Dm.GetExcelSheet<ActionRow>();
            bool Learned(CatalogAction row)
            {
                if (!sheet.TryGetRow(row.Id, out var action)) return false;
                if (!pvp && row.Entry.IsLimitBreak && row.Id != partyLimit) return false;
                if (job == 36 && row.Relation == "Learned" && !equippedBlue.Contains(row.Id)) return false;
                if (job == 43 && MenuCatalogRules.BattlehornSlot(row.Id) >= 0 && !horns.ContainsKey(row.Id)) return false;
                if (row.Family == "Crucible" && !Available(row.Id)) return false;
                uint link = action.UnlockLink.RowId;
                return link == 0 || ui->IsUnlockLinkUnlockedOrQuestCompleted(link);
            }
            bool Available(uint id) => (id != partyLimit || limitCharged) && manager->GetActionStatus(ActionType.Action, id) == 0;
            var candidates = byJob.GetValueOrDefault(job, Array.Empty<CatalogAction>());
            var list = role != null ? role.Roster(hit, Adjust, Available, Apply)
                : MenuCatalogRules.Active(candidates, job, level, pvp, Learned,
                    id => manager->GetAdjustedActionId(id), Available, e => Apply(WithFamiliar(e)));
            // Sprint is a shared general action, separate from the EX hotbar.
            if (role != null && byId.TryGetValue(3, out var sprint))
                list.Add(Apply(sprint.Entry with { Available = Available(3) }));
            MenuDutySlot ReadSlot(int index, uint id, uint adjusted)
            {
                if (duty == null || id == 0 || !sheet.TryGetRow(adjusted, out var row) || row.Name.IsEmpty) return default;
                bool ready = MenuDutySlot.HasUses(duty->MaxCharges[index], duty->CurCharges[index]) &&
                    manager->GetActionStatus(ActionType.Action, adjusted) == 0;
                string name = row.Name.ToString();
                var entry = Apply(new(adjusted, name, MenuCategory.Reaction, Available: ready, OriginalName: name,
                    Relation: "Duty", Detail: index == 0 ? "Duty Action I" : "Duty Action II"));
                return new(id, entry);
            }
            Duty.Set(ReadSlot(0, one, adjustedOne), ReadSlot(1, two, adjustedTwo));
            Duty.MergeInto(list);
            active.Clear();
            ReadyReactionId = 0;
            foreach (var e in list)
            {
                active[e.Id] = e;
                if (e.Relation == "Duty") continue; // Duty.Ready chooses just one after pending inputs.
                if (!e.CanShowReady || e.Id is 16155 or 29106 or 35920 or 39183) continue;
                // Dance steps share a usable state. The gauge supplies the actual
                // next step, even when the game highlights several buttons.
                if (e.Id is >= 15999 and <= 16002)
                {
                    if (e.Id == danceStep) ReadyReactionId = e.Id;
                    continue;
                }
                if (danceStep != 0) continue;
                bool highlighted = manager->IsActionHighlighted(ActionType.Action, e.Id);
                if (highlighted) { ReadyReactionId = e.Id; continue; }
                if (ReadyReactionId == 0) ReadyReactionId = e.Id;
            }
            if (role != null) items.Clear();
            else if (now >= nextInventory)
            {
                nextInventory = now + 250;
                ReadBagItems(manager);
            }
            foreach (var item in items) list.Add(Apply(item));
            if (!list.SequenceEqual(Entries)) Entries = list.ToArray();
            Status = loadError.Length > 0 ? loadError :
                role != null ? $"{role.Character} · form {RoleplayId} · {role.Buttons.Count} buttons · {role.Actions.Count} actions" :
                $"{byId.Count} mapped · job {job} · Lv. {level}{(state.IsLevelSynced ? " synced" : "")} · {active.Count} actions · {items.Count} items";
        }
        catch (Exception ex)
        {
            ReadyReactionId = 0;
            Mode = "";
            Empowered = false;
            Entries = Array.Empty<MenuEntry>();
            active.Clear();
            Duty.Reset();
            nextActions = now + 2000;
            Status = $"Command list unavailable: {ex.Message}";
        }
    }

    private unsafe uint ReadMode(ActionManager* manager)
    {
        Mode = "";
        Empowered = false;
        var gauges = JobGaugeManager.Instance();
        if (gauges == null || gauges->ClassJobId != job || pvp) return 0;
        uint step = 0;
        string preparation = "";
        switch (job)
        {
            case 38:
                step = gauges->Dancer.CurrentStep switch
                {
                    DanceStep.Emboite => 15999, DanceStep.Entrechat => 16000,
                    DanceStep.Jete => 16001, DanceStep.Pirouette => 16002, _ => 0
                };
                break;
            case 42:
                var paint = gauges->Pictomancer;
                if (paint.CanvasFlags != 0) preparation = paint.CanvasFlags.ToString();
                if (paint.MooglePortraitReady || paint.MadeenPortraitReady)
                {
                    if (preparation.Length != 0) preparation += " · ";
                    preparation += paint.MadeenPortraitReady ? "Madeen" : "Moogle";
                }
                break;
            case 40 when gauges->Sage.EukrasiaActive: Mode = "Eukrasia"; break;
            case 23 when gauges->Bard.SongTimer > 0:
                // Ignore previous-song and coda bits in the same gauge byte.
                const SongFlags songs = SongFlags.MagesBallad | SongFlags.ArmysPaeon | SongFlags.WanderersMinuet;
                Mode = (gauges->Bard.SongFlags & songs) switch
                {
                    SongFlags.MagesBallad => "Mage's Ballad",
                    SongFlags.ArmysPaeon => "Army's Paeon",
                    SongFlags.WanderersMinuet => "Wanderer's Minuet",
                    _ => ""
                };
                break;
            case 26 or 27:
                var summon = gauges->Summoner;
                Mode = MenuCatalogRules.SummonerMode(summon.SummonTimer > 0,
                    manager->GetAdjustedActionId(163),
                    summon.AttunementTimer > 0 ? manager->GetAdjustedActionId(25883) : 0,
                    manager->GetAdjustedActionId(25800));
                break;
            case 31 when gauges->Machinist.OverheatTimeRemaining > 0: Mode = "Overheated"; break;
            case 25:
                var blm = gauges->BlackMage;
                if (blm.AstralStacks > 0) Mode = $"Astral Fire {blm.AstralStacks}";
                if (blm.UmbralStacks > 0) Mode = $"Umbral Ice {blm.UmbralStacks}";
                break;
            case 39 when gauges->Reaper.EnshroudedTimeRemaining > 0: Mode = "Enshrouded"; break;
            case 41 when gauges->Viper.ReawakenedTimer > 0: Mode = "Reawakened"; break;
            case 22 when gauges->Dragoon.LotdTimer > 0: Mode = "Life of the Dragon"; break;
            case 43 when gauges->Beastmaster.CurrentAffinity != BeastmasterAffinity.None:
                preparation = gauges->Beastmaster.CurrentAffinity.ToString();
                break;
        }
        if (Mode.Length == 0 && KingdomHeartsPlugin.Ot.LocalPlayer is { } actor)
        {
            foreach (var status in actor.StatusList)
            {
                if (status == null || status.StatusId == 0 || status.SourceId != actor.EntityId) continue;
                var mode = MenuCatalogRules.StatusMode(job, status.StatusId);
                if (mode.Length == 0) continue;
                Mode = mode;
                // Hammer Time takes precedence over other overlapping Muse windows.
                if (job != 42 || status.StatusId == 3680) break;
            }
        }
        Empowered = Mode.Length > 0 || step != 0;
        if (Mode.Length == 0) Mode = preparation;
        return step;
    }

    private unsafe void ReadBattlehorns(ActionManager* manager)
    {
        horns.Clear();
        var equipped = manager->BeastmasterPets;
        foreach (var id in new uint[] { 44881, 44892, 44894 })
        {
            int slot = MenuCatalogRules.BattlehornSlot(id);
            if (slot >= equipped.Length || equipped[slot] == 0) continue;
            horns[id] = familiars.GetValueOrDefault(equipped[slot], "");
        }
    }

    private MenuEntry WithFamiliar(MenuEntry entry) => horns.TryGetValue(entry.Id, out var familiar) && !string.IsNullOrWhiteSpace(familiar)
        ? entry with { Name = familiar, Detail = entry.Detail + " · " + entry.OriginalName } : entry;

    public MenuEntry Resolve(uint id, bool item = false)
    {
        if (item) return ResolveItem(id);
        if (active.TryGetValue(id, out var current)) return current;
        if (roleplay.Find(id) is { } temporary) return Apply(temporary);
        // A proc can disappear between execution and the next observation. Keep
        // the executed ID, not whatever the current button has changed back to.
        if (byId.TryGetValue(id, out var mapped))
            return Apply(WithFamiliar(mapped.Entry with { Available = false, Unlocked = false }));
        string name = $"Action {id}";
        var category = MenuCategory.Attack;
        if (KingdomHeartsPlugin.Dm.GetExcelSheet<ActionRow>().TryGetRow(id, out var row))
        {
            if (!row.Name.IsEmpty) name = row.Name.ToString();
            if (row.ActionCategory.RowId == 2) category = MenuCategory.Magic;
        }
        return Apply(new(id, name, category, Available: false, Unlocked: false,
            OriginalName: name, Relation: "Unmapped", Detail: "Client action without a table assignment"));
    }

    public MenuEntry ResolvePet(uint id)
    {
        string name = $"Pet command {id}";
        if (KingdomHeartsPlugin.Dm.GetExcelSheet<PetRow>().TryGetRow(id, out var row) && !row.Name.IsEmpty)
            name = row.Name.ToString();
        return Apply(new(id, name, MenuCategory.Summon, OriginalName: name, Relation: "Pet"));
    }

    private static readonly InventoryType[] Bags =
        { InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4 };

    private unsafe void ReadBagItems(ActionManager* manager)
    {
        if (ItemSession.Visible.Count == 0) { items.Clear(); return; }
        var inventory = InventoryManager.Instance();
        if (inventory == null) return;
        var totals = new Dictionary<uint, int>();
        foreach (var kind in Bags)
        {
            var bag = inventory->GetInventoryContainer(kind);
            if (bag == null || !bag->IsLoaded || bag->Items == null || bag->Size is < 1 or > 140) return;
            for (int i = 0; i < bag->Size; i++)
            {
                ref var slot = ref bag->Items[i];
                if (slot.IsSymbolic || slot.ItemId == 0 || slot.Quantity <= 0 ||
                    (slot.Flags & InventoryItem.ItemFlags.Collectable) != 0) continue;
                if (!itemNames.ContainsKey(slot.ItemId)) continue;
                uint id = MenuCatalogRules.ItemRaw(slot.ItemId, (slot.Flags & InventoryItem.ItemFlags.HighQuality) != 0);
                totals[id] = totals.GetValueOrDefault(id) + slot.Quantity;
            }
        }
        ItemSession.Reconcile(totals);
        items.Clear();
        foreach (uint id in ItemSession.Visible)
        {
            string name = itemNames[MenuCatalogRules.ItemBase(id)];
            items.Add(ItemEntry(id, name, totals[id], manager->GetActionStatus(ActionType.Item, id) == 0));
        }
    }

    private static MenuEntry ItemEntry(uint id, string name, int count, bool ready) =>
        new(id, id >= 1_000_000 ? name + " HQ" : name, MenuCategory.Items, Available: ready, Unlocked: count > 0,
            Quantity: count, OriginalName: name, Relation: "Item", IsItem: true);

    private unsafe MenuEntry ResolveItem(uint id)
    {
        uint baseId = MenuCatalogRules.ItemBase(id);
        if (!itemNames.TryGetValue(baseId, out var name) || name.Length == 0)
            itemNames[baseId] = name = KingdomHeartsPlugin.Dm.GetExcelSheet<ItemRow>().TryGetRow(baseId, out var row) && !row.Name.IsEmpty
                ? row.Name.ToString() : $"Item {baseId}";
        int count = -1;
        var inventory = InventoryManager.Instance();
        if (inventory != null && baseId > 0)
        {
            bool loaded = true;
            foreach (var kind in Bags)
            {
                var bag = inventory->GetInventoryContainer(kind);
                if (bag == null || !bag->IsLoaded) { loaded = false; break; }
            }
            if (loaded) count = inventory->GetInventoryItemCount(baseId, id != baseId, false, false);
        }
        // Refresh the list on the next framework update as well. A server-side
        // consumption may reach inventory after the initial action signal.
        nextInventory = 0;
        var manager = ActionManager.Instance();
        return Apply(ItemEntry(id, name, count, count > 0 && manager != null && manager->GetActionStatus(ActionType.Item, id) == 0));
    }
}
