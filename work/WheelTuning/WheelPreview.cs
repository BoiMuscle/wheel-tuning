using System;
using System.Collections;
using System.Collections.Generic;
using Il2CppVehiclePhysics;
using MelonLoader;
using UnityEngine;

namespace WheelTuning;

// A render pass over the local car's existing meshes. No second vehicle,
// gameplay components, shared assets, colliders or network properties.
internal sealed class WheelPreview
{
    private sealed class Pose
    {
        internal readonly Transform Node;
        private Vector3 position, scale;
        private bool moved, resized;

        internal Pose(Transform node) => Node = node;

        internal void Move(Vector3 worldDelta)
        {
            if (worldDelta.sqrMagnitude < 1e-12f) return;
            position = Node.localPosition;
            moved = true;
            Node.localPosition = position + Node.parent.InverseTransformVector(worldDelta);
        }

        internal void Scale(int axis, float radial, float width)
        {
            if (radial == 1f && width == 1f) return;
            scale = Node.localScale;
            resized = true;
            Node.localScale = new Vector3(scale.x * (axis == 0 ? width : radial),
                scale.y * (axis == 1 ? width : radial), scale.z * (axis == 2 ? width : radial));
        }

        internal void Restore()
        {
            if (resized && Node) Node.localScale = scale;
            if (moved && Node) Node.localPosition = position;
            moved = resized = false;
        }
    }

    private readonly List<(Pose Mesh, int Axis, float X, FittedAxle Axle, float Radius)> wheels = new();
    private readonly List<Pose> body = new();
    private GameObject car;
    private WheelGeometry geometry;
    private bool scheduled;
    private float meanRadius;
    internal bool Showing { get; private set; }
    internal WheelSettings Draft { get; private set; }
    internal Transform Wheel => wheels.Count == 0 ? null : wheels[0].Mesh.Node;
    internal Transform Body { get; private set; }
    internal float BodyOffset { get; private set; }

    internal void AddWheel(Transform node, int axis, float x, FittedAxle axle, float radius)
    {
        wheels.Add((new Pose(node), axis, x, axle, radius));
    }

    // Some input-owning co-op guests receive a visual proxy without a
    // local VPP solver. Read that tyre's fitted radius from its current mesh.
    private static float ProxyRadius(Transform node, float installedDiameter)
    {
        foreach (var filter in node.GetComponentsInChildren<MeshFilter>(true))
        {
            if (!filter || !filter.sharedMesh) continue;
            var mesh = filter.sharedMesh;
            if (!mesh.name.Contains("tyre", StringComparison.OrdinalIgnoreCase) &&
                !mesh.name.Contains("tire", StringComparison.OrdinalIgnoreCase)) continue;
            var ext = Vector3.Scale(mesh.bounds.extents, filter.transform.lossyScale);
            float measured = MathF.Max(MathF.Abs(ext.x), MathF.Max(MathF.Abs(ext.y), MathF.Abs(ext.z)));
            if (measured > .05f) return measured / installedDiameter;
        }
        return 0f;
    }

    private bool Capture(GameObject root, WheelGeometry installed, float diameter)
    {
        Cancel();
        if (!WheelGeometry.ReadVisuals(root, installed, this) || wheels.Count < 4) return false;
        var anchor = root.transform;
        var blocked = new HashSet<int> { anchor.GetInstanceID() };
        void Protect(Transform node)
        {
            for (var p = node; p && blocked.Add(p.GetInstanceID()); p = p.parent) { }
        }
        foreach (var c in root.GetComponentsInChildren<Collider>(true)) if (c) Protect(c.transform);
        foreach (var r in root.GetComponentsInChildren<Rigidbody>(true)) if (r) Protect(r.transform);
        foreach (var w in root.GetComponentsInChildren<WheelColliderBehaviour>(true)) if (w) Protect(w.transform);
        float sum = 0f;
        for (int i = 0; i < wheels.Count; i++)
        {
            var wheel = wheels[i];
            var hub = wheel.Mesh.Node;
            if (blocked.Contains(hub.GetInstanceID())) return false;
            Protect(hub.parent);
            if (wheel.Radius <= .05f)
            {
                wheel.Radius = ProxyRadius(hub, diameter);
                wheels[i] = wheel;
            }
            sum += wheel.Radius;
        }
        meanRadius = sum / wheels.Count;
        // Choose only the outermost mesh nodes. This includes each LOD but
        // never translates a child twice or moves a gameplay parent.
        float largest = -1f;
        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            if (!renderer || (!renderer.TryCast<MeshRenderer>() && !renderer.TryCast<SkinnedMeshRenderer>())) continue;
            var node = renderer.transform;
            if (blocked.Contains(node.GetInstanceID()) || wheels.Exists(w => node.IsChildOf(w.Mesh.Node))) continue;
            if (renderer.enabled && node.gameObject.activeInHierarchy)
            {
                float size = renderer.bounds.size.sqrMagnitude;
                if (size > largest) { largest = size; Body = node; }
            }
            if (body.Exists(p => node.IsChildOf(p.Node))) continue;
            body.RemoveAll(p => p.Node.IsChildOf(node));
            body.Add(new Pose(node));
        }
        if (body.Count == 0) return false;
        Body ??= body[0].Node;
        car = root;
        geometry = installed;
        return true;
    }

    internal bool Show(GameObject root, WheelGeometry installed, PreviewFit fit)
    {
        RestoreFrame();
        // The chosen preset is saved immediately. During a gradual increase,
        // compare a reopened draft to the wheels as currently simulated.
        if (installed != null) fit = fit with { Installed = installed.CurrentFit(fit.Installed) };
        if (!root || !fit.Visible) { Cancel(); return false; }
        if ((!car || car != root || geometry != installed ||
             wheels.Exists(w => !w.Mesh.Node) || body.Exists(p => !p.Node)) &&
            !Capture(root, installed, fit.Installed.Diameter)) return false;
        var frame = root.transform;
        Draft = fit.Draft;
        BodyOffset = fit.BodyRise(meanRadius);
        Showing = true;
        foreach (var wheel in wheels)
        {
            wheel.Mesh.Move(frame.TransformVector(new Vector3(fit.Lateral(wheel.X),
                fit.WheelRise(wheel.Radius), fit.Longitudinal(wheel.Axle))));
            wheel.Mesh.Scale(wheel.Axis, fit.DiameterRatio, fit.WidthRatio);
        }
        if (BodyOffset != 0f)
        {
            var delta = frame.TransformVector(new Vector3(0f, BodyOffset, 0f));
            foreach (var pose in body) pose.Move(delta);
        }
        if (!scheduled) MelonCoroutines.Start(FinishFrames());
        return true;
    }

    private IEnumerator FinishFrames()
    {
        scheduled = true;
        try
        {
            var wait = new WaitForEndOfFrame();
            while (car)
            {
                yield return wait;
                RestoreFrame();
            }
        }
        finally { scheduled = false; }
    }

    internal void RestoreFrame()
    {
        if (!Showing) return;
        foreach (var wheel in wheels) wheel.Mesh.Restore();
        foreach (var pose in body) pose.Restore();
        Showing = false;
    }

    internal void Cancel()
    {
        RestoreFrame();
        car = null;
        geometry = null;
        Body = null;
        Draft = default;
        BodyOffset = 0f;
        wheels.Clear();
        body.Clear();
    }
}
