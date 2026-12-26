using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppFunCore.Managers;
using Il2CppVehiclePhysics;
using UnityEngine;

namespace WheelTuning;

internal static class MechanicTarp
{
    private const float ParkedSpeed = .75f;
    private const float MaxSurfaceGap = .75f;
    private static MerchantTrigger site;
    private static Transform tarp;
    private static Bounds footprint;
    private static float nextSearch;
    private static VehicleBase sampledCar;
    private static Vector3 previousPosition;
    private static float sampleTime;
    private static bool parked;
    private static readonly List<(Transform hub, MeshFilter tyre, WheelColliderBehaviour wheel)> visuals = new();

    internal static bool InDrivingView(FusionPlayer player)
    {
        if (!player || !player.Object || !player.Object.IsValid || !player.HasInputAuthority ||
            StateLobbyMenu.IsInLobby || StateMapScreen.IsOpen) return false;
        var machine = GameStateManager.Instance?.gameStateMachine;
        if (machine?.stateStack == null || machine.stateStack.Count == 0 ||
            machine.PeekState()?.TryCast<StateGame>() == null) return false;
        return player.vehicleBase && player.vehicleBase.gameObject.activeInHierarchy;
    }

    // The merchant's interaction sphere also covers the ground outside the tarp.
    internal static bool Eligible(FusionPlayer player)
    {
        if (!InDrivingView(player)) return false;
        var car = player.vehicleBase;
        var body = car.cachedRigidbody ? car.cachedRigidbody : player.rigidbody;
        bool dynamic = body && !body.isKinematic;
        if (dynamic && body.linearVelocity.sqrMagnitude > ParkedSpeed * ParkedSpeed) return false;
        if ((!site || !tarp || !site.isActiveAndEnabled) && !FindSite()) return false;
        if (site.isInMerchant || !tarp.gameObject.activeInHierarchy) return false;
        if (dynamic && car.initialized && site.playerIsInsideTrigger && OnSurface(car)) return true;

        // An input-owning guest may only have an interpolated rig. Such a car
        // may receive neither collision callbacks nor local VPP contacts.
        return !player.HasStateAuthority && VisuallyParked(car);
    }

    private static bool FindSite()
    {
        float now = Time.realtimeSinceStartup;
        if (now < nextSearch) return false;
        nextSearch = now + .75f;
        site = null;
        tarp = null;
        sampledCar = null;
        visuals.Clear();
        foreach (var trigger in UnityEngine.Object.FindObjectsOfType<MerchantTrigger>())
        {
            // One exterior site per area. Keep it while parked elsewhere so
            // a stationary car never forces repeated whole-scene searches.
            if (!trigger || !trigger.isActiveAndEnabled ||
                !trigger.pointOfInterest || !trigger.pointOfInterest.TryCast<Merchant>()) continue;
            // This hierarchy is shared by the Canada and Algeria maps. The
            // smaller GroundTarp_1 and the lobby's duplicate are not bays.
            var meshNode = trigger.transform.Find("Props/GroundTarp/GroundTarp_LOD0");
            if (!meshNode) continue;
            var filter = meshNode.GetComponent<MeshFilter>();
            var mesh = filter ? filter.sharedMesh : null;
            if (!mesh || mesh.name != "GroundTarp_LOD0") continue;
            var bounds = mesh.bounds;
            if (!(bounds.size.x > 0f && bounds.size.z > 0f)) continue;
            site = trigger;
            tarp = meshNode;
            footprint = bounds;
            return true;
        }
        return false;
    }

    private static bool OnSurface(VehicleBase vehicle)
    {
        var states = vehicle.wheelState;
        if (states == null || states.Length < 4) return false;
        Vector3 sum = Vector3.zero;
        float contactY = 0f;
        int grounded = 0;
        for (int i = 0; i < states.Length; i++)
        {
            var state = states[i];
            if (state == null || !state.wheelCol) return false;
            sum += state.wheelCol.transform.position;
            if (!state.grounded || state.wheelContact == null) continue;
            contactY += tarp.InverseTransformPoint((Vector3)state.wheelContact.point).y;
            grounded++;
        }
        if (grounded < 2) return false;
        // The native mesh uses centimetres and rotates relative to the site.
        // Project the axle midpoint into that mesh, not the world AABB.
        float gap = (contactY / grounded - footprint.center.y) * tarp.lossyScale.y;
        return MathF.Abs(gap) <= MaxSurfaceGap && Inside(sum / states.Length);
    }

    private static bool Inside(Vector3 position)
    {
        var p = tarp.InverseTransformPoint(position);
        var center = footprint.center;
        var half = footprint.extents;
        return MathF.Abs(p.x - center.x) <= half.x && MathF.Abs(p.z - center.z) <= half.z;
    }

    private static bool VisuallyParked(VehicleBase car)
    {
        var position = car.transform.position;
        float now = Time.realtimeSinceStartup;
        float elapsed = now - sampleTime;
        if (sampledCar != car || elapsed < 0f || elapsed > 1f)
        {
            visuals.Clear();
            sampledCar = car;
            previousPosition = position;
            sampleTime = now;
            parked = false;
            return false;
        }
        // Check movement against a short sample rather than relying on the
        // velocity of a kinematic body. Rechecks in the same frame are valid.
        float allowed = ParkedSpeed * elapsed + .01f;
        if ((position - previousPosition).sqrMagnitude > allowed * allowed) parked = false;
        else if (elapsed >= .15f) parked = true;
        if (elapsed >= .15f)
        {
            previousPosition = position;
            sampleTime = now;
        }
        if (!parked || !Inside(position)) return false;

        if (visuals.Count < 4) FindWheels(car);
        if (visuals.Count < 4) return false;
        Vector3 sum = Vector3.zero;
        int touching = 0;
        float heightScale = tarp.lossyScale.y;
        foreach (var (hub, tyre, wheel) in visuals)
        {
            if (!hub || !hub.gameObject.activeInHierarchy || (!tyre && !wheel))
            {
                visuals.Clear();
                return false;
            }
            var center = hub.position;
            sum += center;
            float radius = wheel ? wheel.tireRadius : 0f;
            // Rotating tyre mesh bounds are local. Their widest dimension
            // gives the fitted outside diameter without a world-AABB wobble.
            if (tyre && tyre.sharedMesh)
            {
                var ext = Vector3.Scale(tyre.sharedMesh.bounds.extents, tyre.transform.lossyScale);
                radius = MathF.Max(MathF.Abs(ext.x), MathF.Max(MathF.Abs(ext.y), MathF.Abs(ext.z)));
            }
            float height = (tarp.InverseTransformPoint(center).y - footprint.center.y) * heightScale;
            if (radius > .05f && MathF.Abs(height - radius) <= .25f) touching++;
        }
        return touching * 2 >= visuals.Count && Inside(sum / visuals.Count);
    }

    private static void FindWheels(VehicleBase car)
    {
        visuals.Clear();
        foreach (var updater in car.GetComponentsInChildren<WheelTransformUpdater>(true))
        {
            if (!updater) continue;
            var hub = updater.wheelTransform;
            if (!hub) hub = updater.GetTargetWheel();
            if (!hub || !hub.IsChildOf(car.transform) || visuals.Exists(v => v.hub == hub)) continue;
            MeshFilter tyre = null;
            foreach (var filter in hub.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!filter || !filter.sharedMesh) continue;
                string name = filter.sharedMesh.name;
                if (!name.Contains("tyre", StringComparison.OrdinalIgnoreCase) &&
                    !name.Contains("tire", StringComparison.OrdinalIgnoreCase)) continue;
                tyre = filter;
                break;
            }
            visuals.Add((hub, tyre, hub.GetComponentInParent<WheelColliderBehaviour>()));
        }
    }
}
