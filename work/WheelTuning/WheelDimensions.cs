using System;

namespace WheelTuning;

internal readonly record struct WheelDimensions(float Radius, float Inertia)
{
    internal WheelDimensions Scale(float diameter) => new(Radius * diameter, Inertia * diameter * diameter);

    internal WheelDimensions ForSimulation(float diameter, WheelDimensions host, bool predicting) =>
        predicting && host.Valid ? host : Scale(diameter);

    internal bool NeedsRefresh(WheelDimensions applied, float rayRadius) =>
        this != applied || !float.IsFinite(rayRadius) || MathF.Abs(rayRadius - Radius) > .0006f;

    internal static bool GeometryChanged(WheelSettings applied, WheelSettings target, bool hostChanged) =>
        hostChanged || applied.Diameter != target.Diameter || applied.Width != target.Width ||
        applied.Track != target.Track || applied.Wheelbase != target.Wheelbase || applied.Lift != target.Lift;

    // A measured host radius and inertia include fitted tires and gradual growth.
    internal bool Valid => float.IsFinite(Radius) && Radius is > .05f and < 9f &&
        float.IsFinite(Inertia) && Inertia > 0f;
}
