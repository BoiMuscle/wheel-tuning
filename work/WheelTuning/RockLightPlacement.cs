using System;

namespace WheelTuning;

// Offsets from a non-rotating wheel mount in chassis-aligned metres.
internal readonly record struct RockLightPlacement(float X, float Y, float Z, float Range, float Intensity)
{
    internal static RockLightPlacement At(float radius, float width, float side, float axle)
    {
        radius = float.IsFinite(radius) && radius > .05f ? Math.Clamp(radius, .1f, 3f) : .45f;
        width = float.IsFinite(width) && width > .02f ? Math.Min(width, 4f) : radius * .64f;
        // Put the lens outside the sidewall so the outward-facing rubber
        // receives light, then aim down towards the contact patch.
        float x = width * .5f + .09f + radius * .26f;
        float z = .10f + radius * .30f;
        return new(side < 0f ? -x : x, radius * .92f + .07f, axle < 0f ? z : -z,
            Math.Clamp(.58f + 2.90f * radius, 1.55f, 9.3f), Math.Clamp(6.5f + 15.5f * radius * radius, 7f, 40f));
    }
}
