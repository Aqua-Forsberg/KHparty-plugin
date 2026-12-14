using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace KingdomHeartsPlugin.UIElements.HealthBar;

/// <summary>
/// Opt-in snapshots of portraits the game has already rendered. Never opens a banner,
/// requests character data, constructs game objects, or retains native pointers.
/// All entry points are called from the UI draw thread (including Dispose).
/// </summary>
internal sealed class GamePartyPortraits : IDisposable
{
    private readonly PartyPortraitCache<IDalamudTextureWrap> cache = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly PartyPortraitCaptureTiming captureTiming = new();
    private bool faulted;
    private long transitionSerial = -1;
    private ulong ownerContentId;
    public int Count => cache.Count;
    public string Status { get; private set; } = "Waiting for the game's party portraits.";

    public IDalamudTextureWrap? Get(PartyMemberInfo member) => cache.Get(member);

    public void Update(IReadOnlyList<PartyMemberInfo> members, bool enabled, bool rosterReliable,
        long currentTransitionSerial, ulong localContentId)
    {
        if (!enabled)
        {
            Clear();
            return;
        }
        if (localContentId != 0)
        {
            if (ownerContentId != 0 && ownerContentId != localContentId) Clear();
            ownerContentId = localContentId;
        }
        if (transitionSerial != currentTransitionSerial)
        {
            transitionSerial = currentTransitionSerial;
            cache.ResetAbsenceTimers();
            ResetBanner();
        }
        cache.ObserveRoster(members, rosterReliable, clock.Elapsed.TotalSeconds);
        var result = cache.Poll();
        if (result.Replaced > 0) Status = $"{cache.Count} duty portrait(s) retained for this party.";
        if (result.Failed > 0) Status = "A duty portrait could not refresh; previous captures are retained.";
        if (!rosterReliable)
        {
            ResetBanner();
            Status = $"Keeping {cache.Count} duty portrait(s) while the party roster loads.";
            return;
        }
        if (members.Count == 0) { ResetBanner(); Status = $"Waiting for party members ({cache.Count} retained during roster grace period)."; return; }
        try { CaptureVisible(members); }
        catch (Exception ex)
        {
            if (!faulted) KingdomHeartsPlugin.Pl.Warning(ex, "KH party portrait capture skipped for this banner.");
            faulted = true;
            Status = "This duty portrait capture is unavailable; previous captures are retained. The next banner will retry.";
        }
    }

    private unsafe void CaptureVisible(IReadOnlyList<PartyMemberInfo> members)
    {
        var agent = AgentBannerParty.Instance();
        if (agent == null || !agent->IsAgentActive() || agent->Data == null)
        {
            ResetBanner();
            return;
        }
        if (faulted) return;
        var manager = RenderTargetManager.Instance();
        if (manager == null) return;
        foreach (ref var entry in agent->Data->Characters)
        {
            ref var view = ref entry.CharaView;
            var name1 = entry.Name1.ToString();
            var name2 = entry.Name2.ToString();
            var worldId = entry.WorldId;
            // Match identity, never assume the banner's index equals the party-list index.
            var member = members.FirstOrDefault(m => m.WorldId != 0 && m.WorldId == worldId &&
                (string.Equals(m.Name, name1, StringComparison.Ordinal) || string.Equals(m.Name, name2, StringComparison.Ordinal)));
            if (member == null) continue;
            bool ready = view.State == 6 && view.CharacterVisible && view.CharaViewPortraitCharacterLoaded &&
                view.ClientObjectIndex < 8;
            if (ready)
            {
                var character = view.GetCharacter();
                ready = character != null && character->DrawObject != null && character->IsReadyToDraw();
            }
            var texture = ready ? manager->GetCharaViewTexture(view.ClientObjectIndex) : null;
            ready = ready && texture != null && texture->D3D11ShaderResourceView != null &&
                texture->ActualWidth > 0 && texture->ActualHeight > 0 && texture->ActualWidth <= 4096 && texture->ActualHeight <= 4096;
            if (!captureTiming.ShouldCapture(member.Key, ready, cache.IsCapturePending(member), clock.Elapsed.TotalSeconds)) continue;
            IDalamudTextureWrap borrowed = new BorrowedTexture(new ImTextureID((nint)texture->D3D11ShaderResourceView),
                (int)texture->ActualWidth, (int)texture->ActualHeight);
            cache.BeginCapture(member, CopyOpaquePortrait(borrowed));
        }
    }

    private static async Task<IDalamudTextureWrap> CopyOpaquePortrait(IDalamudTextureWrap borrowed)
    {
        try
        {
            // No resize/conversion on readback: preserve RGB even when source alpha is zero.
            // Readback owns a COM reference while queued; no game pointers cross the await.
            var (spec, pixels) = await KingdomHeartsPlugin.TextureReadback.GetRawImageAsync(borrowed, leaveWrapOpen: true).ConfigureAwait(false);
            PartyPortraitPixels.MakeOpaque(pixels, spec.Width, spec.Height, spec.Pitch, spec.DxgiFormat);
            using var opaque = KingdomHeartsPlugin.Tp.CreateFromRaw(spec, pixels, "KH duty portrait opaque source");
            return await KingdomHeartsPlugin.Tp.CreateFromExistingTextureAsync(opaque,
                new TextureModificationArgs { NewWidth = 256, NewHeight = Math.Clamp((int)(256f * spec.Height / spec.Width), 64, 512) },
                leaveWrapOpen: true, debugName: "KH party duty portrait").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            KingdomHeartsPlugin.Pl.Warning(ex, "KH duty portrait pixel copy failed; keeping the previous portrait.");
            throw;
        }
    }

    public void Clear()
    {
        cache.Clear();
        ResetBanner();
        ownerContentId = 0;
        transitionSerial = -1;
        Status = "Waiting for the game's party portraits.";
    }

    private void ResetBanner()
    {
        captureTiming.Clear(); faulted = false;
    }

    public void Dispose() => Clear();

    private sealed class BorrowedTexture(ImTextureID handle, int width, int height) : IDalamudTextureWrap
    {
        public ImTextureID Handle => handle;
        public int Width => width;
        public int Height => height;
        // Ownership remains with the game. Never dispose its resource.
        public void Dispose() { }
    }
}
