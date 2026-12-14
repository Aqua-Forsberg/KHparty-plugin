using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace KingdomHeartsPlugin.Commands;

// Keep action IDs, visible labels and progression independent. The installed client
// selects the current rank or transformed button. The table never casts an action.
internal sealed record CatalogAction(MenuEntry Entry, uint[] Jobs, int Level, uint Unlock,
    string Relation, uint Parent, bool Pvp, string Family, string Kind)
{
    public uint Id => Entry.Id;
    public bool Conditional => Relation is "Conditional" or "FollowUp" || Relation == "LimitBreak" && Parent != 0;

    public static CatalogAction[] Read(string path)
    {
        using var file = new StreamReader(path);
        var header = file.ReadLine()?.Split('\t') ?? throw new InvalidDataException("Empty action table");
        var columns = header.Select((name, i) => (name, i)).ToDictionary(x => x.name.Trim(), x => x.i, StringComparer.OrdinalIgnoreCase);
        var result = new List<CatalogAction>();
        var ids = new HashSet<uint>();
        int lineNumber = 1;
        while (file.ReadLine() is { } line)
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#')) continue;
            var cells = line.Split('\t');
            string Cell(string field) => columns.TryGetValue(field, out var i) && i < cells.Length
                ? cells[i].Trim() : throw new InvalidDataException($"Missing {field} at line {lineNumber}");
            uint Number(string field) => uint.TryParse(Cell(field), NumberStyles.None, CultureInfo.InvariantCulture, out var n)
                ? n : throw new InvalidDataException($"Invalid {field} at line {lineNumber}");
            uint id = Number("Id");
            string alias = Cell("DisplayName"), name = Cell("Name"), family = Cell("Family"), relation = Cell("Relation");
            if (id == 0 || !ids.Add(id) || string.IsNullOrEmpty(name) ||
                !Enum.TryParse<MenuCategory>(Cell("Category"), true, out var category) || !Enum.IsDefined(category))
                throw new InvalidDataException($"Invalid or duplicate action at line {lineNumber}");
            var jobs = Cell("Jobs").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(s => uint.Parse(s, CultureInfo.InvariantCulture)).ToArray();
            int level = checked((int)Number("Level"));
            string kind = Cell("Kind");
            var entry = new MenuEntry(id, alias.Length == 0 ? name : alias, category, IsLimitBreak: relation == "LimitBreak",
                IsFailure: id == 2272, OriginalName: name, Relation: family.Equals("Mudra", StringComparison.OrdinalIgnoreCase)
                    ? "Mudra" : relation, Detail: $"{kind} · Lv. {level} · {family}");
            result.Add(new(entry, jobs, level, Number("Unlock"), relation, Number("Parent"), Cell("PvP") == "1", family, kind));
        }
        if (result.Count == 0) throw new InvalidDataException("No actions in the table");
        return result.ToArray();
    }
}

internal static class MenuCatalogRules
{
    // Each permanent chain has a single button at its first rank. Resolve that
    // button against the live player, rather than picking the highest level known
    // to the table. The client's current trait and temporary adjustments both count.
    public static List<MenuEntry> Active(IReadOnlyList<CatalogAction> jobRows, uint job, int level, bool pvp,
        Func<CatalogAction, bool> learned, Func<uint, uint> adjust, Func<uint, bool> available,
        Func<MenuEntry, MenuEntry> transform)
    {
        var allowed = new Dictionary<uint, CatalogAction>();
        foreach (var row in jobRows)
            if (row.Jobs.Contains(job) && row.Pvp == pvp && (pvp || row.Level <= level) && learned(row))
                allowed.Add(row.Id, row);
        var result = new List<MenuEntry>(allowed.Count);
        var seen = new HashSet<uint>();
        void Add(CatalogAction current, bool ready)
        {
            if (!seen.Add(current.Id)) return;
            result.Add(transform(current.Entry with { Available = ready, Unlocked = true }));
        }
        foreach (var row in allowed.Values)
        {
            // A missing quest prerequisite cannot turn a later upgrade into
            // a new, independently assignable button.
            if (row.Relation == "Upgrade" && row.Parent != 0) continue;
            if ((row.Conditional && row.Parent != 0) || row.Entry.IsFailure) continue;
            var current = allowed.GetValueOrDefault(adjust(row.Id), row);
            // A power-up can temporarily turn into its finisher. Keep the unlocked
            // original category dimmed while the other category is in use.
            if (current.Conditional && current.Entry.Category != row.Entry.Category)
                Add(row, false);
            if (!current.Entry.IsFailure) Add(current, available(current.Id));
        }
        // Some procs and follow-ups are separate inputs, with no adjusted base
        // button. Only add these when the client currently accepts them. A missing
        // learned parent (e.g. a BLU spell that isn't equipped) may not be bypassed.
        foreach (var row in allowed.Values)
        {
            if (row.Relation != "FollowUp" || row.Parent == 0 || seen.Contains(row.Id) || row.Entry.IsFailure) continue;
            if (!allowed.ContainsKey(row.Parent)) continue;
            if (available(row.Id)) Add(row, true);
        }
        return result;
    }

    public static int BattlehornSlot(uint id) => id switch { 44881 => 0, 44892 => 1, 44894 => 2, _ => -1 };

    // Hide the party button without a gauge. During the initial fill, display
    // the first tier dimmed. A partially filled second bar is still a tier 1 LB.
    public static int LimitTier(int bars, int units, int perBar) => bars <= 0 || perBar <= 0
        ? 0 : Math.Clamp(units / perBar, 1, Math.Min(3, bars));

    // The summon button can already advertise the *next* phase during a trance.
    // Identify the present one by its active timer and the current Ruin replacement.
    public static string SummonerMode(bool summoning, uint ruin, uint gemshine, uint trance) =>
        gemshine switch
        {
            25808 or 25811 or 25817 or 25823 => "Ruby Attunement",
            25809 or 25812 or 25818 or 25824 => "Topaz Attunement",
            25810 or 25813 or 25819 or 25825 => "Emerald Attunement",
            _ when !summoning => "",
            _ when ruin == 36994 => "Solar Bahamut",
            _ when ruin == 16514 => "Phoenix",
            _ when ruin == 25820 => trance == 3581 ? "Dreadwyrm Trance" : "Bahamut",
            _ when trance == 25800 => "Aethercharge",
            _ => ""
        };

    // PvE Status sheet IDs, scoped to the local caster's job. A party member's
    // raid buff must not be presented as activation of this character's Drive.
    public static string StatusMode(uint job, uint status) => (job, status) switch
    {
        (1 or 19, 76) => "Fight or Flight",
        (19, 1368 or 1369) => "Requiescat",
        (2 or 20, 110) => "Perfect Balance",
        (20, 1181) => "Riddle of Fire",
        (20, 2687) => "Riddle of Wind",
        (3 or 21, 86) => "Berserk",
        (21, 1177) => "Inner Release",
        (4 or 22, 1864) => "Lance Charge",
        (5 or 23, 125) => "Raging Strikes",
        (24, 157) => "Presence of Mind",
        (24, 1872) => "Temperance",
        (25, 737) => "Ley Lines",
        (25, 1211) => "Triplecast",
        (28, 791) => "Dissipation",
        (28, 3884) => "Seraphism",
        (30, 497) => "Kassatsu",
        (30, 1186) => "Ten Chi Jin",
        (32, 742) => "Blood Weapon",
        (32, 1972 or 3836) => "Delirium",
        (33, 841) => "Lightspeed",
        (33, 1892) => "Neutral Sect",
        (34, 1233) => "Meikyo Shisui",
        (35, 3875) => "Magicked Swordplay",
        (35, 1239) => "Embolden",
        (36, 1718) => "Waxing Nocturne",
        (37, 1831) => "No Mercy",
        (38, 1818) => "Standard Step",
        (38, 1819) => "Technical Step",
        (38, 1825) => "Devilment",
        (39, 2599) => "Arcane Circle",
        (40, 3898) => "Philosophia",
        (42, 3674) => "Subtractive Palette",
        (42, 3680) => "Hammer Time",
        (42, 3685 or 3688) => "Starry Muse",
        _ => ""
    };

    public static uint ItemBase(uint raw) => raw is >= 1_000_000 and < 2_000_000 ? raw - 1_000_000 : raw;
    public static uint ItemRaw(uint id, bool highQuality) => highQuality ? id + 1_000_000 : id;
}
