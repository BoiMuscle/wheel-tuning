using System;
using WheelTuning;

internal static class WheelDimensionTests
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool condition, string reason)
        {
            if (!condition) throw new Exception("Wheel dimensions: " + reason);
            checks++;
        }

        var fitted = new WheelDimensions(.4508f, 1.36f);
        var requested = new WheelSettings(1.4f, 1.6f, 1.15f, .18f, 1.71f);
        var stock = WheelSettings.Default;
        var host = new WheelDimensions(.56f, 2.8f);
        var measuredHost = new WheelDimensions(.631f, 2.8f);
        Check(measuredHost.NeedsRefresh(measuredHost, .4f), "a guest reset to 0.400 m is repaired even if the host setup has not changed");
        Check(!measuredHost.NeedsRefresh(measuredHost, .63112f), "wire rounding leaves a matched raycast radius alone");
        Check(measuredHost.NeedsRefresh(fitted, .631f), "a fresh inertia or radius reaches the native model");
        Check(WheelDimensions.GeometryChanged(stock, requested, false), "apply new Burro fit");
        Check(fitted.ForSimulation(requested.Diameter, host, true) == host,
            "predicted collider follows the host's absolute dimensions with a different local Tire Shop fit");
        Check(fitted.ForSimulation(requested.Diameter, host, false) == fitted.Scale(requested.Diameter),
            "host keeps its fitted radius and squared inertia scaling");
        Check(fitted.ForSimulation(requested.Diameter, default, true) == fitted.Scale(requested.Diameter),
            "before the first usable snapshot, predict from local fitted dimensions");
        foreach (var empty in new[] { new WheelDimensions(float.NaN, 1f), new(.5f, 0f), new(0f, 2f),
                                     new(10f, 1f), new(.4f, float.PositiveInfinity) })
            Check(!empty.Valid && fitted.ForSimulation(requested.Diameter, empty, true) == fitted.Scale(requested.Diameter),
                "uninitialized or nonfinite host dimensions leave a usable fallback");

        // The host grows wheels in fixed increments. Repeated polls with an
        // unchanged fit must leave the native suspension/steering pose alone.
        var previous = default(WheelDimensions);
        int refreshes = 0;
        for (int i = 0; i < 300; i++)
        {
            var snapshot = i < 12 ? new WheelDimensions(.40f, 1.4f) : host;
            var fit = fitted.ForSimulation(requested.Diameter, snapshot, true);
            if (WheelDimensions.GeometryChanged(requested, requested, fit != previous)) refreshes++;
            previous = fit;
        }
        Check(refreshes == 2, "only initial and changed host dimensions trigger geometry writes");
        Check(!WheelDimensions.GeometryChanged(requested, requested with { Travel = 1.9f, Power = 1.5f }, false),
            "unrelated travel and power changes do not reapply mounts or resize wheels");
        foreach (var changed in new[] { requested with { Lift = .20f }, requested with { Track = 1.85f },
            requested with { Wheelbase = 1.5f }, requested with { Width = 1.3f }, requested with { Diameter = 2.8f } })
            Check(WheelDimensions.GeometryChanged(requested, changed, false), "requested geometry revision is applied");
        return checks;
    }
}
