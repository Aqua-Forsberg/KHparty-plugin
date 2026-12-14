using System;
using System.Collections.Generic;

namespace KingdomHeartsPlugin.UIElements.HealthBar;

internal readonly record struct PartyListRow(int Index, ulong ContentId, uint EntityId)
{
    public bool Matches(PartyMemberInfo member) =>
        ContentId != 0 && member.ContentId != 0 ? ContentId == member.ContentId :
        PartyModel.ValidEntity(EntityId) && EntityId == member.EntityId;
}

// Keep only the order of the last verified identities. HP, status effects and
// targeting always use the current frame's records, including during zoning.
internal sealed class PartyListOrder
{
    private PartyListRow[] last = [];
    public string Source { get; private set; } = "";

    public void Reset()
    {
        last = [];
        Source = "";
    }

    // The local player has already been removed from members. The HUD may also
    // contain a companion or pet. Neither can introduce an extra party slot.
    public IReadOnlyList<PartyMemberInfo> Resolve(IReadOnlyList<PartyMemberInfo> members,
        ReadOnlySpan<PartyListRow> rows)
    {
        if (members.Count == 0) { Reset(); return members; }
        var result = new PartyMemberInfo[members.Count];
        if (TryOrder(members, rows, result))
        {
            if (last.Length != result.Length) last = new PartyListRow[result.Length];
            for (int i = 0; i < result.Length; i++)
                last[i] = new(i, result[i].ContentId, result[i].EntityId);
            Source = "FFXIV party list";
            return result;
        }
        // Preserve the last confirmed order while the native party list rebuilds.
        // A replacement or group change invalidates the remembered order.
        if (last.Length == members.Count && TryOrder(members, last, result))
        {
            Source = "Last confirmed party list";
            return result;
        }
        last = [];
        Source = "Roster order while waiting for the party list";
        return members;
    }

    private static bool TryOrder(IReadOnlyList<PartyMemberInfo> members, ReadOnlySpan<PartyListRow> rows,
        PartyMemberInfo[] result)
    {
        if (rows.Length < members.Count || members.Count > PartyLayouts.MaximumMembers) return false;
        Span<int> indices = stackalloc int[PartyLayouts.MaximumMembers];
        for (int i = 0; i < members.Count; i++)
        {
            int index = -1;
            for (int j = 0; j < rows.Length; j++)
            {
                var row = rows[j];
                if (!row.Matches(members[i])) continue;
                if (index >= 0 || row.Index < 0 || row.Index > PartyLayouts.MaximumMembers + 1) return false;
                index = row.Index;
            }
            if (index < 0 || indices[..i].Contains(index)) return false;
            indices[i] = index;
            result[i] = members[i];
        }
        indices[..members.Count].Sort(result.AsSpan());
        return true;
    }
}
