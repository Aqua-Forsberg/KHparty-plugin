using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace KingdomHeartsPlugin.Commands;

// A transformed character has a fixed hotbar independent of the player's
// underlying job, synced level, unlocks and regular inventory.
internal sealed class RoleplayKit(int transform, string character)
{
    public int Transform { get; } = transform;
    public string Character { get; } = character;
    public Dictionary<uint, MenuEntry> Actions { get; } = new();
    public List<List<MenuEntry>> Buttons { get; } = new();
    public uint LimitBreakId { get; private set; }

    public void Add(MenuEntry entry, int step)
    {
        Actions.Add(entry.Id, entry);
        if (entry.IsLimitBreak) LimitBreakId = entry.Id;
        int slot = entry.RoleplaySlot;
        if (slot == 0) return; // Scripted duty prompt, never a permanent button.
        if (slot == Buttons.Count + 1) Buttons.Add(new());
        if (slot != Buttons.Count || step != Buttons[^1].Count + 1)
            throw new InvalidDataException($"Invalid button order for {Character} ({Transform})");
        Buttons[^1].Add(entry);
    }

    // Keep the concrete action ID for observation, even if the button already
    // advanced. The client can expose either an adjusted ID or the preceding hit.
    public List<MenuEntry> Roster(uint previous, Func<uint, uint> adjust, Func<uint, bool> available,
        Func<MenuEntry, MenuEntry> apply)
    {
        var result = new List<MenuEntry>(Buttons.Count);
        foreach (var button in Buttons)
        {
            var entry = button[0];
            if (button.Count > 1)
            {
                uint adjusted = adjust(entry.Id);
                for (int i = 1; i < button.Count; i++)
                {
                    if (button[i].Id == adjusted) { entry = button[i]; break; }
                    if (button[i - 1].Id == previous) entry = button[i];
                }
            }
            result.Add(apply(entry with { Available = available(entry.Id) }));
        }
        return result;
    }
}

internal sealed class MenuRoleplay
{
    public Dictionary<int, RoleplayKit> Kits { get; } = new();
    // Transformations can share the same hotbar. Combo route numbers
    // identify action sequences separately from Action row IDs.
    public Dictionary<uint, RoleplayKit> ByAction { get; } = new();
    public Dictionary<uint, RoleplayKit> ByRoute { get; } = new();
    public IEnumerable<MenuEntry> All => ByAction.Select(pair => pair.Value.Actions[pair.Key]);
    public RoleplayKit? Current { get; private set; }
    public bool WaitingForRole { get; private set; }

    // Prefer the transformation. Only consult EX slots or an observed local
    // action during the client's role-playing condition, never in PvP.
    public void Select(int transform, bool rolePlaying, bool pvp, Func<MenuRoleplay, RoleplayKit?>? hotbar = null)
    {
        var next = pvp ? null : Kits.GetValueOrDefault(transform);
        if (next == null && rolePlaying && !pvp) next = hotbar?.Invoke(this) ?? Current;
        Current = next;
        WaitingForRole = rolePlaying && !pvp && next == null;
    }

    public bool Identify(uint actionId)
    {
        if (!WaitingForRole || !ByAction.TryGetValue(actionId, out var kit)) return false;
        Current = kit;
        WaitingForRole = false;
        return true;
    }

    public bool CanObserve(uint id, bool normal) => Current == null ? normal : id == 3 || Current.Actions.ContainsKey(id);

    public MenuEntry? Find(uint id)
    {
        if (Current != null && Current.Actions.TryGetValue(id, out var current)) return current;
        return ByAction.TryGetValue(id, out var kit) ? kit.Actions[id] : null;
    }

    public IReadOnlyList<MenuEntry> Preview(MenuEntry sample, IReadOnlyList<MenuEntry> live, Func<MenuEntry, MenuEntry> apply)
    {
        if (sample.Relation != "Roleplay" || !ByAction.TryGetValue(sample.Id, out var kit)) return live;
        return kit.Roster(0, _ => sample.Id, _ => true, apply);
    }

    public static MenuRoleplay Read(string path)
    {
        var result = new MenuRoleplay();
        using var file = new StreamReader(path);
        if (file.ReadLine() != "Transform\tCharacter\tSlot\tRoute\tStep\tId\tName\tDisplayName\tCategory\tLimitBreak")
            throw new InvalidDataException("Invalid roleplay.tsv header");
        while (file.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#')) continue;
            string[] f = line.Split('\t');
            if (f.Length != 10 || !int.TryParse(f[0], out int transform) || transform <= 0 ||
                !int.TryParse(f[2], out int slot) || slot < 0 || !uint.TryParse(f[3], out uint route) ||
                !int.TryParse(f[4], out int step) || step < 1 || (route == 0 && step != 1) ||
                !uint.TryParse(f[5], out uint id) || id == 0 || string.IsNullOrWhiteSpace(f[1]) ||
                string.IsNullOrWhiteSpace(f[6]) || string.IsNullOrWhiteSpace(f[7]) ||
                !Enum.TryParse<MenuCategory>(f[8], out var category) || !Enum.IsDefined(category) ||
                f[9] is not ("0" or "1"))
                throw new InvalidDataException($"Invalid roleplay.tsv row for transformation {f[0]}");
            if (!result.Kits.TryGetValue(transform, out var kit))
                result.Kits.Add(transform, kit = new(transform, f[1]));
            var entry = new MenuEntry(id, f[7], category, IsLimitBreak: f[9] == "1", OriginalName: f[6],
                Relation: "Roleplay", Detail: $"{kit.Character} · form {transform}", RoleplaySlot: slot);
            kit.Add(entry, step);
            result.ByAction.TryAdd(id, kit);
            if (route != 0) result.ByRoute.TryAdd(route, kit);
        }
        if (result.Kits.Count == 0 || result.Kits.Values.Any(k => k.Buttons.Count == 0))
            throw new InvalidDataException("Empty roleplay.tsv or character hotbar");
        return result;
    }
}
