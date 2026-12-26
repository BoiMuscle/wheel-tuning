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
        var max = new WheelSettings(1.4f, 1.6f, 1.15f, .3f, 2f);
        Check(!new PreviewFit(fitted, fitted).Visible, "unchanged panel");
        Check(!new PreviewFit(stock, default).Visible, "invalid draft");
        Check(!new PreviewFit(stock, fitted with { Width = float.NaN }).Visible, "invalid tire width");
        Check(!new PreviewFit(fitted with { Track = 3f }, stock).Visible, "invalid baseline");

        // Front and rear have different widths. Deltas use distances from
        // each axle midpoint even if the origin is not centered.
        const float r = .4508f;
        foreach (var installed in new[] { stock, fitted, max })
        foreach (var draft in new[] { stock, fitted, max })
        {
            var view = new PreviewFit(installed, draft);
            Check(view.Visible == (installed != draft), "only show actual edits");
            Near(installed.Diameter * view.DiameterRatio, draft.Diameter, "absolute radial scale");
            Near(installed.Width * view.WidthRatio, draft.Width, "absolute lateral scale");
            Near(r * installed.Diameter + view.WheelRise(r), r * draft.Diameter, "contact height");
            Near(view.BodyRise(r) - view.WheelRise(r), draft.Lift - installed.Lift, "suspension clearance");
            foreach (float side in new[] { -.7f, .7f, -.82f, .82f })
                Near(side * installed.Track + view.Lateral(side), side * draft.Track, "axle track");
            foreach (float end in new[] { -1.472f, 1.472f })
                Near(end * installed.Wheelbase + view.Longitudinal(end), end * draft.Wheelbase, "axle spacing");
        }
        var lift = new PreviewFit(fitted, fitted with { Lift = .3f });
        Near(lift.BodyRise(r), .13f, "raise from paid ride height");
        Near(lift.WheelRise(r), 0f, "lift leaves tire contact patch on ground");
        var wide = new PreviewFit(fitted, fitted with { Width = 1.6f });
        Near(wide.Lateral(.71f), 0f, "width leaves axle centers alone");
        Near(wide.WheelRise(r), 0f, "width leaves contact height alone");

        // Simulate dragging across the entire range, reversing and discarding.
        // Each display frame starts with the same paid setup, with no rebasing.
        ulong sent = WheelWire.Pack(fitted);
        for (int i = 0; i <= 200; ++i)
        {
            float current = (200 - Math.Abs(i - 100)) / 100f;
            var view = new PreviewFit(fitted, fitted with { Track = current });
            Near(fitted.Track * .7f + view.Lateral(.7f), current * .7f, "continuous track drag");
            Check(WheelWire.Pack(view.Paid) == sent, "published setup stays paid");
        }
        return checks;
    }
}
