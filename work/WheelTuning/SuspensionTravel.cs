using System;

namespace WheelTuning;

// Per wheel. Travel and preload are metres. In VPP the anchor is the
// fraction of the stroke available below the modeled wheel position.
internal readonly record struct SuspensionSetup(float Travel, float Anchor, float Preload)
{
    internal float Droop => Travel * Anchor;
    internal bool Supported => float.IsFinite(Travel) && Travel > 0f &&
        Anchor is >= 0f and <= 1f && float.IsFinite(Preload);
}

internal struct SuspensionTravel
{
    private SuspensionSetup fitted, applied;
    internal bool Active { get; private set; }
    internal float FittedTravel => fitted.Travel;
    internal float AppliedTravel => applied.Travel;

    // When the suspension retracts past a contact, the tire is airborne.
    // Previous and current compressed distances must never be negative.
    internal static float Rebase(float depth, float added)
    {
        float next = depth + added;
        return float.IsFinite(next) ? MathF.Max(0f, next) : 0f;
    }

    internal SuspensionSetup Update(SuspensionSetup live, float scale, float depth, float liveDroop)
    {
        // A garage refit may change only one field. Never capture our own
        // extension, anchor or varying preload as an upgrade to the car.
        if (!Active) fitted = live;
        else if (live != applied)
            fitted = new SuspensionSetup(live.Travel == applied.Travel ? fitted.Travel : live.Travel,
                live.Anchor == applied.Anchor ? fitted.Anchor : live.Anchor,
                live.Preload == applied.Preload ? fitted.Preload : live.Preload);
        Active = fitted.Supported && scale > 1f && scale <= WheelSettings.MaxTravel;
        if (!Active) return fitted;
        if (!float.IsFinite(depth) || !float.IsFinite(liveDroop)) return applied = live;

        // Keep the original upper stop, allocating all new stroke to droop.
        float distance = fitted.Travel * scale;
        if (!float.IsFinite(distance)) return applied = live;
        float extra = distance - fitted.Travel;
        float droop = fitted.Droop + extra;
        float nextDepth = Rebase(depth, droop - liveDroop);

        // A linear spring with only a longer free length lifts the chassis.
        // Offset the extra length under normal loads. Near full extension,
        // emulate a softer helper spring so an unloaded wheel can follow
        // a hollow and still carry load. Its force meets the original spring
        // continuously at 8% stock compression. Damper and spring rates,
        // unsprung mass, bump stops and the upper travel limit stay fitted.
        float knee = fitted.Travel * .08f;
        float compensation = extra * MathF.Min(1f, nextDepth / (extra + knee));
        applied = new SuspensionSetup(distance, droop / distance, fitted.Preload - compensation);
        return applied;
    }
}
