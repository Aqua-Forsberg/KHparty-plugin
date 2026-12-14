using System.Collections.Generic;

namespace KingdomHeartsPlugin.UIElements.HealthBar;

/// <summary>Wait for each character, then allow bounded later snapshots of the rendered portrait.</summary>
internal sealed class PartyPortraitCaptureTiming
{
    private sealed class State
    {
        public double ReadySince;
        public double NextCapture;
        public int ReadyFrames;
        public int Attempts;
    }
    private readonly Dictionary<string, State> states = new();

    public bool ShouldCapture(string key, bool characterReady, bool copyPending, double now)
    {
        if (!characterReady) { states.Remove(key); return false; }
        if (!states.TryGetValue(key, out var state))
            states[key] = state = new() { ReadySince = now };
        state.ReadyFrames++;
        // Loaded data is not proof the character has reached the render target yet.
        // Later passes also recover from an early incomplete image or failed copy.
        if (copyPending || state.ReadyFrames < 3 || now - state.ReadySince < .5 ||
            now < state.NextCapture || state.Attempts >= 3) return false;
        state.Attempts++;
        state.NextCapture = now + 1;
        return true;
    }

    public void Clear() => states.Clear();
}
