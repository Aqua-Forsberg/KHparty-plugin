using System;
using System.Collections.Generic;

namespace KingdomHeartsPlugin.Configuration;

public partial class Settings
{
    public CommandSettings Commands { get; set; } = new();
}

[Serializable]
public sealed class CommandSettings
{
    // The command menu defaults to off for new and existing layouts.
    public bool Enabled { get; set; }
    public bool CombatOnly { get; set; }
    // The first draw converts the legacy window position to corner offsets.
    public bool CornerOffsets { get; set; }
    public float X { get; set; }
    public float Y { get; set; } = -1;
    public float Scale { get; set; } = 1;
    public float TextScale { get; set; } = 1;
    public float Opacity { get; set; } = 1;
    public bool Locked { get; set; } = true;
    public bool Animated { get; set; } = true;
    public bool ShowGlyphs { get; set; } = true;
    public bool ShowAttackName { get; set; } = true;
    public bool ShowMode { get; set; } = true;
    // Power colours and the mode label have independent settings.
    public bool PowerColors { get; set; }
    // The legacy idle page setting now sets the starting page.
    public bool AlternateIdlePage { get; set; }
    public bool Reactions { get; set; } = true;
    public bool ReadyStrip { get; set; } = true;
    public float HoldSeconds { get; set; } = 1.25f;
    public bool AutomaticThemes { get; set; } = true;
    public string Theme { get; set; } = "";
    public bool Muted { get; set; }
    public float Volume { get; set; } = .35f;
    public float Navigation { get; set; } = .55f;
    public float Confirmation { get; set; } = .8f;
    public float ReactionVolume { get; set; } = .8f;
    public Dictionary<string, CommandOverride> Overrides { get; set; } = new();

    internal void Normalize()
    {
        static float Range(float v, float min, float max, float fallback) =>
            float.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;
        X = Range(X, 0, 100000, 0);
        Y = Range(Y, -1, 100000, -1);
        Scale = Range(Scale, .45f, 4f, 1);
        TextScale = Range(TextScale, .75f, 1.35f, 1);
        Opacity = Range(Opacity, .2f, 1, 1);
        HoldSeconds = Range(HoldSeconds, .35f, 4, 1.25f);
        Volume = Range(Volume, 0, 1, .35f);
        Navigation = Range(Navigation, 0, 1, .55f);
        Confirmation = Range(Confirmation, 0, 1, .8f);
        ReactionVolume = Range(ReactionVolume, 0, 1, .8f);
        Theme ??= "";
        Overrides ??= new();
    }
}

[Serializable]
public sealed class CommandOverride
{
    public string Category { get; set; } = "";
    public string Alias { get; set; } = "";
}
