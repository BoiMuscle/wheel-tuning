using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppVehiclePhysics;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace WheelTuning;

internal sealed class RockLights
{
    private sealed class Mount
    {
        internal Transform Pivot, Wheel;
        internal WheelColliderBehaviour Collider;
        internal WheelTransformUpdater Updater;
        internal bool HasCollider, HasUpdater;
        internal MeshFilter Tire;
        private float retryTireAt, retryTireAfter = 1f;
        internal float Side, Axle, InitialWidth, InitialWidthScale;
        internal int WidthAxis;
        internal GameObject Lamp;
        internal Light Light;

        internal bool Attached(Transform body)
        {
            if (!Pivot || !Wheel || !Pivot.IsChildOf(body) || !Wheel.IsChildOf(body)) return false;
            if (HasCollider && !Collider) return false;
            if (!HasUpdater) return true;
            return Updater && (Updater.wheelTransform ? Updater.wheelTransform : Updater.GetTargetWheel()) == Wheel;
        }

        internal void FindTire()
        {
            foreach (var filter in Wheel.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                if (!mesh) continue;
                if (mesh.name.Contains("tyre", StringComparison.OrdinalIgnoreCase) ||
                    mesh.name.Contains("tire", StringComparison.OrdinalIgnoreCase))
                {
                    Tire = filter;
                    retryTireAfter = 1f;
                    return;
                }
            }
            // A remote rig may stream its meshes after its wheel transforms.
            // Stop scanning once the mesh arrives, and back off for wheels
            // without a separately named tire.
            retryTireAt = Time.realtimeSinceStartup + retryTireAfter;
            retryTireAfter = MathF.Min(15f, retryTireAfter * 2f);
        }

        internal void Illuminate(Transform body, WheelGeometry geometry)
        {
            if (!Tire && Time.realtimeSinceStartup >= retryTireAt) FindTire();
            float radius = Collider ? Collider.tireRadius : 0f;
            var offset = Vector3.zero;
            if (geometry != null && geometry.TryObserverMountOffset(Wheel, out offset, out float visualRadius))
                radius = visualRadius;
            float width = InitialWidth * Mathf.Abs(Wheel.lossyScale[WidthAxis]) / InitialWidthScale;
            // Visual-only guests may have no wheel solver. The fitted mesh
            // bounds include the current wheel diameter and width scales.
            var mesh = Tire ? Tire.sharedMesh : null;
            if (mesh)
            {
                var e = Vector3.Scale(mesh.bounds.extents, Tire.transform.lossyScale);
                float x = MathF.Abs(e.x), y = MathF.Abs(e.y), z = MathF.Abs(e.z);
                if (radius <= .05f) radius = MathF.Max(x, MathF.Max(y, z));
                width = 2f * MathF.Min(x, MathF.Min(y, z));
            }
            var fit = RockLightPlacement.At(radius, width, Side, Axle);
            if (!Lamp)
            {
                Lamp = new GameObject("Wheel Tuning Rock Light");
                Lamp.SetActive(false);
                Lamp.hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;
                Lamp.transform.SetParent(body, false);
                Light = Lamp.AddComponent<Light>();
                Light.type = LightType.Spot;
                Light.spotAngle = 112f;
                Light.innerSpotAngle = 65f;
                Light.color = new Color(1f, .90f, .77f);
                Light.shadows = LightShadows.None;
                Light.bounceIntensity = 0f;
                // The wheel material uses rendering layer 2; the ground
                // can use layer 1. Keep both URP's light list and the native
                // Light on the same mask for per-pixel additional lighting.
                var data = Lamp.GetComponent<UniversalAdditionalLightData>();
                if (!data) data = Lamp.AddComponent<UniversalAdditionalLightData>();
                data.renderingLayers = uint.MaxValue;
                Light.renderingLayerMask = -1;
            }
            var node = Lamp.transform;
            node.position = Pivot.position + offset + body.right * fit.X + body.up * fit.Y + body.forward * fit.Z;
            node.rotation = Quaternion.LookRotation(-body.up + body.right * (fit.X < 0 ? .27f : -.27f)
                + body.forward * (fit.Z < 0 ? .29f : -.29f), body.forward);
            Light.range = fit.Range;
            Light.intensity = fit.Intensity;
            if (!Lamp.activeSelf) Lamp.SetActive(true);
        }
    }

    private GameObject car;
    private WheelGeometry source;
    private readonly List<Mount> mounts = new();
    private float retryAt;

    internal void Add(Transform pivot, Transform wheel, WheelColliderBehaviour collider, float side,
        float axle, float width, int axis, WheelTransformUpdater updater)
    {
        var mount = new Mount { Pivot = pivot, Wheel = wheel, Collider = collider, HasCollider = collider,
            Updater = updater, HasUpdater = updater, Side = side, Axle = axle, InitialWidth = width,
            WidthAxis = axis, InitialWidthScale = MathF.Max(.001f, MathF.Abs(wheel.lossyScale[axis])) };
        mount.FindTire();
        mounts.Add(mount);
    }

    internal void Update(GameObject root, WheelGeometry geometry)
    {
        if (car != root) Clear();
        if (!root) return;
        car = root;
        var body = root.transform;
        try
        {
            bool stale = mounts.Count > 0 && source.LightMountsChanged();
            if (!stale)
                foreach (var mount in mounts)
                    if (!mount.Attached(body)) { stale = true; break; }
            if (stale) { Clear(); car = root; }
            if (mounts.Count == 0)
            {
                if (Time.realtimeSinceStartup < retryAt) return;
                retryAt = Time.realtimeSinceStartup + 1f;
                source ??= new WheelGeometry(root);
                if (!source.ReadLightMounts(this)) return;
            }
            foreach (var mount in mounts) mount.Illuminate(body, geometry);
        }
        catch
        {
            Clear();
            car = root;
            retryAt = Time.realtimeSinceStartup + 1f;
            throw;
        }
    }

    internal void Clear()
    {
        foreach (var mount in mounts)
        {
            if (!mount.Lamp) continue;
            mount.Lamp.SetActive(false);
            UnityEngine.Object.Destroy(mount.Lamp);
        }
        mounts.Clear();
        source = null;
        car = null;
        retryAt = 0f;
    }
}
