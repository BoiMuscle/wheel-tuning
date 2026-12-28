using System;
using Il2Cpp;
using Il2CppVehiclePhysics;
using UnityEngine;

namespace WheelTuning;

// Fusion's guest simulation can predict a different spring position even on a
// parked vehicle. Sample the host's rotating hubs in chassis space. On guests,
// present their heights to the gameplay camera for the duration of its render.
internal sealed class WheelPoseRig
{
    private sealed class Corner
    {
        internal WheelColliderBehaviour Collider;
        internal Transform Hub;
        internal VPFunselektor3DRaycastWheelCollider Ray;
        internal VPStandardWheelCollider Standard;
        internal VPFunselektor3DWheelCollider Solid;
        internal Vector3 Before, Written;
        internal bool Moved;
        internal float Inertia => Ray ? Ray.inertia : Standard ? Standard.inertia :
            Solid ? Solid.inertia : Collider.wheelInertia;
    }

    private readonly VehicleBase vehicle;
    private readonly Transform body;
    private readonly WheelPosePlayback playback = new();
    private Corner[] corners;
    private float nextCheck;
    private bool drawing;

    internal WheelPoseRig(VehicleBase vehicle)
    {
        this.vehicle = vehicle;
        body = vehicle.transform;
    }

    private bool Bind()
    {
        if (!vehicle || !vehicle.initialized || !body) return false;
        if (corners != null && Time.unscaledTime < nextCheck) return true;
        var states = vehicle.wheelState;
        if (states == null || states.Length < 4 || states.Length > WheelPoseWire.MaxWheels) return false;
        nextCheck = Time.unscaledTime + .5f;
        if (corners == null || corners.Length != states.Length) corners = new Corner[states.Length];
        for (int i = 0; i < corners.Length; ++i)
        {
            var collider = states[i]?.wheelCol;
            if (!collider) { nextCheck = 0; return false; }
            collider.GetVisualTransforms(out var hub, out _, out _);
            if (!hub || !hub.parent || hub == body || !hub.IsChildOf(body)) { nextCheck = 0; return false; }
            if (corners[i]?.Collider == collider && corners[i].Hub == hub) continue;
            corners[i] = new Corner { Collider = collider, Hub = hub,
                Ray = collider.TryCast<VPFunselektor3DRaycastWheelCollider>(),
                Standard = collider.TryCast<VPStandardWheelCollider>(),
                Solid = collider.TryCast<VPFunselektor3DWheelCollider>() };
        }
        return true;
    }

    internal bool ReadHost(int owner, uint car, out WheelPoseCar pose)
    {
        pose = default;
        if (!Bind()) return false;
        var values = new WheelPoseCorner[corners.Length];
        for (int i = 0; i < values.Length; ++i)
        {
            var c = corners[i];
            if (!c.Hub || !c.Collider) { nextCheck = 0; return false; }
            values[i] = new WheelPoseCorner(body.InverseTransformPoint(c.Hub.position).y,
                vehicle.GetWheelRadius(i), c.Inertia);
            if (!WheelPoseWire.ValidCorner(values[i])) return false;
        }
        pose = new WheelPoseCar(owner, car, values);
        return true;
    }

    internal void Draw(WheelPoseSample sample, double now, WheelPreview preview)
    {
        if (!Bind() || sample.Corners == null || sample.Corners.Length != corners.Length) return;
        playback.Accept(sample);
        for (int i = 0; i < corners.Length; ++i)
        {
            var c = corners[i];
            if (!c.Hub || !c.Hub.parent) { nextCheck = 0; continue; }
            float y = playback.Height(i, now) + (preview?.WheelOffset(c.Hub) ?? 0f);
            float delta = y - body.InverseTransformPoint(c.Hub.position).y;
            if (!float.IsFinite(delta) || MathF.Abs(delta) < .00005f) continue;
            c.Before = c.Hub.localPosition;
            c.Written = c.Before + c.Hub.parent.InverseTransformVector(body.TransformVector(Vector3.up * delta));
            c.Moved = drawing = true;
            c.Hub.localPosition = c.Written;
        }
    }

    internal void Restore()
    {
        if (!drawing) return;
        foreach (var c in corners)
        {
            if (c == null || !c.Moved) continue;
            if (c.Hub && (c.Hub.localPosition - c.Written).sqrMagnitude < 1e-10f) c.Hub.localPosition = c.Before;
            c.Moved = false;
        }
        drawing = false;
    }
}
