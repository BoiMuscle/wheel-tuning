using System;
using WheelTuning;

internal static class RockLightTests
{
    internal static int Run()
    {
        int count = 0;
        void Check(bool result, string label)
        {
            if (!result) throw new Exception("Rock light assertion: " + label);
            count++;
        }

        foreach (float radius in new[] { .23f, .45f, .61f, 1.26f, 2.4f, 2.99f })
        {
            foreach (float width in new[] { .15f, .30f, .48f, .92f })
            {
                var left = RockLightPlacement.At(radius, width, -1f, 1f);
                var right = RockLightPlacement.At(radius, width, 1f, 1f);
                var rear = RockLightPlacement.At(radius, width, 1f, -1f);
                Check(left.X == -right.X && right.X > width / 2f, "both visible sidewalls receive light");
                Check(right.Z == -rear.Z && right.Z < 0f, "offset each source towards its rocker");
                Check(left.Y == rear.Y && left.Y > radius * .9f, "lamp above the fitted tire");
                float drop = left.Y + radius;
                float lateral = MathF.Abs(left.X) - width / 2f;
                Check(left.Range * left.Range > drop * drop + lateral * lateral + left.Z * left.Z,
                    "fitted contact patch within the beam's range");
                Check(right.Intensity > 0f && right.Intensity == left.Intensity, "matching output on both sides");
            }
        }
        var burro = RockLightPlacement.At(.4508f, .30f, 1f, 1f);
        var wide = RockLightPlacement.At(.4508f, .48f, 1f, 1f);
        Check(wide.X > burro.X && wide.Y == burro.Y && wide.Range == burro.Range, "widening follows the sidewall");
        var large = RockLightPlacement.At(1.26224f, .30f, 1f, 1f);
        Check(large.Y > burro.Y && large.Range > burro.Range, "enlarging raises and lengthens the beam");
        Check(burro.Range < 3f, "localized stock Burro lighting");
        var missing = RockLightPlacement.At(float.NaN, float.NaN, -1f, -1f);
        Check(missing == RockLightPlacement.At(0f, 0f, -1f, -1f) &&
            float.IsFinite(missing.X) && missing.Y > 0f && missing.Range > 0f, "unmeasured remote wheel");
        return count;
    }
}
