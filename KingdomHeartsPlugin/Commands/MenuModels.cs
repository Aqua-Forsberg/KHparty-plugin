namespace KingdomHeartsPlugin.Commands;

internal enum MenuCategory { Attack, Magic, Items, Drive, Summon, Limit, Reaction }
internal enum MenuPhase { Idle, Selecting, Queued, Casting, Confirmed, Cancelled, Unavailable }

internal sealed record MenuEntry(uint Id, string Name, MenuCategory Category, bool Available = true,
    bool Unlocked = true, int Quantity = -1, bool IsLimitBreak = false, bool IsFailure = false,
    string OriginalName = "", string Relation = "", bool IsItem = false, string Detail = "", int RoleplaySlot = 0)
{
    public string Key => (IsItem ? "item:" : Relation == "Pet" ? "pet:" : "action:") + Id;
    // Role and travel buttons can stay usable indefinitely. Only an observed
    // input may put them on the banner, even when the game highlights one.
    public bool PressOnly => Relation is "RoleAction" or "GeneralAction";
    public bool CanShowReady => Category == MenuCategory.Reaction && !PressOnly && Unlocked && Available;
}

internal sealed record MenuRow(string Label, MenuCategory Category, bool Available = true,
    bool Assigned = true, int Quantity = -1);

internal sealed record MenuFrame(string Theme, MenuRow[] Rows, int Selected, float Cursor, bool Alternate,
    string Submenu, int First, int Total, string Reaction, bool ReactionSelected, MenuPhase Phase,
    float PhaseAge, float PageAge, float CastProgress, bool LimitBreak, float Opacity, float ThemeAge,
    string Mode = "", bool InCombat = false, bool Empowered = false,
    MenuRow[]? MainRows = null, float MainPageAge = 1, bool InDuty = false, MenuCast? BackgroundCast = null);
