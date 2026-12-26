using System;
using WheelTuning;

internal static class SuspensionTests
{
    internal static int Run()
    {
        int count = 0;
        void Check(bool ok, string why)
        {
            if (!ok) throw new Exception("Suspension travel: " + why);
            ++count;
        }
        void Near(float actual, float expected, string why) =>
            Check(MathF.Abs(actual - expected) < .000002f, why);

        // Front and rear axles can have different springs and different
        // upgrades. The first setup is a Burro with a fitted 61 cm stroke.
        var burro = new SuspensionSetup(.61f, .4f, 0f);
        foreach (var fitted in new[] { burro, new(.34f, .65f, .018f), new(.78f, .27f, -.01f) })
        {
            var tune = new SuspensionTravel();
            var live = fitted;
            float rest = fitted.Travel * .26f;
            float depth = rest;
            for (int percent = 100; percent <= 200; percent++)
            {
                var target = tune.Update(live, percent / 100f, depth, live.Droop);
                Near(target.Travel, fitted.Travel * (percent / 100f), "fitted stroke");
                Near(target.Travel - target.Droop, fitted.Travel - fitted.Droop, "compression limit");
                float distance = target.Droop - live.Droop;
                depth = SuspensionTravel.Rebase(depth, distance);
                Near(depth + target.Preload, rest + fitted.Preload, "spring load at settled height");
                Near(depth - target.Droop, rest - fitted.Droop, "same wheel position at rest");
                Near(depth - SuspensionTravel.Rebase(depth - distance - .002f, distance), .002f, "damper velocity");
                Check(tune.Update(target, percent / 100f, depth, target.Droop) == target, "steady size");
                live = target;
            }
            for (int tick = 0; tick < 150; tick++)
            {
                float drooped = fitted.Travel * (.2f + tick * .002f);
                live = tune.Update(live, 2f, drooped, live.Droop);
                Near(live.Travel, fitted.Travel * 2f, "compression update cannot multiply the fitted stroke");
                Check(drooped + live.Preload > fitted.Preload, "helper spring carries load");
                Check(drooped + live.Preload < fitted.Preload + fitted.Travel * .08f, "soft extension");
            }
            var reset = tune.Update(live, 1f, .1f, live.Droop);
            Check(!tune.Active && reset == fitted, "exact reset including preload and anchor");
        }

        var corner = new SuspensionTravel();
        var max = corner.Update(burro, 2f, .1592f, burro.Droop);
        Near(max.Travel, 1.22f, "extended fitted stroke");
        Near(max.Droop, .854f, "available extension");
        Near(max.Anchor, .7f, "anchor ratio");
        Near(max.Preload, -.61f, "offset at original spring rate");
        var cross = corner.Update(max, 2f, .4124f, max.Droop);
        Check(MathF.Abs((.4124f + cross.Preload) * 42000f - 1283f) < 2f, "lower wheel on diagonal ledges");
        float knee = .61f * 1.08f;
        var kneeSetup = corner.Update(cross, 2f, knee, cross.Droop);
        Near(kneeSetup.Preload, -.61f, "continuous transition to normal spring");
        var airborne = corner.Update(kneeSetup, 2f, 0f, kneeSetup.Droop);
        Near(airborne.Preload, 0f, "fully extended wheel has no added spring force");
        Near(SuspensionTravel.Rebase(.4124f, -.61f), 0f, "shrink beyond existing contact");
        Near(SuspensionTravel.Rebase(.7692f, -.61f), .1592f, "shrink inside existing contact");
        Near(SuspensionTravel.Rebase(float.NaN, -.61f), 0f, "uninitialized contact history");
        foreach (float bad in new[] { float.PositiveInfinity, float.NegativeInfinity, float.NaN })
        {
            Check(corner.Update(airborne, 2f, bad, airborne.Droop) == airborne, "invalid depth does not propagate");
            Check(corner.Update(airborne, 2f, .4f, bad) == airborne, "invalid live limit does not propagate");
        }
        var swapped = corner.Update(airborne, 2f, .1592f, burro.Droop);
        Near(swapped.Preload, -.61f, "new contact model uses fitted droop");
        var upgraded = corner.Update(swapped with { Travel = .72f }, 2f, .1592f, .72f * burro.Anchor);
        Near(upgraded.Travel, 1.44f, "genuine single-field refit");
        Check(corner.Update(upgraded, 1f, 0f, upgraded.Droop) == (burro with { Travel = .72f }),
              "refit retains original untouched fields");
        var unsupported = new SuspensionSetup(0f, 0f, 0f);
        Check(corner.Update(unsupported, 2f, 0f, 0f) == unsupported && !corner.Active, "no spring to tune");
        Check(corner.Update(burro, 2.01f, .1592f, .244f) == burro && !corner.Active, "out-of-range factor");
        return count;
    }
}
