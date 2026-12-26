using System;
using WheelTuning;

internal static class PreviewTests
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool ok, string what)
        {
            if (!ok) throw new Exception("Preview failed: " + what);
            ++checks;
        }
        void Near(float actual, float expected, string what) =>
            Check(MathF.Abs(actual - expected) < .00001f, what);

        var stock = WheelSettings.Default;
        var fitted = new WheelSettings(1.25f, 1.48f, 1.09f, .17f, 1.52f);
        var legacy = new WheelSettings(1.4f, 1.6f, 1.15f, .3f, 2f);
        var max = legacy with { Diameter = 2.8f, Wheelbase = 1.725f };
        Check(max.IsValid && WheelSettings.MaxDiameter == 2.8f && WheelSettings.MaxWheelbase == 1.725f &&
              WheelSettings.LegacyMaxWheelbase == 1.15f, "extended fitment limits");
        Check(!(max with { Diameter = 2.81f }).IsValid && !(max with { Wheelbase = 1.73f }).IsValid,
              "limits reject out-of-range wheel geometry");
        Check(!new PreviewFit(fitted, fitted).Visible, "unchanged panel");
        Check(!new PreviewFit(stock, default).Visible, "invalid draft");
        Check(!new PreviewFit(stock, fitted with { Width = float.NaN }).Visible, "invalid tire width");
        Check(!new PreviewFit(fitted with { Track = 3f }, stock).Visible, "invalid baseline");

        // Front and rear have different widths. Deltas use distances from
        // each axle midpoint even if the origin is not centered.
        const float r = .4508f;
        var setups = new[] { stock, fitted, legacy, legacy with { Wheelbase = 1.155f }, max };
        foreach (var installed in setups)
        foreach (var draft in setups)
        {
            var view = new PreviewFit(installed, draft);
            Check(view.Visible == (installed != draft), "only show actual edits");
            Near(installed.Diameter * view.DiameterRatio, draft.Diameter, "absolute radial scale");
            Near(installed.Width * view.WidthRatio, draft.Width, "absolute lateral scale");
            Near(r * installed.Diameter + view.WheelRise(r), r * draft.Diameter, "contact height");
            Near(view.BodyRise(r) - view.WheelRise(r), draft.Lift - installed.Lift, "suspension clearance");
            foreach (float side in new[] { -.7f, .7f, -.82f, .82f })
                Near(side * installed.Track + view.Lateral(side), side * draft.Track, "axle track");
            // Absolute installed and previewed locations must agree, including
            // reversing an extended fit back through the old maximum to stock.
            foreach (float z in new[] { -1.679f, -.8f, .2f, 1.265f })
            {
                var axle = FittedAxle.At(z, -1.679f, 1.265f);
                Near(axle.Offset(installed.Wheelbase) + view.Longitudinal(axle),
                    axle.Offset(draft.Wheelbase), "preview matches installed axle displacement");
            }
        }
        var maximum = new PreviewFit(stock, max);
        Near(maximum.DiameterRatio, 2.8f, "maximum wheel mesh diameter");
        Near(r + maximum.WheelRise(r), 1.26224f, "maximum fitted radius at the contact patch");
        Near(maximum.BodyRise(r), 1.11144f, "maximum diameter plus lift");
        var low = new WheelHeight(1f, 0f);
        var high = new WheelHeight(2.8f, .3f);
        Check(low.Step(high, r, 0f) == low, "no growth during a paused physics step");
        Check(low.Step(high, r, float.NaN) == low, "invalid timestep ignored");
        Check(high.Step(high, r, .02f) == high, "steady target does not compound");
        Check(high.Step(low, r, .02f) == low, "stock reset leaves gravity to seat the car");
        var lag = low.Step(high, r, 3f);
        Near((lag.Diameter - 1f) * r + lag.Lift, .015f, "long step cannot inject a large force");
        foreach (int hz in new[] { 30, 50, 60, 120 })
        {
            var height = low;
            for (int step = 1; step <= hz * 4; step++)
            {
                var previous = height;
                height = height.Step(high, r, 1f / hz);
                float growth = (height.Diameter - previous.Diameter) * r + height.Lift - previous.Lift;
                Check(growth >= 0f && growth <= .30f / hz + .000001f, "bounded growth per physics tick");
                if (step == hz)
                {
                    Near((height.Diameter - 1f) * r + height.Lift, .30f, "speed independent of fixed timestep");
                    var current = max with { Diameter = height.Diameter, Lift = height.Lift };
                    var reopened = new PreviewFit(current, stock);
                    Near(reopened.BodyRise(r), -.30f, "reopened draft relative to physical fit");
                    Near(height.Diameter * reopened.DiameterRatio, 1f, "reopened mesh at stock");
                    Check(height.Step(low, r, 1f / hz) == low, "cancel growth before reaching target");
                }
            }
            Check(height == high, "maximum reached exactly without drift");
        }
        var retarget = new WheelHeight(1.7f, .2f).Step(new WheelHeight(2.8f, 0f), r, .02f);
        Near((retarget.Diameter - 1.7f) * r, .006f, "lift reduction cannot conceal a sudden radius increase");
        Check(retarget.Lift < .2f && retarget.Lift > 0f, "opposing lift interpolated proportionally");

        // Deliberately offset the chassis origin from the axle midpoint.
        // A four metre wheelbase at 115% has a 30 cm shift at both ends.
        // At 172.5%, the additional 2.30 metres are entirely behind the front.
        var front = FittedAxle.At(2.5f, -1.5f, 2.5f);
        var rear = FittedAxle.At(-1.5f, -1.5f, 2.5f);
        var middle = FittedAxle.At(.5f, -1.5f, 2.5f);
        var intermediate = FittedAxle.At(-.5f, -1.5f, 2.5f);
        Near(front.Offset(1.15f), .3f, "original front extension");
        Near(rear.Offset(1.15f), -.3f, "original rear extension");
        Near(front.Offset(1.725f), .3f, "front remains at 115%");
        Near(rear.Offset(1.725f), -2.6f, "rear gets the full extra extension");
        Near(middle.Offset(1.725f), -1.15f, "middle follows the axle midpoint");
        Near(intermediate.Offset(1.725f), -1.875f, "asymmetric intermediate axle");
        var reset = new PreviewFit(max, stock);
        Near(reset.Longitudinal(front), -.3f, "reset front to stock");
        Near(reset.Longitudinal(rear), 2.6f, "reset rear to stock");
        Near(reset.Longitudinal(middle), 1.15f, "reset middle to stock");
        Near(reset.DiameterRatio * 2.8f, 1f, "reset radial scale");
        for (int step = 200; step <= 345; step++)
        {
            float scale = step / 200f;
            float frontZ = 2.5f + front.Offset(scale);
            float rearZ = -1.5f + rear.Offset(scale);
            Near(frontZ - rearZ, 4f * scale, "wheelbase follows every half-percent");
            Near(.5f + middle.Offset(scale), (frontZ + rearZ) / 2f, "middle stays centered");
            Near(-.5f + intermediate.Offset(scale), rearZ + scale, "uneven spacing preserved");
            if (step <= 230) Near(frontZ + rearZ, 1f, "legacy range stays centered");
            else Check(front.Offset(scale) == front.Offset(1.15f), "front locked throughout extension");
        }
        var lift = new PreviewFit(fitted, fitted with { Lift = .3f });
        Near(lift.BodyRise(r), .13f, "raise from installed ride height");
        Near(lift.WheelRise(r), 0f, "lift leaves tire contact patch on ground");
        var wide = new PreviewFit(fitted, fitted with { Width = 1.6f });
        Near(wide.Lateral(.71f), 0f, "width leaves axle centers alone");
        Near(wide.WheelRise(r), 0f, "width leaves contact height alone");

        // Simulate dragging across the entire range, reversing and discarding.
        // Each display frame starts with the same installed setup.
        ulong sent = WheelWire.Pack(fitted);
        for (int i = 0; i <= 200; ++i)
        {
            float current = (200 - Math.Abs(i - 100)) / 100f;
            var view = new PreviewFit(fitted, fitted with { Track = current });
            Near(fitted.Track * .7f + view.Lateral(.7f), current * .7f, "continuous track drag");
            Check(WheelWire.Pack(view.Installed) == sent, "preview leaves the published setup unchanged");
        }
        return checks;
    }
}
