using System;

namespace WheelTuning;

// Measured once in the car's local coordinates, where positive Z is forward.
// The same displacement drives the mounts, steering, proxies and preview.
internal readonly record struct FittedAxle(float FromMidpoint, float BehindFront)
{
    internal static FittedAxle At(float z, float rear, float front) =>
        new(z - (rear + front) * .5f, front - z);

    internal float Offset(float scale)
    {
        // Keep the original centered adjustment through 115%. Beyond it,
        // stretch from the front axle so intermediate axles stay proportional.
        float centered = MathF.Min(scale, WheelSettings.LegacyMaxWheelbase);
        return FromMidpoint * (centered - 1f) - BehindFront * (scale - centered);
    }
}

// Distances are offsets from the installed pose. Axle positions and radius
// already refer to the fitted (100%) wheels, including any Tire Shop refit.
internal readonly record struct PreviewFit(WheelSettings Installed, WheelSettings Draft)
{
    // Only the five wheel dimensions affect the parked pose.
    internal bool Visible => Installed.IsValid && Draft.IsValid &&
        Installed != (Draft with { Travel = Installed.Travel, Power = Installed.Power });
    internal float DiameterRatio => Draft.Diameter / Installed.Diameter;
    internal float WidthRatio => Draft.Width / Installed.Width;
    internal float Lateral(float fromAxleCenter) => fromAxleCenter * (Draft.Track - Installed.Track);
    internal float Longitudinal(FittedAxle axle) => axle.Offset(Draft.Wheelbase) - axle.Offset(Installed.Wheelbase);
    internal float WheelRise(float fittedRadius) => fittedRadius * (Draft.Diameter - Installed.Diameter);
    internal float BodyRise(float meanFittedRadius) => WheelRise(meanFittedRadius) + (Draft.Lift - Installed.Lift);
}

// Limit how far a growing tire can push into the ground per physics step.
// A combined lift and diameter change shares one 30 cm/s allowance.
internal readonly record struct WheelHeight(float Diameter, float Lift)
{
    internal WheelHeight Step(WheelHeight target, float radius, float seconds)
    {
        float dd = target.Diameter - Diameter, dl = target.Lift - Lift;
        float growth = MathF.Max(0f, dd) * radius + MathF.Max(0f, dl);
        if (growth <= 0f) return target;
        if (!(seconds > 0f)) return this;
        float allowed = .30f * MathF.Min(seconds, .05f);
        if (growth <= allowed) return target;
        float fraction = allowed / growth;
        return new(Diameter + fraction * dd, Lift + fraction * dl);
    }
}
