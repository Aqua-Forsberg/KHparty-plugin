using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using GameMap = Lumina.Excel.Sheets.Map;

namespace KingdomHeartsPlugin.Commands;

internal sealed class MenuAreas
{
    private readonly string directory;
    private MenuAreaRules rules = new();
    private Dictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase) { ["zz0"] = "Classic" };
    private string auto = "zz0";
    private (uint Territory, uint Map, uint SubArea, uint Area)? last;
    private bool warned;
    public string OverridePath { get; }
    public string Status { get; private set; } = "";
    public string CurrentLocation { get; private set; } = "Waiting for a territory";
    public IReadOnlyList<string> Themes { get; private set; } = new[] { "zz0" };
    public string ThemeName(string id) => names.GetValueOrDefault(id, id);

    public MenuAreas(string pluginDirectory)
    {
        directory = Path.Combine(pluginDirectory, "CommandAssets", "Areas");
        OverridePath = Path.Combine(KingdomHeartsPlugin.Pi.ConfigDirectory.FullName, "areas.tsv");
        Reload();
    }

    public bool Reload()
    {
        try
        {
            var nextNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in File.ReadLines(Path.Combine(directory, "themes.tsv")))
            {
                if (line.Length == 0 || line.StartsWith('#') || line.StartsWith("id\t", StringComparison.OrdinalIgnoreCase)) continue;
                var fields = line.Split('\t');
                if (fields.Length < 2 || fields[0].Length != 3 || !fields[0].All(char.IsAsciiLetterOrDigit) ||
                    string.IsNullOrWhiteSpace(fields[1]) || !nextNames.TryAdd(fields[0].ToLowerInvariant(), fields[1]))
                    throw new FormatException("Invalid or duplicate theme in themes.tsv.");
            }
            if (!nextNames.ContainsKey("zz0")) throw new FormatException("Classic (zz0) is missing from themes.tsv.");
            var next = new MenuAreaRules();
            next.Read(Path.Combine(directory, "areas.tsv"), nextNames);
            // Read() validates a complete file before applying any of its rows.
            if (rules.Count == 0) Apply(next, nextNames);
            if (File.Exists(OverridePath)) next.Read(OverridePath, nextNames, overrides: true);
            Apply(next, nextNames);
            Status = $"{rules.Count} area rules, {names.Count} themes" + (File.Exists(OverridePath) ? " including personal overrides" : "");
            return true;
        }
        catch (Exception ex)
        {
            Status = $"Area reload failed. Keeping prior rules. {ex.Message}";
            return false;
        }
    }

    private void Apply(MenuAreaRules updated, Dictionary<string, string> namesById)
    {
        rules = updated;
        names = namesById;
        Themes = names.Keys.ToArray();
        last = null;
        warned = false;
    }

    // Only the ID tuple is checked on steady frames. No file reads, string creation
    // or sheet lookups until a territory, map, or PlaceName ID actually changes.
    public unsafe string Resolve(string? manualTheme = null)
    {
        if (MenuAreaRules.Manual(manualTheme, names) is { } manual) return manual;
        try
        {
            uint territory = KingdomHeartsPlugin.Cs.TerritoryType;
            if (territory == 0 || !KingdomHeartsPlugin.Cs.IsLoggedIn ||
                KingdomHeartsPlugin.Conditions[ConditionFlag.BetweenAreas] ||
                KingdomHeartsPlugin.Conditions[ConditionFlag.BetweenAreas51]) return auto;
            uint map = KingdomHeartsPlugin.Cs.MapId;
            var info = TerritoryInfo.Instance();
            uint sub = info == null ? 0 : info->SubAreaPlaceNameId;
            uint area = info == null ? 0 : info->AreaPlaceNameId;
            var current = (territory, map, sub, area);
            if (last == current) return auto;
            var data = KingdomHeartsPlugin.Dm;
            uint region = 0, duty = 0, mapPlace = 0;
            string label = "";
            if (data.GetExcelSheet<TerritoryType>().TryGetRow(territory, out var zone))
            {
                region = zone.PlaceNameRegion.RowId;
                duty = zone.ContentFinderCondition.RowId;
                label = zone.PlaceName.ValueNullable?.Name.ToString() ?? "";
            }
            if (map != 0 && data.GetExcelSheet<GameMap>().TryGetRow(map, out var mapRow) && mapRow.TerritoryType.RowId == territory)
                mapPlace = mapRow.PlaceNameSub.RowId;
            var match = rules.Match(new(territory, duty, sub, area, mapPlace, region));
            auto = match.Theme;
            CurrentLocation = $"{label} ({territory}) • {match.Scope} {match.Id} • {ThemeName(auto)}" +
                $"\nDuty {duty} • subarea {sub} • area {area} • map place {mapPlace} • region {region}";
            last = current;
        }
        catch (Exception ex)
        {
            if (!warned) KingdomHeartsPlugin.Pl.Warning(ex, "Unable to read current menu area. Keeping previous theme.");
            warned = true;
        }
        return auto;
    }
}
