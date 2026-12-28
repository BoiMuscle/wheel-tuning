using System;

namespace WheelTuning;

// Interpolate host samples on the guest's monotonic clock. Repeated camera
// renders between packets must neither restart the blend nor integrate errors.
internal sealed class WheelPosePlayback
{
    private float[] from;
    private WheelPoseSample target;
    private double duration;

    internal void Accept(WheelPoseSample next)
    {
        if (next.Corners == null || ReferenceEquals(target.Corners, next.Corners)) return;
        double gap = next.ReceivedAt - target.ReceivedAt;
        bool continuous = from != null && from.Length == next.Corners.Length &&
            gap > 0 && gap < .4 && next.HostTick > target.HostTick;
        if (from == null || from.Length != next.Corners.Length) from = new float[next.Corners.Length];
        for (int i = 0; i < from.Length; i++)
            from[i] = continuous ? Height(i, next.ReceivedAt) : next.Corners[i].Height;
        target = next;
        duration = continuous ? Math.Clamp(gap, .035, .12) : 0;
    }

    internal float Height(int index, double now)
    {
        float t = duration > 0 ? (float)Math.Clamp((now - target.ReceivedAt) / duration, 0, 1) : 1f;
        return from[index] + (target.Corners[index].Height - from[index]) * t;
    }
}
