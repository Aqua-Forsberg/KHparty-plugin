using System;

namespace KingdomHeartsPlugin.UIElements.HealthBar;

// Same damage-fade stages and delayed healing catch-up as HealthFrame.
// State belongs to the character, so another party member never inherits it.
internal sealed class PartyHealthAnimation
{
    private bool initialized;
    private uint lastHp, maximum, beforeDamage, beforeRestore;
    private float displayedHp, restoreTime;
    public float DamageAlpha { get; private set; }
    public float DamageFraction => PartyMemberInfo.ResourceFraction(beforeDamage, maximum);
    public float CurrentFraction => PartyMemberInfo.ResourceFraction(lastHp, maximum);
    public float RecoveryFraction => maximum == 0 ? 0 : Math.Clamp(displayedHp / maximum, 0, 1);

    public void Update(uint hp, uint maxHp, float deltaTime)
    {
        hp = Math.Min(hp, maxHp);
        float dt = float.IsFinite(deltaTime) ? Math.Clamp(deltaTime, 0, .1f) : 0;
        // Joining, gear/level sync changes and unavailable data must not fake a heal or hit.
        if (!initialized || maximum != maxHp)
        {
            initialized = true;
            maximum = maxHp;
            lastHp = hp;
            displayedHp = hp;
            beforeDamage = beforeRestore = hp;
            restoreTime = DamageAlpha = 0;
            return;
        }
        if (lastHp > hp)
        {
            beforeDamage = lastHp;
            DamageAlpha = 1;
        }
        if (lastHp < hp)
        {
            if (restoreTime <= 0) { displayedHp = lastHp; beforeRestore = lastHp; }
            restoreTime = 1;
        }
        // Keep the original player's brief flash, red hold, and final fade timing.
        DamageAlpha = Math.Max(0, DamageAlpha - dt * (DamageAlpha switch
        {
            > .97f => .09f,
            > .6f => .8f,
            > .59f => .005f,
            _ => 1f,
        }));
        if (restoreTime > 0) restoreTime -= dt;
        else if (displayedHp < hp)
        {
            beforeRestore = Math.Min(beforeRestore, hp);
            displayedHp += (hp - beforeRestore) * dt;
        }
        displayedHp = Math.Clamp(displayedHp, 0, hp);
        lastHp = hp;
    }
}
