using System.Collections.Generic;

namespace KingdomHeartsPlugin.Commands;

// Neither the job catalogue nor the duty name identifies the two equipped
// actions. Keep the actual button with its request, even on the last charge.
internal readonly record struct MenuDutySlot(uint BaseId, MenuEntry? Entry)
{
    public bool Matches(uint id) => Entry != null && (id == BaseId || id == Entry.Id);

    public ObservedCommand Command()
    {
        if (Entry == null) return default;
        // A cooldown change must not create another copy of a queued request.
        var action = Entry.Available ? Entry : Entry with { Available = true };
        return new(action.Id, Duty: new(BaseId, action));
    }

    public static bool ValidId(uint id) => id is not (0 or 7 or 8 or 14213); // empty, auto-attacks, Unusable
    public static bool HasUses(byte maximum, byte current) => maximum == 0 || current > 0;
}

internal sealed class MenuDutyActions
{
    private readonly Dictionary<uint, int> uses = new();
    private MenuDutySlot first, second, previousFirst, previousSecond;

    public bool Changed(uint one, uint two, uint adjustedOne, uint adjustedTwo) =>
        one != first.BaseId || two != second.BaseId ||
        (first.Entry?.Id ?? 0) != adjustedOne || (second.Entry?.Id ?? 0) != adjustedTwo;

    public void MergeInto(List<MenuEntry> roster)
    {
        if (first.Entry == null && second.Entry == null) return;
        // Challenge and Snarl can also be present as ordinary job actions.
        // While equipped, use just the live duty version for each button.
        roster.RemoveAll(e => first.Matches(e.Id) || second.Matches(e.Id));
        if (first.Entry != null) roster.Add(first.Entry);
        if (second.Entry != null && second.Entry.Id != first.Entry?.Id) roster.Add(second.Entry);
    }

    public void Set(MenuDutySlot one, MenuDutySlot two)
    {
        previousFirst = first;
        previousSecond = second;
        first = one;
        second = two;
    }

    public void Reset()
    {
        first = second = previousFirst = previousSecond = default;
        uses.Clear();
    }

    // The slot may vanish or transform between the input and the framework tick.
    // Only that batch of input samples may use the previous pair.
    public void EndFrame() => previousFirst = previousSecond = default;

    public ObservedCommand General(uint id, bool issued = false)
    {
        var slot = id switch
        {
            26 => issued && previousFirst.Entry != null ? previousFirst : first,
            27 => issued && previousSecond.Entry != null ? previousSecond : second,
            _ => default
        };
        return slot.Command();
    }

    public ObservedCommand Action(uint id, bool issued = false)
    {
        if (issued && previousFirst.Entry?.Id == id) return previousFirst.Command();
        if (issued && previousSecond.Entry?.Id == id) return previousSecond.Command();
        if (first.Matches(id)) return first.Command();
        if (second.Matches(id)) return second.Command();
        if (issued && previousFirst.Matches(id)) return previousFirst.Command();
        if (issued && previousSecond.Matches(id)) return previousSecond.Command();
        return default;
    }

    // The observation tracker emits one confirmation per local sequence.
    public void Observe(MenuObservation observation)
    {
        if (observation.Stage != MenuActionStage.Confirmed || observation.Duty.Entry == null) return;
        uint id = observation.Duty.BaseId;
        uses[id] = uses.GetValueOrDefault(id) + 1;
    }

    public MenuEntry? Ready
    {
        get
        {
            // Choose the usual button before checking availability. A cooldown
            // mustn't rotate the less-used action into the idle banner.
            bool chooseSecond = first.Entry?.Category != MenuCategory.Reaction ||
                (second.Entry?.Category == MenuCategory.Reaction &&
                 uses.GetValueOrDefault(second.BaseId) > uses.GetValueOrDefault(first.BaseId));
            var preferred = (chooseSecond ? second : first).Entry;
            return preferred is { Category: MenuCategory.Reaction, Available: true } ? preferred : null;
        }
    }
}
