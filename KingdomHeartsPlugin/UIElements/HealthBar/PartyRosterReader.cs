using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.ClientState.Statuses;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using StatusRow = Lumina.Excel.Sheets.Status;

namespace KingdomHeartsPlugin.UIElements.HealthBar;

internal sealed class PartyRosterReader
{
    private sealed record StatusMetadata(uint Icon, string Name, string Description, bool Debuff, bool Dispellable, byte MaxStacks, byte Priority);
    private readonly Dictionary<uint, StatusMetadata> statusData = new();
    private readonly PartyListOrder order = new();
    private bool hudWarning;
    private bool crossWorldWarning;
    public string Source { get; private set; } = "No party";
    public bool MembershipReliable { get; private set; }
    public bool InDuty { get; private set; }

    private ulong orderOwner;

    public unsafe IReadOnlyList<PartyMemberInfo> ReadOthers(ulong localContentId, uint localEntityId)
    {
        if (orderOwner != localContentId) order.Reset();
        orderOwner = localContentId;
        var others = PartyModel.SelectMembers(Read(), localContentId, localEntityId);
        Span<PartyListRow> rows = stackalloc PartyListRow[PartyLayouts.MaximumMembers + 1];
        int count = 0;
        try
        {
            var hud = AgentHUD.Instance();
            if (hud != null && others.Count != 0)
            {
                // AgentHUD stores self first. Index, not the array position,
                // identifies the displayed row after sorting or manual moves.
                var party = hud->PartyMembers;
                int length = Math.Min((int)hud->PartyMemberCount, party.Length);
                for (int i = 0; i < length && count < rows.Length; i++)
                {
                    ref readonly var member = ref party[i];
                    rows[count++] = new(member.Index, member.ContentId, member.EntityId);
                }
            }
        }
        catch (Exception ex)
        {
            count = 0;
            if (!hudWarning) KingdomHeartsPlugin.Pl.Warning(ex, "Party list display order unavailable.");
            hudWarning = true;
        }
        var result = order.Resolve(others, rows[..count]);
        if (result.Count > 0) Source += $" · {order.Source}";
        return result;
    }

    private IReadOnlyList<PartyMemberInfo> Read()
    {
        MembershipReliable = true;
        var normal = new List<PartyMemberInfo>();
        foreach (var member in KingdomHeartsPlugin.PartyList)
        {
            if (member == null || string.IsNullOrWhiteSpace(member.Name.TextValue))
            { MembershipReliable = false; continue; }
            var character = member.GameObject as IBattleChara;
            bool available = member.MaxHP > 0;
            normal.Add(new(member.ContentId, member.EntityId, member.Name.TextValue,
                member.World.RowId, WorldName(member.World.RowId), member.ClassJob.RowId,
                member.CurrentHP, member.MaxHP, character?.ShieldPercentage ?? 0,
                character != null && (character.StatusFlags & StatusFlags.InCombat) != 0,
                member.CurrentMP, member.MaxMP,
                available ? ReadStatuses(character?.StatusList ?? member.Statuses) : Array.Empty<PartyStatusInfo>(), available));
        }
        bool normalReliable = MembershipReliable && normal.Count == KingdomHeartsPlugin.PartyList.Length;
        var cross = ReadCrossWorld();
        InDuty = KingdomHeartsPlugin.Conditions[ConditionFlag.BoundByDuty] ||
            KingdomHeartsPlugin.Conditions[ConditionFlag.BoundByDuty56] ||
            KingdomHeartsPlugin.Conditions[ConditionFlag.BoundByDuty95];
        if (InDuty)
        {
            MembershipReliable = normalReliable;
            Source = "Current duty party (including matched players)";
            return PartyModel.MergeRoster(normal, cross, inDuty: true);
        }
        if (cross.Count == 0) { Source = normal.Count > 1 ? "Normal party data" : "No party"; return normal; }
        // Cross-world members in the same area may be loaded before GroupManager
        // supplies them. Match home world + full name; never use a name alone.
        var players = KingdomHeartsPlugin.Ot.OfType<IPlayerCharacter>().ToArray();
        foreach (var remote in cross)
        {
            if (normal.Any(n => PartyModel.SameMember(n, remote))) continue;
            var player = players.FirstOrDefault(p => remote.WorldId != 0 && p.HomeWorld.RowId == remote.WorldId && p.Name.TextValue == remote.Name);
            if (player == null) continue;
            normal.Add(remote with { EntityId = player.EntityId, JobId = player.ClassJob.RowId,
                Hp = player.CurrentHp, MaxHp = player.MaxHp, Mp = player.CurrentMp, MaxMp = player.MaxMp,
                Shield = player.ShieldPercentage, InCombat = (player.StatusFlags & StatusFlags.InCombat) != 0,
                Statuses = ReadStatuses(player.StatusList), StatusesAvailable = true });
        }
        Source = "Cross-world roster + available live party data";
        return PartyModel.MergeRoster(normal, cross);
    }

    private unsafe IReadOnlyList<PartyMemberInfo> ReadCrossWorld()
    {
        try
        {
            var proxy = InfoProxyCrossRealm.Instance();
            if (proxy == null) { MembershipReliable = false; return Array.Empty<PartyMemberInfo>(); }
            if (!proxy->IsInCrossRealmParty) return Array.Empty<PartyMemberInfo>();
            int count = Math.Min(proxy->GroupCount, proxy->CrossRealmGroups.Length);
            ulong self = KingdomHeartsPlugin.PlayerState.ContentId;
            uint entity = KingdomHeartsPlugin.Ot.LocalPlayer?.EntityId ?? 0;
            // Find the local player's own group, not the other alliance groups.
            for (int g = 0; g < count; g++)
            {
                ref var group = ref proxy->CrossRealmGroups[g];
                int members = Math.Min(group.GroupMemberCount, group.GroupMembers.Length);
                bool containsSelf = false;
                for (int i = 0; i < members; i++)
                {
                    ref var member = ref group.GroupMembers[i];
                    containsSelf |= (self != 0 && member.ContentId == self) ||
                        (PartyModel.ValidEntity(entity) && member.EntityId == entity);
                }
                if (!containsSelf) continue;
                var result = new List<(int Order, PartyMemberInfo Member)>();
                for (int i = 0; i < members; i++)
                {
                    ref var member = ref group.GroupMembers[i];
                    var name = member.NameString;
                    if (string.IsNullOrWhiteSpace(name)) { MembershipReliable = false; continue; }
                    uint homeWorld = member.HomeWorld > 0 ? (uint)member.HomeWorld : 0;
                    result.Add((member.MemberIndex, new(member.ContentId, member.EntityId, name,
                        homeWorld, WorldName(homeWorld), member.ClassJobId, 0, 0, 0)));
                }
                return result.OrderBy(m => m.Order).Select(m => m.Member).ToArray();
            }
            // The cross-world group is still rebuilding; absence is not a departure.
            MembershipReliable = false;
        }
        catch (Exception ex)
        {
            MembershipReliable = false;
            if (!crossWorldWarning) KingdomHeartsPlugin.Pl.Warning(ex, "Cross-world roster unavailable; using normal party data.");
            crossWorldWarning = true;
        }
        return Array.Empty<PartyMemberInfo>();
    }

    private static string WorldName(uint id) => id != 0 && KingdomHeartsPlugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.World>().TryGetRow(id, out var row)
        ? row.Name.ToString() : "";

    private IReadOnlyList<PartyStatusInfo> ReadStatuses(StatusList statuses)
    {
        var result = new List<PartyStatusInfo>();
        foreach (var status in statuses)
        {
            if (status == null || status.StatusId == 0) continue;
            if (!statusData.TryGetValue(status.StatusId, out var data))
            {
                if (!KingdomHeartsPlugin.Dm.GetExcelSheet<StatusRow>().TryGetRow(status.StatusId, out var row) || row.Icon == 0) continue;
                if (row.StatusCategory is not (1 or 2)) continue;
                data = new(row.Icon, row.Name.ToString(), row.Description.ToString(), row.StatusCategory == 2,
                    row.CanDispel, row.MaxStacks, row.PartyListPriority);
                statusData[status.StatusId] = data;
            }
            int stacks = data.MaxStacks > 1 && status.Param <= data.MaxStacks ? status.Param : 0;
            result.Add(new(status.StatusId, data.Icon, data.Name, data.Description, data.Debuff,
                data.Dispellable, status.RemainingTime, stacks, status.SourceId, data.Priority));
        }
        return result;
    }

    public IReadOnlyList<PartyStatusInfo> PreviewStatuses()
    {
        // Load sample artwork from this client's data, not from hard-coded icon files.
        var sheet = KingdomHeartsPlugin.Dm.GetExcelSheet<StatusRow>();
        return sheet.Where(s => s.Icon != 0 && !string.IsNullOrWhiteSpace(s.Name.ToString()) && s.StatusCategory is 1 or 2)
            .GroupBy(s => s.StatusCategory).SelectMany(g => g.OrderByDescending(s => s.CanDispel).Take(10))
            .Select((s, i) => new PartyStatusInfo(s.RowId, s.Icon, s.Name.ToString(), s.Description.ToString(),
                s.StatusCategory == 2, s.CanDispel, 5 + i * 9, s.MaxStacks > 1 ? 2 : 0,
                KingdomHeartsPlugin.Ot.LocalPlayer?.EntityId ?? 0)).ToArray();
    }
}
