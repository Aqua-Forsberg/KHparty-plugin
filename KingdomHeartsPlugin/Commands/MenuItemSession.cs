using System.Collections.Generic;

namespace KingdomHeartsPlugin.Commands;

// In-memory only. A temporarily missing player or bag during a zone transition
// is not evidence that the character changed or the last item was consumed.
internal sealed class MenuItemSession
{
    // Keep the first-use rank even when an empty stack drops out of the menu.
    private readonly Dictionary<uint, int> firstUse = new();
    private readonly List<uint> visible = new();
    private ulong owner;
    public IReadOnlyList<uint> Visible => visible;
    public int Rank(uint id) => firstUse.GetValueOrDefault(id, int.MaxValue);

    public void Bind(ulong character)
    {
        if (character == 0 || character == owner) return;
        if (owner != 0) End();
        owner = character;
    }

    public void End()
    {
        firstUse.Clear();
        visible.Clear();
        owner = 0;
    }

    public void Observe(MenuEntry entry, MenuActionStage stage)
    {
        if (!entry.IsItem || entry.Id == 0 || stage != MenuActionStage.Confirmed) return;
        firstUse.TryAdd(entry.Id, firstUse.Count);
        if (entry.Quantity == 0)
        {
            visible.Remove(entry.Id);
            return;
        }
        if (visible.Contains(entry.Id)) return;
        int at = visible.FindIndex(id => Rank(id) > Rank(entry.Id));
        visible.Insert(at < 0 ? visible.Count : at, entry.Id);
    }

    // Only reconcile a complete snapshot. New stock alone never adds a row.
    public void Reconcile(IReadOnlyDictionary<uint, int>? quantities)
    {
        if (quantities == null) return;
        for (int i = visible.Count - 1; i >= 0; --i)
            if (!quantities.TryGetValue(visible[i], out int count) || count <= 0)
                visible.RemoveAt(i);
    }
}
