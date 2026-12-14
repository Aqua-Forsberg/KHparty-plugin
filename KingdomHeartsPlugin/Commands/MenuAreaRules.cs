using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace KingdomHeartsPlugin.Commands;

internal readonly record struct MenuPlace(uint Territory, uint Duty, uint SubArea, uint Area, uint MapPlace, uint Region);

/// <summary>Language-independent, editable ID rules. Precedence is independent of file order.</summary>
internal sealed class MenuAreaRules
{
    private readonly Dictionary<(string Kind, uint Id), string> rows = new();
    public int Count => rows.Count;

    public void Read(string path, IReadOnlyDictionary<string, string> themes, bool overrides = false)
    {
        int lineNumber = 0;
        var changes = new Dictionary<(string, uint), string>();
        foreach (var line in File.ReadLines(path))
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#')) continue;
            var fields = line.Split('\t');
            string kind = fields[0].Trim().ToLowerInvariant();
            if (kind == "scope") continue;
            string message = $"{Path.GetFileName(path)} line {lineNumber}";
            if (fields.Length < 3 || kind is not ("scene" or "duty" or "subzone" or "territory" or "region" or "default") ||
                !uint.TryParse(fields[1].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out uint id) ||
                ((kind == "default") != (id == 0)))
                throw new FormatException($"{message} needs a scope, numeric ID and theme separated by tabs.");
            var key = (kind, id);
            string theme = fields[2].Trim().ToLowerInvariant();
            if (!changes.TryAdd(key, theme)) throw new FormatException($"{message} repeats {kind} {id}.");
            if (!(overrides && theme == "-") && !themes.ContainsKey(theme))
                throw new FormatException($"{message} uses unknown theme '{theme}'.");
        }
        foreach (var (key, theme) in changes)
        {
            if (theme == "-") rows.Remove(key);
            else rows[key] = theme;
        }
    }

    public static string? Manual(string? requested, IReadOnlyDictionary<string,string> themes)
    {
        if (string.IsNullOrWhiteSpace(requested)) return null;
        string key = requested.ToLowerInvariant();
        return themes.ContainsKey(key) ? key : null;
    }

    public (string Theme, string Scope, uint Id) Match(MenuPlace location)
    {
        if (rows.TryGetValue(("scene", location.Territory), out var theme)) return (theme, "scene", location.Territory);
        if (rows.TryGetValue(("duty", location.Duty), out theme)) return (theme, "duty", location.Duty);
        if (rows.TryGetValue(("subzone", location.SubArea), out theme)) return (theme, "subzone", location.SubArea);
        if (rows.TryGetValue(("subzone", location.Area), out theme)) return (theme, "subzone", location.Area);
        if (rows.TryGetValue(("subzone", location.MapPlace), out theme)) return (theme, "subzone", location.MapPlace);
        if (rows.TryGetValue(("territory", location.Territory), out theme)) return (theme, "territory", location.Territory);
        if (rows.TryGetValue(("region", location.Region), out theme)) return (theme, "region", location.Region);
        return (rows.GetValueOrDefault(("default", 0u), "zz0"), "default", 0);
    }
}
