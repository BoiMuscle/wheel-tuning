using System;

namespace WheelTuning;

internal readonly record struct WheelDimensions(float Radius, float Inertia)
{
    internal WheelDimensions Scale(float diameter) => new(Radius * diameter, Inertia * diameter * diameter);

    internal WheelDimensions ForSimulation(float diameter, WheelDimensions host, bool predicting) =>
        predicting && host.Valid ? host : Scale(diameter);

    internal static bool GeometryChanged(WheelSettings applied, WheelSettings target, bool hostChanged) =>
        hostChanged || applied.Diameter != target.Diameter || applied.Width != target.Width ||
        applied.Track != target.Track || applied.Wheelbase != target.Wheelbase || applied.Lift != target.Lift;

    // Fusion transmits the solver dimensions in metres and kg m². They
    // already include Tire Shop, tuning and any in-progress host growth.
    internal bool Valid => float.IsFinite(Radius) && Radius is > .05f and < 9f &&
        float.IsFinite(Inertia) && Inertia > 0f;
}
