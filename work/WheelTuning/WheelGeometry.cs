using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Il2Cpp;
using Il2CppVehiclePhysics;
using MelonLoader;
using UnityEngine;

namespace WheelTuning;

// One instance per live car. All distances below are relative to the vehicle,
// never world Z, and the starting tyres include any sizes fitted by Tire Shop.
internal sealed class WheelGeometry
{
    private readonly GameObject car;
    private readonly List<Corner> corners = new();
    private VehicleBase vehicle;
    private VPVehicleController controller;
    private float wheelbase, cachedBase, axleTolerance;
    private float lastSpacing = 1f, lastTrack = 1f, lastLift, lastDiameter = 1f, lastWidth = 1f;
    private float lastTravel = 1f;
    private bool initialized, hasPhysics, fitting, checkingLift, retryTravel;
    private WheelSimulationRole role;
    internal WheelPoseCorner[] VerifiedHostFit { private get; set; }
    private bool growing;
    private bool observerMoved;
    private WheelHeight requested;
    private string lastLog;
    public string Status { get; private set; } = "Waiting for wheels";

    public WheelGeometry(GameObject root) { car = root; }

    private static bool Near(float a, float b) => MathF.Abs(a - b) < 0.00001f;
    private static bool Same(Vector3 a, Vector3 b) =>
        Near(a.x, b.x) && Near(a.y, b.y) && Near(a.z, b.z);

    // Tire Shop periodically compares the live wheel radii, moments of inertia
    // and bump-stop scales against its last fit. If it sees tuned values it
    // treats them as a new stock vehicle and adds its size step a second time.
    // Expose the fitted dimensions only for its check/refit, on that car only.
    private static HarmonyLib.Harmony shopPatches;
    private static readonly Dictionary<int, WeakReference<WheelGeometry>> activeCars = new();

    public static void Initialize()
    {
        if (shopPatches != null) return;
        try
        {
            var assembly = Array.Find(AppDomain.CurrentDomain.GetAssemblies(),
                                      a => a.GetName().Name == "TireShop");
            if (assembly == null) return;
            var sizing = assembly.GetType("TireShop.Sizes+Sizing", true);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            if (sizing.GetField("_car", flags)?.FieldType != typeof(VehicleBase))
                throw new MissingFieldException(sizing.FullName, "_car");
            shopPatches = new HarmonyLib.Harmony("WheelTuning.TireShop.FittedDimensions");
            var finish = new HarmonyMethod(typeof(WheelGeometry), nameof(AfterShop));
            foreach (string method in new[] { "Watch", "Fit", "Take", "Drop" })
            {
                var original = sizing.GetMethod(method, flags) ?? throw new MissingMethodException(sizing.FullName, method);
                var begin = new HarmonyMethod(typeof(WheelGeometry), method == "Take" ? nameof(BeforeTake) : nameof(BeforeShop));
                shopPatches.Patch(original, prefix: begin, finalizer: finish);
            }
            var lift = sizing.GetMethod("LiftNow", flags);
            if (lift != null)
                shopPatches.Patch(lift, prefix: new HarmonyMethod(typeof(WheelGeometry), nameof(BeforeLiftCheck)),
                    finalizer: new HarmonyMethod(typeof(WheelGeometry), nameof(AfterLiftCheck)));
            MelonLogger.Msg("[WheelGeometry] Tire Shop fitted wheel compatibility enabled.");
        }
        catch (Exception e)
        {
            Shutdown();
            MelonLogger.Warning($"[WheelGeometry] Tire Shop compatibility unavailable. Fitted dimensions locked until respawn. {e.Message}");
        }
    }

    public static void Shutdown()
    {
        activeCars.Clear();
        try { shopPatches?.UnpatchSelf(); }
        catch (Exception e) { MelonLogger.Warning($"[WheelGeometry] Tire Shop hook cleanup: {e.Message}"); }
        shopPatches = null;
    }

    // Take receives the incoming vehicle before the sizing object stores it.
    private static void BeforeTake(VehicleBase __0, out WheelGeometry __state) => BeforeShop(__0, out __state);

    private static void BeforeLiftCheck(VehicleBase ____car, out WheelGeometry __state)
    {
        __state = null;
        if (!____car || !activeCars.TryGetValue(____car.GetInstanceID(), out var weak) ||
            !weak.TryGetTarget(out var g) || !g.initialized || g.checkingLift || g.lastTravel == 1f) return;
        g.checkingLift = true;
        __state = g;
        foreach (var c in g.corners) c.ShowFittedTravel(true);
    }

    private static void AfterLiftCheck(WheelGeometry __state)
    {
        if (__state == null) return;
        try { foreach (var c in __state.corners) c.ShowFittedTravel(false); }
        finally { __state.checkingLift = false; }
    }

    private static void BeforeShop(VehicleBase ____car, out WheelGeometry __state)
    {
        __state = null;
        if (!____car || !activeCars.TryGetValue(____car.GetInstanceID(), out var weak) ||
            !weak.TryGetTarget(out var g) || !g.initialized || g.fitting || !g.car ||
            !g.vehicle || !g.vehicle.initialized) return;
        g.fitting = true;
        try
        {
            g.Resize(1f, 1f, fittedOnly: true);
            __state = g;
        }
        catch (Exception e)
        {
            g.fitting = false;
            MelonLogger.Warning($"[WheelGeometry] Could not prepare fitted dimensions: {e.Message}");
        }
    }

    // Harmony finalizers run even when the other mod throws. Only the
    // outermost operation has a state, so nested fits cannot multiply twice.
    private static void AfterShop(WheelGeometry __state, Exception __exception)
    {
        var g = __state;
        if (g == null) return;
        try
        {
            if (g.initialized && g.car && g.vehicle && g.vehicle.initialized)
                g.Resize(g.lastDiameter, g.lastWidth, refitted: __exception == null);
        }
        catch (Exception e)
        {
            MelonLogger.Warning($"[WheelGeometry] Could not reapply tuned dimensions: {e.Message}");
        }
        finally { g.fitting = false; }
    }

    // Never replace a mesh or touch shared assets. Scaling the rotating wheel
    // node covers all LODs, the rim and chains, including rebuilt tyre meshes.
    private sealed class ScaledNode
    {
        public readonly Transform Node;
        private readonly int axis;
        private Vector3 original, applied;
        private bool tuned;
        internal ScaledNode(Transform node, int widthAxis)
        {
            Node = node;
            axis = widthAxis;
            original = node.localScale;
        }

        internal void Set(float diameter, float width, bool refitted, bool restoring)
        {
            if (!Node) return;
            var live = Node.localScale;
            if (restoring && (!tuned || !Same(live, applied))) return;
            if (refitted) original = live;
            applied = new Vector3(original.x * (axis == 0 ? width : diameter),
                                  original.y * (axis == 1 ? width : diameter),
                                  original.z * (axis == 2 ? width : diameter));
            tuned = !Same(original, applied);
            if (!Same(live, applied)) Node.localScale = applied;
        }
    }

    private sealed class Corner
    {
        public int index;
        public WheelColliderBehaviour collider;
        public VPFunselektor3DRaycastWheelCollider ray;
        public VPStandardWheelCollider standard;
        public VPFunselektor3DWheelCollider solid;
        public WheelTransformUpdater updater;
        public Transform wheel, pivot, trax;
        public float offsetX, radius, width, inertia;
        public FittedAxle axle;
        public Vector3 center, start, right, forward, down;
        public Vector3 mountedAt;
        public Vector3 beforeRender, renderedAt;
        public bool movedForRender;
        public readonly List<ScaledNode> scales = new();
        public Steering.WheelData steering;
        public Vector3 steerOrigin;
        public WheelDimensions hostDimensions;

        private SuspensionTravel suspension;
        private bool exposed;

        // Tire Shop checks the physical suspension upgrade independently of
        // its tire sizing. Let that test see just the fitted distance.
        public void ShowFittedTravel(bool show)
        {
            if (!suspension.Active || exposed == show || !collider) return;
            float from = show ? suspension.AppliedTravel : suspension.FittedTravel;
            float to = show ? suspension.FittedTravel : suspension.AppliedTravel;
            if (ray && ray.suspensionTravel == from) ray.suspensionTravel = to;
            else if (standard && standard.suspensionTravel == from) standard.suspensionTravel = to;
            else if (solid && solid.suspensionTravel == from) solid.suspensionTravel = to;
            else { exposed = false; return; }
            exposed = show;
        }

        private static StandardWheelCollider.State Shift(StandardWheelCollider.State state, float added)
        {
            // The damper differentiates contact depth. Move both ends of
            // that history to the new datum without adding any velocity.
            state.contactDepth = SuspensionTravel.Rebase(state.contactDepth, added);
            state.actualContactDepth = SuspensionTravel.Rebase(state.actualContactDepth, added);
            state.prevContactDepth = state.contactDepth == 0f ? 0f :
                SuspensionTravel.Rebase(state.prevContactDepth, added);
            state.prevActualContactDepth = state.actualContactDepth == 0f ? 0f :
                SuspensionTravel.Rebase(state.prevActualContactDepth, added);
            if (state.contactDepth == 0f) state.contactSpeed = 0f;
            return state;
        }

        public void SetTravel(float scale, bool rebaseContacts)
        {
            if (scale == 1f && !suspension.Active) return;
            // VPP refreshes the model from these per-instance authoring
            // fields. Both must agree, even after a wheel model is replaced.
            var update = suspension;
            if (ray)
            {
                var m = ray.m_wheelCollider;
                var live = new SuspensionSetup(ray.suspensionTravel, ray.suspensionAnchor, ray.preloadDistance);
                var next = update.Update(live, scale, m?.m_contactDepth ?? 0f,
                    m == null ? live.Droop : m.suspensionTravel * m.suspensionAnchor);
                if (update.Active) suspension = update;
                if (live.Travel != next.Travel) ray.suspensionTravel = next.Travel;
                if (live.Anchor != next.Anchor) ray.suspensionAnchor = next.Anchor;
                if (live.Preload != next.Preload) ray.preloadDistance = next.Preload;
                if (m != null)
                {
                    float added = next.Droop - m.suspensionTravel * m.suspensionAnchor;
                    if (rebaseContacts && m.m_grounded && float.IsFinite(added) && !Near(added, 0f))
                    {
                        m.m_currentState = Shift(m.m_currentState, added);
                        m.m_contactDepth = SuspensionTravel.Rebase(m.m_contactDepth, added);
                        m.m_actualContactDepth = SuspensionTravel.Rebase(m.m_actualContactDepth, added);
                        if (m.m_contactDepth == 0f) m.m_contactSpeed = 0f;
                    }
                    if (m.suspensionTravel != next.Travel) m.suspensionTravel = next.Travel;
                    if (m.suspensionAnchor != next.Anchor) m.suspensionAnchor = next.Anchor;
                    if (m.preloadDistance != next.Preload) m.preloadDistance = next.Preload;
                }
            }
            else if (standard)
            {
                var m = standard.m_wheelCollider;
                var live = new SuspensionSetup(standard.suspensionTravel, standard.suspensionAnchor, standard.preloadDistance);
                var next = update.Update(live, scale, m?.m_contactDepth ?? 0f,
                    m == null ? live.Droop : m.suspensionTravel * m.suspensionAnchor);
                if (update.Active) suspension = update;
                if (live.Travel != next.Travel) standard.suspensionTravel = next.Travel;
                if (live.Anchor != next.Anchor) standard.suspensionAnchor = next.Anchor;
                if (live.Preload != next.Preload) standard.preloadDistance = next.Preload;
                if (m != null)
                {
                    float added = next.Droop - m.suspensionTravel * m.suspensionAnchor;
                    if (rebaseContacts && m.m_grounded && float.IsFinite(added) && !Near(added, 0f))
                    {
                        m.m_currentState = Shift(m.m_currentState, added);
                        m.m_contactDepth = SuspensionTravel.Rebase(m.m_contactDepth, added);
                        m.m_actualContactDepth = SuspensionTravel.Rebase(m.m_actualContactDepth, added);
                        if (m.m_contactDepth == 0f) m.m_contactSpeed = 0f;
                    }
                    if (m.suspensionTravel != next.Travel) m.suspensionTravel = next.Travel;
                    if (m.suspensionAnchor != next.Anchor) m.suspensionAnchor = next.Anchor;
                    if (m.preloadDistance != next.Preload) m.preloadDistance = next.Preload;
                }
            }
            else if (solid)
            {
                var m = solid.m_wheelCollider;
                var live = new SuspensionSetup(solid.suspensionTravel, solid.suspensionAnchor, solid.preloadDistance);
                var next = update.Update(live, scale, m?.m_contactDepth ?? 0f,
                    m == null ? live.Droop : m.suspensionTravel * m.suspensionAnchor);
                if (update.Active) suspension = update;
                if (live.Travel != next.Travel) solid.suspensionTravel = next.Travel;
                if (live.Anchor != next.Anchor) solid.suspensionAnchor = next.Anchor;
                if (live.Preload != next.Preload) solid.preloadDistance = next.Preload;
                if (m != null)
                {
                    float added = next.Droop - m.suspensionTravel * m.suspensionAnchor;
                    if (rebaseContacts && m.m_grounded && float.IsFinite(added) && !Near(added, 0f))
                    {
                        m.m_currentState = Shift(m.m_currentState, added);
                        m.m_contactDepth = SuspensionTravel.Rebase(m.m_contactDepth, added);
                        m.m_actualContactDepth = SuspensionTravel.Rebase(m.m_actualContactDepth, added);
                        if (m.m_contactDepth == 0f) m.m_contactSpeed = 0f;
                    }
                    if (m.suspensionTravel != next.Travel) m.suspensionTravel = next.Travel;
                    if (m.suspensionAnchor != next.Anchor) m.suspensionAnchor = next.Anchor;
                    if (m.preloadDistance != next.Preload) m.preloadDistance = next.Preload;
                }
            }
            suspension = update;
        }

        public void AddScale(Transform t, int axis)
        {
            if (!t) return;
            foreach (var node in scales)
                if (t == node.Node || t.IsChildOf(node.Node) || node.Node.IsChildOf(t)) return;
            scales.Add(new ScaledNode(t, axis));
        }

        public float ReadWidth() => ray ? ray.tireWidth : standard ? standard.tireWidth :
                                    solid ? solid.tireWidth : 0f;
        public float ReadInertia() => ray ? ray.inertia : standard ? standard.inertia :
                                      solid ? solid.inertia : collider.wheelInertia;

        public void SetPhysics(VehicleBase owner, float diameter, float lateral, bool refitted,
            bool authoritative, bool fittedOnly)
        {
            float live = owner.GetWheelRadius(index);
            // Only the result of a shop operation on unscaled wheels is a new
            // fit. Never infer a base radius from an already tuned live wheel.
            if (refitted && live > 0.05f && live < 3f)
            {
                radius = live;
                inertia = ReadInertia();
                width = ReadWidth();
            }
            var dimensions = new WheelDimensions(radius, inertia).ForSimulation(diameter, hostDimensions,
                !authoritative && !fittedOnly);
            float r = dimensions.Radius, moment = dimensions.Inertia, w = width * lateral;
            if (!Near(live, r) || !Near(collider.tireRadius, r))
                owner.SetWheelRadius(index, r);
            // VPP keeps both an authoring component and a live contact model.
            // Only update dimensions; refreshing the entire vehicle would
            // reset custom grip, springs, dampers and other upgrades.
            if (ray)
            {
                ray.radius = r;
                ray.inertia = moment;
                ray.tireWidth = w;
                var model = ray.m_wheelCollider;
                if (model != null)
                {
                    model.radius = r;
                    model.inertia = moment;
                    model.visualTireWidth = w;
                }
            }
            else if (standard)
            {
                standard.radius = r;
                standard.inertia = moment;
                standard.tireWidth = w;
                var model = standard.m_wheelCollider;
                if (model != null)
                {
                    model.radius = r;
                    model.inertia = moment;
                    model.visualTireWidth = w;
                }
            }
            else if (solid)
            {
                solid.radius = r;
                solid.inertia = moment;
                solid.tireWidth = w;
                var model = solid.m_wheelCollider;
                if (model != null)
                {
                    model.radius = r;
                    model.inertia = moment;
                    model.visualTireWidth = w;
                }
            }
            // The authoring component drives local raycasts. Fusion owns the
            // current and historical solver state on a predicting client.
            if (!authoritative) return;
            var wheels = owner.wheels;
            if (wheels != null && index < wheels.Length && wheels[index] != null)
            {
                var solver = wheels[index];
                var ext = solver.ext;
                if (!Near(ext.radius, r) || !Near(ext.inertia, moment))
                {
                    ext.radius = r;
                    if (moment > 0f) ext.inertia = moment;
                    solver.ext = ext;
                }
            }
        }
    }

    private static int WidthAxis(Transform body, Transform t)
    {
        // Wheel local right usually spins about X. Imported models can use
        // different axes. Steering at full lock is less than 45 degrees.
        Vector3 side = t.InverseTransformDirection(body.right);
        float x = MathF.Abs(side.x), y = MathF.Abs(side.y), z = MathF.Abs(side.z);
        return x >= y && x >= z ? 0 : y >= z ? 1 : 2;
    }

    // Read the exact same anchors as an installation without registering a stock
    // car for fitted-wheel hooks, touching the solver or moving the mounts.
    internal static bool ReadVisuals(GameObject root, WheelGeometry installed, WheelPreview target)
    {
        var source = installed ?? new WheelGeometry(root);
        if (installed == null && !source.Capture(visualsOnly: true)) return false;
        if (!source.initialized || source.fitting || source.car != root) return false;
        foreach (var c in source.corners)
        {
            if (!c.wheel || !c.pivot) return false;
            target.AddWheel(c.wheel, WidthAxis(root.transform, c.wheel), c.offsetX, c.axle, c.radius);
        }
        return true;
    }

    internal bool ReadLightMounts(RockLights lights)
    {
        if (!Capture(visualsOnly: true)) return false;
        foreach (var c in corners)
            lights.Add(c.pivot, c.wheel, c.collider, c.offsetX, c.axle.FromMidpoint, c.width,
                WidthAxis(car.transform, c.wheel), c.updater);
        return true;
    }

    internal bool LightMountsChanged() => hasPhysics ? ReplacedWheel() :
        vehicle && vehicle.initialized && vehicle.wheelState?.Length >= 4;

    private bool Capture(bool visualsOnly = false)
    {
        corners.Clear();
        var body = car.transform;
        vehicle = car.GetComponentInChildren<VehicleBase>(true);
        controller = car.GetComponentInChildren<VPVehicleController>(true);
        var states = vehicle ? vehicle.wheelState : null;
        var updaters = car.GetComponentsInChildren<WheelTransformUpdater>(true);
        hasPhysics = vehicle && vehicle.initialized && states != null && states.Length >= 4;
        if (hasPhysics)
        {
            for (int i = 0; i < states.Length; ++i)
            {
                var wc = states[i]?.wheelCol;
                if (!wc || !wc.transform.IsChildOf(body)) return false;
                wc.GetVisualTransforms(out var rotating, out var hub, out var suspension);
                if (!rotating || rotating == body || !rotating.IsChildOf(body)) return false;
                var c = new Corner {
                    index = i, collider = wc, wheel = rotating,
                    ray = wc.TryCast<VPFunselektor3DRaycastWheelCollider>(),
                    standard = wc.TryCast<VPStandardWheelCollider>(),
                    solid = wc.TryCast<VPFunselektor3DWheelCollider>()
                };
                c.radius = vehicle.GetWheelRadius(i);
                if (!(c.radius > 0.05f && c.radius < 3f)) return false;
                c.width = c.ReadWidth();
                c.inertia = c.ReadInertia();
                corners.Add(c);
            }
        }
        // A remote proxy can have the normal visual hierarchy before or
        // without an active VPP solver. Never synthesize fake wheel physics.
        foreach (var updater in updaters)
        {
            if (!updater) continue;
            var target = updater.wheelTransform;
            if (!target) target = updater.GetTargetWheel();
            if (!target || target == body || !target.IsChildOf(body)) continue;
            var c = corners.Find(k => k.wheel == target);
            if (c == null && !hasPhysics)
            {
                c = new Corner { wheel = target, index = corners.Count };
                corners.Add(c);
            }
            if (c == null) continue;
            c.updater = updater;
            if (updater.traxColliderGameObject) c.trax = updater.traxColliderGameObject.transform;
            var corner = updater.GetWheelCornerFromHierarchy(target);
            if (corner != WheelTransformUpdater.WheelCorner.Unknown)
                c.pivot = updater.FindWheelGroupRoot(target, corner);
        }
        if (corners.Count < 4) return false;
        float minZ = float.MaxValue, maxZ = float.MinValue;
        var ids = new HashSet<int>();
        foreach (var c in corners)
        {
            if (!ids.Add(c.wheel.GetInstanceID())) return false;
            // Select the single-corner group containing the physics anchor.
            // Do not move animated hubs or move a shared axle twice.
            var anchor = c.collider ? c.collider.transform : c.wheel;
            c.center = body.InverseTransformPoint(anchor.position);
            if (!float.IsFinite(c.center.x) || !float.IsFinite(c.center.z)) return false;
            minZ = MathF.Min(minZ, c.center.z);
            maxZ = MathF.Max(maxZ, c.center.z);
            if (!c.pivot || c.pivot == body || !c.pivot.IsChildOf(body) ||
                !anchor.IsChildOf(c.pivot) || ContainsAnotherWheel(c.pivot, c))
            {
                c.pivot = anchor;
                for (var t = anchor.parent; t && t != body; t = t.parent)
                {
                    if (ContainsAnotherWheel(t, c)) break;
                    c.pivot = t;
                    if (c.wheel.IsChildOf(t)) break;
                }
            }
            if (!c.pivot || c.pivot == body || !c.pivot.parent) return false;
            c.start = c.pivot.localPosition;
            c.mountedAt = c.start;
            c.right = c.pivot.parent.InverseTransformVector(body.TransformVector(new Vector3(1f, 0f, 0f)));
            c.forward = c.pivot.parent.InverseTransformVector(body.TransformVector(Vector3.forward));
            c.down = c.pivot.parent.InverseTransformVector(body.TransformVector(new Vector3(0f, -1f, 0f)));
            c.AddScale(c.wheel, WidthAxis(body, c.wheel));
            if (c.trax && c.trax.IsChildOf(body)) c.AddScale(c.trax, 0);
            foreach (var child in c.pivot.GetComponentsInChildren<Transform>(true))
            {
                var name = child.name;
                if (child == c.pivot || name == null) continue;
                if (name.Contains("bump", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("trax", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("tracksphere", StringComparison.OrdinalIgnoreCase))
                    c.AddScale(child, 0);
            }
        }
        wheelbase = maxZ - minZ;
        if (!(wheelbase > 0.4f && wheelbase < 12f)) return false;
        axleTolerance = MathF.Min(.30f, wheelbase * .20f);
        cachedBase = controller ? controller.m_wheelbase : 0f;
        var steering = controller ? controller.m_steering?.m_wheels : null;
        foreach (var c in corners)
        {
            // WheelState order and the chassis origin vary by car. Find each
            // axle by its fitted Z, then scale about its own lateral midpoint.
            float left = c.center.x, right = c.center.x;
            foreach (var other in corners)
            {
                if (MathF.Abs(other.center.z - c.center.z) > axleTolerance) continue;
                left = MathF.Min(left, other.center.x);
                right = MathF.Max(right, other.center.x);
            }
            c.offsetX = c.center.x - (left + right) * .5f;
            c.axle = FittedAxle.At(c.center.z, minZ, maxZ);
            if (hasPhysics && steering != null)
                for (int j = 0; j < steering.Count; ++j)
                {
                    var entry = steering[j];
                    if (entry?.wheelState?.wheelCol != c.collider) continue;
                    c.steering = entry;
                    c.steerOrigin = entry.position;
                    break;
                }
        }
        lastSpacing = lastTrack = lastDiameter = lastWidth = 1f;
        lastLift = 0f;
        lastTravel = 1f;
        initialized = true;
        if (visualsOnly) return true;
        if (hasPhysics && role != WheelSimulationRole.Observer && shopPatches != null)
            activeCars[vehicle.GetInstanceID()] = new WeakReference<WheelGeometry>(this);
        var first = corners[0];
        MelonLogger.Msg($"[WheelGeometry] {car.name}: {corners.Count} wheels, {updaters.Length} visual updaters, "
            + $"pivot={first.pivot.name}, wheel={first.wheel.name}, collider={(first.collider ? first.collider.name : "proxy")}, "
            + $"scale nodes={string.Join(",", first.scales.ConvertAll(s => s.Node.name))}, wheelbase={wheelbase:F3}m, "
            + $"radius={first.radius:F4}m, width={first.width:F4}m, inertia={first.inertia:F4}");
        return true;
    }

    private bool ContainsAnotherWheel(Transform parent, Corner current)
    {
        foreach (var other in corners)
            if (other != current && (other.wheel.IsChildOf(parent) ||
                (other.collider && other.collider.transform.IsChildOf(parent)))) return true;
        return false;
    }

    private bool ReplacedWheel()
    {
        if (!hasPhysics || !vehicle || !vehicle.initialized) return false;
        var states = vehicle.wheelState;
        if (states == null || states.Length == 0) return false;
        foreach (var c in corners)
        {
            if (c.index >= states.Length) return true;
            var current = states[c.index]?.wheelCol;
            if (current && current != c.collider) return true;
        }
        return false;
    }

    private bool MissingCorner(Corner c)
    {
        if (!c.wheel || !c.pivot || !c.wheel.IsChildOf(car.transform) || (hasPhysics && !c.collider)) return true;
        if (!c.updater) return false;
        var target = c.updater.wheelTransform ? c.updater.wheelTransform : c.updater.GetTargetWheel();
        return target && target != c.wheel;
    }

    public bool Apply(WheelSettings target, WheelSimulationRole nextRole)
    {
        if (!car || !target.IsValid || fitting) return false;
        if (initialized && (role != nextRole || !hasPhysics && vehicle && vehicle.initialized &&
            vehicle.wheelState?.Length >= 4 || ReplacedWheel() ||
            corners.Exists(MissingCorner)))
            Reset(nextRole == WheelSimulationRole.Authoritative);
        role = nextRole;
        if (!initialized && !Capture())
        {
            Status = "Waiting for four wheel anchors";
            if (lastLog != Status)
            {
                lastLog = Status;
                MelonLogger.Msg($"[WheelGeometry] {car.name}: {Status} ({corners.Count} recognized, physics={hasPhysics})");
            }
            return false;
        }
        float diameter = target.Diameter, lift = target.Lift;
        if (role != WheelSimulationRole.Observer && hasPhysics) SetTravel(target.Travel);
        bool hostFitChanged = role == WheelSimulationRole.Predicted && ReadHostDimensions();
        requested = new WheelHeight(diameter, lift);
        var current = new WheelHeight(lastDiameter, lastLift);
        var body = role == WheelSimulationRole.Authoritative && hasPhysics && vehicle ? vehicle.cachedRigidbody : null;
        growing = body && !body.isKinematic && (diameter > lastDiameter || lift > lastLift);
        if (growing) { diameter = current.Diameter; lift = current.Lift; }
        var applied = new WheelSettings(lastDiameter, lastWidth, lastSpacing, lastLift, lastTrack);
        if (lastLog == null || WheelDimensions.GeometryChanged(applied, target with { Diameter = diameter, Lift = lift }, hostFitChanged))
            Adjust(diameter, target.Width, target.Wheelbase, lift, target.Track);
        return true;
    }

    private bool ReadHostDimensions()
    {
        if (!hasPhysics || !vehicle.Object || !vehicle.Object.IsValid) return false;
        if (VerifiedHostFit != null && VerifiedHostFit.Length == corners.Count)
        {
            bool refresh = false;
            foreach (var c in corners)
            {
                var actual = VerifiedHostFit[c.index];
                var dims = new WheelDimensions(actual.Radius, actual.Inertia);
                if (!dims.Valid) continue;
                // A native prediction reset can restore the stock raycast radius.
                // Verify the authoring component the raycast actually reads.
                refresh |= dims.NeedsRefresh(c.hostDimensions, vehicle.GetWheelRadius(c.index));
                c.hostDimensions = dims;
            }
            return refresh;
        }
        var snapshot = vehicle.vehicleSnapshot;
        if (snapshot.TickId <= 0) return false;
        var wheels = snapshot.wheels;
        bool changed = false;
        foreach (var c in corners)
        {
            if (c.index >= wheels.Length) continue;
            var ext = wheels.Get(c.index).m_ext0;
            var dimensions = new WheelDimensions(ext.radius, ext.inertia);
            if (!dimensions.Valid || dimensions == c.hostDimensions) continue;
            c.hostDimensions = dimensions;
            changed = true;
        }
        return changed;
    }

    internal WheelSettings CurrentFit(WheelSettings fallback) => initialized ?
        new WheelSettings(lastDiameter, lastWidth, lastSpacing, lastLift, lastTrack, lastTravel) : fallback;

    private Vector3 ObserverOffset(Corner c) => new(c.offsetX * (lastTrack - 1f), -lastLift, c.axle.Offset(lastSpacing));

    internal bool TryObserverMountOffset(Transform wheel, out Vector3 worldOffset, out float radius)
    {
        worldOffset = Vector3.zero;
        radius = 0f;
        if (!initialized || role != WheelSimulationRole.Observer || !car) return false;
        foreach (var c in corners)
        {
            if (c.wheel != wheel) continue;
            worldOffset = car.transform.TransformVector(ObserverOffset(c));
            radius = c.radius * lastDiameter;
            return true;
        }
        return false;
    }

    // Fusion restores suspension motion, but does not replicate the physical
    // mount offsets. Add those offsets to the current native render pose.
    // WheelTransformUpdater remains in charge of steering, spin and axle flex.
    internal bool RenderObserver()
    {
        RestoreObserverFrame();
        if (role != WheelSimulationRole.Observer || !initialized || !car ||
            (lastLift == 0f && lastTrack == 1f && lastSpacing == 1f)) return false;
        var body = car.transform;
        foreach (var c in corners)
        {
            if (!c.wheel || !c.wheel.parent) continue;
            var delta = ObserverOffset(c);
            if (delta.sqrMagnitude == 0f) continue;
            c.beforeRender = c.wheel.localPosition;
            c.renderedAt = c.beforeRender + c.wheel.parent.InverseTransformVector(body.TransformVector(delta));
            c.movedForRender = observerMoved = true;
            c.wheel.localPosition = c.renderedAt;
        }
        return observerMoved;
    }

    internal void RestoreObserverFrame()
    {
        if (!observerMoved) return;
        foreach (var c in corners)
        {
            if (!c.movedForRender) continue;
            // A missed render or an external late pose update can replace our
            // write. The new native pose then already supersedes our offset.
            if (c.wheel && Same(c.wheel.localPosition, c.renderedAt)) c.wheel.localPosition = c.beforeRender;
            c.movedForRender = false;
        }
        observerMoved = false;
    }

    private void SetTravel(float scale, bool allowSolver = true)
    {
        if (scale == 1f && lastTravel == 1f && !retryTravel) return;
        Exception problem = null;
        foreach (var c in corners)
        {
            try { if (c.collider) c.SetTravel(scale, allowSolver && role == WheelSimulationRole.Authoritative); }
            catch (Exception e) { problem ??= e; }
        }
        retryTravel = problem != null;
        if (retryTravel) throw new InvalidOperationException("Could not set suspension travel.", problem);
        lastTravel = scale;
    }

    // VPP can eject a car if a newly enlarged tire starts below ground.
    // Let the springs follow the new dimensions. Never move the rigidbody.
    internal void Advance(float seconds)
    {
        if ((!growing && lastTravel == 1f) || fitting || !initialized || !car || !vehicle || !vehicle.initialized) return;
        if (lastTravel > 1f) SetTravel(lastTravel);
        if (!growing) return;
        var body = vehicle.cachedRigidbody;
        if (!body || body.isKinematic) return;
        float radius = 0f;
        foreach (var c in corners) radius = MathF.Max(radius, c.radius);
        var next = new WheelHeight(lastDiameter, lastLift).Step(requested, radius, seconds);
        growing = next != requested;
        Adjust(next.Diameter, lastWidth, lastSpacing, next.Lift, lastTrack);
    }

    private void Resize(float diameter, float width, bool refitted = false, bool restoring = false,
        bool fittedOnly = false, bool allowSolver = true)
    {
        // An upgrade can swap the active collider before destroying its
        // predecessor. Never write the outgoing radius to the replacement.
        var states = restoring && vehicle ? vehicle.wheelState : null;
        foreach (var c in corners)
        {
            if (role != WheelSimulationRole.Observer && hasPhysics && vehicle && vehicle.initialized && c.collider &&
                (!restoring || states != null && c.index < states.Length && states[c.index]?.wheelCol == c.collider))
                c.SetPhysics(vehicle, diameter, width, refitted, allowSolver && role == WheelSimulationRole.Authoritative,
                    restoring || fittedOnly);
            foreach (var node in c.scales)
                if (role != WheelSimulationRole.Observer || node.Node == c.wheel)
                    node.Set(diameter, width, refitted, restoring);
        }
    }

    private void Adjust(float diameter, float width, float spacing, float lift, float track, bool restoring = false,
        bool allowSolver = true)
    {
        Resize(diameter, width, restoring: restoring, allowSolver: allowSolver);
        lastDiameter = diameter;
        lastWidth = width;
        // Offset the physical wheel mounts, not spring preload or animated
        // hubs. The suspension still settles under load over its fitted travel.
        bool mountsChanged = !Near(lastSpacing, spacing) || !Near(lastLift, lift) || !Near(lastTrack, track);
        if (role != WheelSimulationRole.Observer && mountsChanged)
        {
            foreach (var c in corners)
            {
                if (!c.pivot) continue;
                float dx = c.offsetX * (track - 1f);
                float dz = c.axle.Offset(spacing);
                Vector3 target = c.start + c.right * dx + c.forward * dz + c.down * lift;
                if ((!restoring || Same(c.pivot.localPosition, c.mountedAt)) && !Same(c.pivot.localPosition, target))
                    c.pivot.localPosition = target;
                c.mountedAt = target;
                if (c.steering != null) c.steering.position = c.steerOrigin + new Vector3(dx, -lift, dz);
            }
        }
        if (role != WheelSimulationRole.Observer && hasPhysics && controller && (!Near(lastSpacing, spacing) || !Near(lastTrack, track)))
        {
            if (cachedBase > 0f && !Near(lastSpacing, spacing)) controller.m_wheelbase = cachedBase * spacing;
            if (corners.Exists(c => c.steering != null)) controller.m_steering?.RecalculateRelativeSteerRatios();
        }
        lastSpacing = spacing;
        lastTrack = track;
        lastLift = lift;
        if (growing) return;
        var first = corners[0];
        Status = role != WheelSimulationRole.Observer && hasPhysics && vehicle && vehicle.initialized
            ? $"{vehicle.GetWheelRadius(first.index) * 2f / .0254f:F1}\" diameter  |  {first.ReadWidth() * 100f:F1} cm wide  |  {wheelbase * spacing:F2} m wheelbase"
            : $"Visuals only  |  {wheelbase * spacing:F2} m wheelbase";
        Status += $"  |  +{lift * 100f:F1} cm lift  |  {track * 100f:F0}% track";
        if (role != WheelSimulationRole.Observer && hasPhysics) Status += $"  |  {lastTravel * 100f:F0}% travel";
        if (Status != lastLog && first.wheel)
        {
            lastLog = Status;
            float front = float.MinValue, rear = float.MaxValue;
            float frontLeft = float.MaxValue, frontRight = float.MinValue;
            float rearLeft = float.MaxValue, rearRight = float.MinValue;
            var root = car.transform;
            foreach (var c in corners)
            {
                if (!c.wheel) continue;
                var point = c.collider ? c.collider.transform.position : c.wheel.position;
                var at = root.InverseTransformPoint(point);
                if (role == WheelSimulationRole.Observer) at += ObserverOffset(c);
                front = MathF.Max(front, at.z);
                rear = MathF.Min(rear, at.z);
                if (c.axle.FromMidpoint >= wheelbase * .5f - axleTolerance)
                {
                    frontLeft = MathF.Min(frontLeft, at.x);
                    frontRight = MathF.Max(frontRight, at.x);
                }
                if (c.axle.FromMidpoint <= -wheelbase * .5f + axleTolerance)
                {
                    rearLeft = MathF.Min(rearLeft, at.x);
                    rearRight = MathF.Max(rearRight, at.x);
                }
            }
            var scale = first.wheel.localScale;
            MelonLogger.Msg($"[WheelGeometry] {car.name}: {Status}; "
                + $"measured axle spacing {front - rear:F3} m, front/rear track {frontRight - frontLeft:F3}/{rearRight - rearLeft:F3} m, "
                + $"wheel scale ({scale.x:F3}, {scale.y:F3}, {scale.z:F3})");
        }
    }

    public void Restore() => Reset(vehicle && vehicle.Object && vehicle.Object.IsValid && vehicle.Object.HasStateAuthority);

    private void Reset(bool allowSolver)
    {
        RestoreObserverFrame();
        growing = false;
        if (!initialized) return;
        if (vehicle && activeCars.TryGetValue(vehicle.GetInstanceID(), out var weak) &&
            weak.TryGetTarget(out var active) && active == this) activeCars.Remove(vehicle.GetInstanceID());
        if (role != WheelSimulationRole.Observer) SetTravel(1f, allowSolver);
        if (car) Adjust(1f, 1f, 1f, 0f, 1f, restoring: true, allowSolver: allowSolver);
        initialized = false;
        corners.Clear();
        Status = "Original wheels";
        lastLog = null;
    }
}
