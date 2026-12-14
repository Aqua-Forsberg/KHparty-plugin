using System;
using System.Collections.Generic;

namespace KingdomHeartsPlugin.Configuration;

public partial class Settings : PartyLayout
{
    public PartyLayout FullPartyLayout { get; set; } = new() { PartyScale = .45f, SlotCount = 7 };
    public bool PartyPreviewFullParty { get; set; }
    public bool PartyClickToTarget { get; set; } = true;
    public bool LocalPlayerHudEnabled { get; set; } = false;
    public bool PartyEnabled { get; set; } = true;
    public bool PartyShowNames { get; set; } = true;
    public bool PartyShowHp { get; set; } = true;
    public bool PartyShowMp { get; set; } = true;
    public bool PartyShowJobBadge { get; set; } = true;
    public bool PartyShowShields { get; set; } = true;
    public bool PlayerShowShields { get; set; } = true;
    public bool PartyUseCustomPortraits { get; set; } = true;
    // Duty portrait capture is opt-in.
    public bool PartyUseGamePortraits { get; set; } = false;
    public List<PartyPortrait> PartyPortraits { get; set; } = new();
    public List<PartyPreviewSlot> PartyPreviewSlots { get; set; } = new();
}

[Serializable]
public class PartyLayout
{
    internal int SlotCount { get; set; } = 3;
    public bool PartyLocked { get; set; } = true;
    public float PartyScale { get; set; } = .65f;
    public float PartySpacing { get; set; } = 12;
    public float PartyX { get; set; } = -1;
    public float PartyY { get; set; } = 60;
    public List<PartySlotPosition> PartySlotPositions { get; set; } = new();
    public float PartyHpFontSize { get; set; } = 22;
    public float PartyMpFontSize { get; set; } = 22;
    public List<PartyValuePlacement> PartyValuePlacements { get; set; } = new();
    public List<PartyJobIconPlacement> PartyJobIconPlacements { get; set; } = new();
    public PartyStatusOptions Buffs { get; set; } = new();
    public PartyStatusOptions Debuffs { get; set; } = new();
    public List<PartyStatusPlacement> PartyStatusPlacements { get; set; } = new();
}

[Serializable]
public sealed class PartyStatusOptions
{
    public PartyStatusOptions Copy() => (PartyStatusOptions)MemberwiseClone();
    public bool Enabled { get; set; } = true;
    public float IconSize { get; set; } = 24;
    public int IconsPerLine { get; set; } = 8;
    public bool Vertical { get; set; }
    public int MaximumIcons { get; set; } = 16;
    public bool ShowTimers { get; set; } = true;
    public bool Tooltips { get; set; } = true;
    public bool OnlyDispellable { get; set; }
    public bool OnlyMine { get; set; }
}

[Serializable]
public sealed class PartyStatusPlacement
{
    public PartyStatusOptions? BuffOptions { get; set; }
    public PartyStatusOptions? DebuffOptions { get; set; }
    public PartySlotPosition Buffs { get; set; } = new();
    public PartySlotPosition Debuffs { get; set; } = new();
}

[Serializable]
public sealed class PartySlotPosition
{
    public bool IsPlaced { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
}

[Serializable]
public sealed class PartyValuePlacement
{
    public PartySlotPosition Hp { get; set; } = new();
    public PartySlotPosition Mp { get; set; } = new();
}

[Serializable]
public sealed class PartyJobIconPlacement
{
    public PartySlotPosition Position { get; set; } = new();
    public float Size { get; set; } = 40;
}

[Serializable]
public sealed class PartyPreviewSlot
{
    public Guid PortraitId { get; set; }
    public uint JobId { get; set; }
    public PartyPreviewPortraitState PortraitState { get; set; }
}

public enum PartyPreviewPortraitState { Normal, Hurt, Danger, Combat }

[Serializable]
public sealed class PartyPortrait
{
    // Stable local library identity, including before a target's ContentId is known.
    public Guid LibraryId { get; set; } = Guid.NewGuid();
    public ulong ContentId { get; set; }
    public string Name { get; set; } = "";
    public uint WorldId { get; set; }
    public string WorldName { get; set; } = "";
    public string ImagePath { get; set; } = "";
    public string HurtImagePath { get; set; } = "";
    public string DangerImagePath { get; set; } = "";
    public string CombatImagePath { get; set; } = "";
    public bool DrawOverRing { get; set; }
    public float Zoom { get; set; } = 1;
    public float OffsetX { get; set; }
    public float OffsetY { get; set; }
}
