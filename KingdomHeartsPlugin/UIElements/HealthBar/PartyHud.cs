using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.IO;
using System.Threading;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Interface.Textures.TextureWraps;
using KingdomHeartsPlugin.Configuration;
using KingdomHeartsPlugin.Utilities;

namespace KingdomHeartsPlugin.UIElements.HealthBar;

internal sealed class PartyHud : IDisposable
{
    private readonly Ring background = NewRing("ring_value_segment.png", .078f, .078f, .074f);
    private readonly Ring health = NewRing("ring_health_segment.png");
    private readonly Ring mp = NewRing("ring_health_restored_segment.png", .3f, .55f, 1);
    private readonly Ring recovery = NewRing("ring_health_restored_segment.png");
    private readonly Ring outline = NewRing("ring_outline_segment.png");
    private readonly Ring damage = NewRing("ring_value_segment.png", 1, 0, 0);
    private readonly Dictionary<string, PartyHealthAnimation> states = new();
    private readonly GamePartyPortraits gamePortraits = new();
    private readonly PartyFrameWindow frames = new();
    private readonly PartyValueWindow values = new();
    private readonly PartyJobIconWindow jobIcons = new();
    private readonly bool[] hasPortraits = new bool[PartyLayouts.MaximumMembers];
    private readonly PartyClickTarget[] targets = new PartyClickTarget[PartyLayouts.MaximumMembers];
    private readonly PartyPortraitHitCache hitCache = new();
    private readonly PartyRosterReader roster = new();
    private readonly PartyStatusWindow statusWindows = new();
    private IReadOnlyList<PartyStatusInfo>? previewStatuses;
    private bool disposed;
    private bool wasPreview;
    private sealed record PortraitRoster(IReadOnlyList<PartyMemberInfo> Members, bool Reliable, ulong Owner);
    private PortraitRoster portraitRoster = new(Array.Empty<PartyMemberInfo>(), false, 0);
    private long portraitTransitionSerial;
    private int clearPortraitSession;
    private bool previousRosterReliable;
    public bool Preview { get; set; }
    public bool EditValues { get; set; }
    public bool EditJobIcons { get; set; }
    public bool EditStatuses { get; set; }
    public string RosterSource => roster.Source;
    public string LiveLayoutName => PartyLayouts.IsFullParty(Members.Count) ? "Full Party" : "Light Party";
    public IReadOnlyList<PartyMemberInfo> Members { get; private set; } = Array.Empty<PartyMemberInfo>();
    public int CachedGamePortraits => gamePortraits.Count;
    public string PortraitCaptureStatus => gamePortraits.Status;

    private static Ring NewRing(string file, float r = 1, float g = 1, float b = 1) =>
        new(Path.Combine(KingdomHeartsPlugin.TemplateLocation, "Textures", "HealthBar", file), r, g, b);

    public void Update(Settings configuration)
    {
        if (disposed) return;
        var local = KingdomHeartsPlugin.Ot.LocalPlayer;
        if (local == null || !KingdomHeartsPlugin.Cs.IsLoggedIn ||
            KingdomHeartsPlugin.Conditions[ConditionFlag.BetweenAreas] ||
            KingdomHeartsPlugin.Conditions[ConditionFlag.BetweenAreas51])
        {
            Members = Array.Empty<PartyMemberInfo>();
            PublishPortraitRoster(false, 0);
            return;
        }

        Members = roster.ReadOthers(KingdomHeartsPlugin.PlayerState.ContentId, local.EntityId);
        bool reliable = roster.MembershipReliable && KingdomHeartsPlugin.PlayerState.ContentId != 0 &&
            Members.All(m => m.ContentId != 0 || m.WorldId != 0);
        PublishPortraitRoster(reliable, KingdomHeartsPlugin.PlayerState.ContentId);
        bool learnedIdentity = false;
        foreach (var member in Members)
        {
            var portrait = PartyModel.FindPortrait(configuration.PartyPortraits, member);
            if (portrait == null) continue;
            if (portrait.ContentId == 0 && member.ContentId != 0)
            { portrait.ContentId = member.ContentId; learnedIdentity = true; }
            if (portrait.ContentId != 0 && portrait.ContentId == member.ContentId &&
                (portrait.Name != member.Name || portrait.WorldId != member.WorldId))
            {
                portrait.Name = member.Name; portrait.WorldId = member.WorldId;
                portrait.WorldName = member.WorldName; learnedIdentity = true;
            }
        }
        if (learnedIdentity) configuration.Save();
    }

    public void ClearGamePortraits() => gamePortraits.Clear();

    public void MarkPortraitTransition() => Interlocked.Increment(ref portraitTransitionSerial);

    public void RequestPortraitSessionClear()
    {
        Interlocked.Exchange(ref clearPortraitSession, 1);
        MarkPortraitTransition();
        Volatile.Write(ref portraitRoster, new(Array.Empty<PartyMemberInfo>(), false, 0));
    }

    private void PublishPortraitRoster(bool reliable, ulong owner)
    {
        if (previousRosterReliable != reliable) MarkPortraitTransition();
        previousRosterReliable = reliable;
        Volatile.Write(ref portraitRoster, new(Members, reliable, owner));
    }

    public void UpdateGamePortraits(Settings c)
    {
        if (disposed) return;
        if (Interlocked.Exchange(ref clearPortraitSession, 0) != 0) gamePortraits.Clear();
        var snapshot = Volatile.Read(ref portraitRoster);
        gamePortraits.Update(snapshot.Members, c.PartyUseGamePortraits, snapshot.Reliable,
            Interlocked.Read(ref portraitTransitionSerial), snapshot.Owner);
    }

    public void Draw(Settings c, bool settingsVisible)
    {
        frames.SaveIfReleased(c.Save);
        values.SaveIfReleased(c.Save);
        jobIcons.SaveIfReleased(c.Save);
        statusWindows.SaveIfReleased(c.Save);
        var preview = Preview && settingsVisible;
        if ((!c.PartyEnabled && !preview) || KingdomHeartsPlugin.Gui.GameUiHidden) return;
        if (wasPreview != preview) { states.Clear(); wasPreview = preview; }
        var members = preview ? PartyPreviewModel.Members(c) : Members;
        if (members.Count == 0) { states.Clear(); hitCache.Clear(); Array.Clear(targets); return; }
        if (ImGui.GetDrawListSharedData().IsNull) return;
        foreach (var key in states.Keys.Where(k => !members.Any(m => m.Key == k)).ToArray()) states.Remove(key);

        var layout = PartyLayouts.Get(c, preview ? c.PartyPreviewFullParty : PartyLayouts.IsFullParty(Members.Count));
        PartyStatusLayout.Normalize(layout);
        float scale = PartyFrameLayout.Scale(layout);
        var viewport = ImGui.GetMainViewport();
        bool editStatuses = EditStatuses && settingsVisible && (preview || !layout.PartyLocked);
        bool editJobIcons = EditJobIcons && !editStatuses && settingsVisible && (preview || !layout.PartyLocked);
        bool editValues = EditValues && !editJobIcons && !editStatuses && settingsVisible && (preview || !layout.PartyLocked);
        bool targeting = !preview && layout.PartyLocked && c.PartyClickToTarget;
        for (int i = 0; i < members.Count; i++)
        {
            int slot = i;
            var member = members[i];
            targets[slot] = targeting && PartyModel.ValidEntity(member.EntityId)
                ? new(member.Key, () => TargetMember(member)) : default;
            string? label = preview ? $"Slot {slot + 1} / Party {slot + 2}" : c.PartyShowNames ? member.Name : null;
            if (!states.TryGetValue(member.Key, out var state)) states[member.Key] = state = new();
            state.Update(member.Hp, member.MaxHp, ImGui.GetIO().DeltaTime);
            bool danger = member.MaxHp > 0 && member.Hp > 0 && member.Hp <= member.MaxHp * c.LowHpPercent / 100f;
            var portrait = ResolvePortrait(member, c, state.DamageAlpha > .65f, danger, preview, slot, out var framing);
            hasPortraits[slot] = portrait != null;
            var hit = targets[slot].Enabled && portrait != null && framing?.DrawOverRing == true
                ? hitCache.Get(portrait, member.Key, scale, framing) : null;
            frames.Draw(layout, i, preview, viewport.Pos, viewport.Size,
                (draw, position) => DrawMember(draw, member, position, scale, c, preview, state, danger, portrait, framing),
                !editValues && !editJobIcons && !editStatuses, targets[slot], label, hit);
        }
        for (int i = 0; i < members.Count; i++)
        {
            if (!HasJob(members[i].JobId) || !PartyJobIconLayout.ShouldShow(c, hasPortraits[i], editJobIcons)) continue;
            var center = viewport.Pos + PartyFrameLayout.GetPosition(layout, i, viewport.Size) +
                PartyFrameLayout.RingOffset(layout) + new Vector2(128 * scale);
            // Use this frame's occupant/job, never the saved portrait or a cached slot job.
            jobIcons.Draw(layout, i, members[i].JobId, center, editJobIcons, viewport.Pos, viewport.Size, DrawJob, targets[i]);
        }
        if (preview) previewStatuses ??= roster.PreviewStatuses();
        for (int i = 0; i < members.Count; i++)
        {
            var center = viewport.Pos + PartyFrameLayout.GetPosition(layout, i, viewport.Size) +
                PartyFrameLayout.RingOffset(layout) + new Vector2(128 * scale);
            var statuses = preview ? previewStatuses : members[i].Statuses;
            foreach (bool debuffs in new[] { false, true })
            {
                var options = PartyStatusLayout.Options(layout, i, debuffs);
                if (!options.Enabled) continue;
                var filtered = PartyStatusModel.Filter(statuses, debuffs, options, KingdomHeartsPlugin.Ot.LocalPlayer?.EntityId ?? 0);
                statusWindows.Draw(layout, i, debuffs, filtered, preview || members[i].StatusesAvailable,
                    center, editStatuses, viewport.Pos, viewport.Size, DrawIcon);
            }
        }
        // A value can be positioned independently of its ring. Keep its click
        // target on the same occupant even when the text is across the screen.
        for (int i = 0; i < members.Count; i++)
        {
            var member = members[i];
            var center = viewport.Pos + PartyFrameLayout.GetPosition(layout, i, viewport.Size) +
                PartyFrameLayout.RingOffset(layout) + new Vector2(128 * scale);
            if (c.PartyShowHp)
            {
                string hp = member.MaxHp == 0 ? "Unavailable" : member.Hp == 0 ? "KO" : $"{member.Hp:N0} / {member.MaxHp:N0}";
                if (c.PartyShowShields && member.Shield > 0) hp += $"  +{member.Shield}%";
                values.Draw(layout, i, false, "HP " + hp, center, editValues, viewport.Pos, viewport.Size, targets[i]);
            }
            if (c.PartyShowMp)
                values.Draw(layout, i, true, member.MaxMp == 0 ? "MP unavailable" : $"MP {member.Mp:N0} / {member.MaxMp:N0}",
                    center, editValues, viewport.Pos, viewport.Size, targets[i]);
        }
    }

    internal static PartyBarGeometry Geometry(Settings c, PartyMemberInfo m) => KingdomHeartsPlugin.IsInPvp
        ? PartyBarGeometry.Create(m.Hp, m.MaxHp, c.PvpHpForFullRing, c.PvpMinimumHpForLength, c.PvpMaximumHpForMaximumLength, c.PvpHpPerPixelLongBar)
        : PartyBarGeometry.Create(m.Hp, m.MaxHp, c.HpForFullRing, c.MinimumHpForLength, c.MaximumHpForMaximumLength, c.HpPerPixelLongBar);

    private void DrawMember(ImDrawListPtr d, PartyMemberInfo m, Vector2 p, float s, Settings c, bool preview,
        PartyHealthAnimation state, bool danger, IDalamudTextureWrap? portrait, PartyPortrait? framing)
    {
        d.AddCircleFilled(p + new Vector2(128 * s), 90 * s, 0x88000000, 64);
        var viewport = ImGui.GetMainViewport();
        if (portrait != null)
            PortraitDrawing.DrawInFrame(d, portrait.Handle, portrait.Width, portrait.Height,
                p + new Vector2(38 * s), 180 * s, framing, false, viewport.Pos, viewport.Size);
        else
            DrawJob(d, m.JobId, p + new Vector2(128 * s), 76 * s);

        background.Color = new(.078f, .078f, .074f);
        background.DrawHalf(d, 1, p, true, s);
        background.Color = danger ? new Vector3(.3f, .03f, .03f) : new(.078f, .078f, .074f);
        background.DrawHalf(d, 1, p, false, s);
        damage.Alpha = state.DamageAlpha;
        if (state.DamageAlpha > 0) damage.DrawHalf(d, state.DamageFraction, p, false, s);
        if (c.ShowHpRecovery && state.RecoveryFraction < state.CurrentFraction)
            recovery.DrawHalf(d, state.CurrentFraction, p, false, s);
        health.DrawHalf(d, c.ShowHpRecovery ? state.RecoveryFraction : state.CurrentFraction, p, false, s);
        mp.DrawHalf(d, m.MpFraction, p, true, s);
        outline.Draw(d, 1, p, 4, s);
        if (c.PartyShowShields && m.MaxHp > 0 && m.Shield > 0)
        {
            d.PathArcTo(p + new Vector2(128 * s), 94 * s, MathF.PI / 2,
                MathF.PI / 2 + Math.Min(1, m.Shield / 100f) * MathF.PI, 48);
            d.PathStroke(0xFF45DCFF, ImDrawFlags.None, Math.Max(2, 3 * s));
        }
        if (portrait != null)
            PortraitDrawing.DrawInFrame(d, portrait.Handle, portrait.Width, portrait.Height,
                p + new Vector2(38 * s), 180 * s, framing, true, viewport.Pos, viewport.Size);
        if (!preview && PartyModel.ValidEntity(m.EntityId) && KingdomHeartsPlugin.TargetManager.Target?.EntityId == m.EntityId)
            d.AddCircle(p + new Vector2(128 * s), 126 * s, 0xFF45DCFF, 64, 2);
    }

    private IDalamudTextureWrap? ResolvePortrait(PartyMemberInfo m, Settings c, bool hurt, bool danger, bool preview, int slot, out PartyPortrait? framing)
    {
        framing = null;
        if (c.PartyUseCustomPortraits)
        {
            var entry = preview ? PartyPreviewModel.Portrait(c, slot) : PartyModel.FindPortrait(c.PartyPortraits, m);
            var wrap = preview
                ? PartyPortraitImages.LoadPreview(entry, c.PartyPreviewSlots[slot].PortraitState, CustomImage)
                : PartyPortraitImages.Load(entry, hurt, danger, m.InCombat, CustomImage);
            if (wrap != null) { framing = entry; return wrap; }
        }
        return !preview && c.PartyUseGamePortraits ? gamePortraits.Get(m) : null;
    }

    internal static IDalamudTextureWrap? CustomImage(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            var shared = KingdomHeartsPlugin.Tp.GetFromFile(path);
            return shared.TryGetWrap(out var wrap, out _) ? wrap : null;
        }
        catch (Exception) { return null; }
    }

    internal static void DrawAvatar(ImDrawListPtr d, IDalamudTextureWrap texture, Vector2 p, float size, PartyPortrait? framing = null)
    {
        PortraitDrawing.Draw(d, texture.Handle, texture.Width, texture.Height, p, size, framing);
    }

    private static bool HasJob(uint job) => job != 0 &&
        KingdomHeartsPlugin.Dm.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>().TryGetRow(job, out _);

    private static void DrawJob(ImDrawListPtr d, uint job, Vector2 center, float size)
    {
        // Job 0 requests icon 62000: the generic "CLASS JOB" tile, not a member's
        // job. Hide missing/invalid jobs and retry from the current roster next draw.
        if (HasJob(job)) DrawIcon(d, 62000 + job, center, size);
    }

    private static void DrawIcon(ImDrawListPtr d, uint icon, Vector2 center, float size)
    {
        var shared = ImageDrawing.GetIconImage(icon);
        if (shared != null && shared.TryGetWrap(out var texture, out _))
            d.AddImage(texture.Handle, center - new Vector2(size / 2), center + new Vector2(size / 2));
    }

    private static void TargetMember(PartyMemberInfo member)
    {
        if (!PartyModel.ValidEntity(member.EntityId)) return;
        var obj = KingdomHeartsPlugin.Ot.SearchByEntityId(member.EntityId) as IPlayerCharacter;
        // An entity ID can be reused after zoning; verify the current character.
        if (obj != null && obj.Name.TextValue == member.Name && obj.HomeWorld.RowId == member.WorldId)
            KingdomHeartsPlugin.TargetManager.Target = obj;
    }

    public void Dispose()
    {
        disposed = true;
        hitCache.Clear();
        Array.Clear(targets);
        gamePortraits.Dispose();
        states.Clear();
        background.Dispose(); health.Dispose(); mp.Dispose(); recovery.Dispose(); outline.Dispose(); damage.Dispose();
    }

}

internal static class ShieldDrawing
{
    public static void Draw(ImDrawListPtr d, PartyBarGeometry g, byte shield, Vector2 p, float scale)
    {
        if (shield == 0) return;
        float fill = g.Maximum * Math.Min(1, shield / 100f);
        const uint gold = 0xFF45DCFF;
        d.PathArcTo(p + new Vector2(128 * scale), 94 * scale, MathF.PI, MathF.PI + Math.Min(1, fill) * 1.5f * MathF.PI, 64);
        d.PathStroke(gold, ImDrawFlags.None, Math.Max(2, 3 * scale));
        float length = Math.Max(0, (fill - 1) * g.FullRing / g.PixelsPerHp);
        if (length > 0) d.AddLine(p + new Vector2(129 - length, 218) * scale, p + new Vector2(129, 218) * scale, gold, Math.Max(2, 3 * scale));
    }
}
