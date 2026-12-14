using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures.TextureWraps;
using KingdomHeartsPlugin.Configuration;

namespace KingdomHeartsPlugin.UIElements.HealthBar;

internal sealed class PartyPortraitHitCache
{
    private readonly Dictionary<(ImTextureID, int, int, string), Task<PartyPortraitMask?>> masks = new();

    public PartyPortraitHit? Get(IDalamudTextureWrap wrap, string owner, float scale, PartyPortrait framing)
    {
        var key = (wrap.Handle, wrap.Width, wrap.Height, owner);
        if (!masks.TryGetValue(key, out var pending))
        {
            // Up to four portrait states for each party slot. Never wait for
            // GPU readback while drawing the HUD, or read it back every frame.
            if (masks.Count >= PartyLayouts.MaximumMembers * 4) masks.Remove(masks.Keys.First());
            masks.Add(key, pending = ReadMask(wrap));
        }
        return pending.IsCompletedSuccessfully && pending.Result is { } mask
            ? PartyPortraitHit.Create(mask, scale, framing) : null;
    }

    private static async Task<PartyPortraitMask?> ReadMask(IDalamudTextureWrap wrap)
    {
        try
        {
            var (spec, pixels) = await KingdomHeartsPlugin.TextureReadback
                .GetRawImageAsync(wrap, leaveWrapOpen: true).ConfigureAwait(false);
            return new(spec.Width, spec.Height, spec.Pitch, spec.DxgiFormat, pixels);
        }
        catch (Exception ex)
        {
            KingdomHeartsPlugin.Pl.Warning(ex, "Custom portrait hit mask unavailable. The party ring remains clickable.");
            return null;
        }
    }

    public void Clear() => masks.Clear();
}
