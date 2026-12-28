using System;
using System.Linq;
using System.Reflection;
using Il2Cpp;
using Il2CppFunCore.Managers;
using Il2CppVehiclePhysics;
using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(GuestWheelReplay.Probe), "Guest Wheel Replay Test", "1.0.0", "Wheel Tuning tests")]
[assembly: MelonGame("Funselektor", "over the hill")]
[assembly: MelonPriority(9000)]

namespace GuestWheelReplay;

// Developer-only. Capture native VPP/Fusion data in memory, then replay the
// same frames with the installed mod in observer and input-prediction modes.
public sealed class Probe : MelonMod
{
    const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const int Count = 120;
    readonly Frame[] frames = new Frame[Count];
    VehicleBase car;
    MeshFilter[] tires;
    WheelTransformUpdater[] updaters;
    Type geometryType, roleType;
    object fit, geometry;
    bool active, allPassed = true;
    int phase, index;
    float next, stockRadius, centerError, sizeError, solverWrite;
    Vector3 initialPosition;

    sealed class Frame
    {
        internal NetworkedVehicleSnapshot Snapshot;
        internal Vector3[] Centers, Sizes;
    }

    public override void OnInitializeMelon()
    {
        active = Environment.GetCommandLineArgs().Contains("--wheel-guest-replay", StringComparer.Ordinal);
        if (active) LoggerInstance.Msg("Waiting for a parked four-wheel vehicle in a solo driving session.");
    }

    public override void OnLateUpdate()
    {
        if (!active) return;
        try
        {
            var session = OverlandNetworkRunner.Instance;
            if (!session || !session.IsSinglePlayer || !session.NetworkRunner || !session.NetworkRunner.IsRunning)
            {
                if (phase != 0) Finish("FAIL: session ended during replay");
                return;
            }
            var states = GameStateManager.Instance?.gameStateMachine;
            if (states?.stateStack == null || states.stateStack.Count == 0 ||
                states.PeekState()?.GetIl2CppType().Name != "StateGame") return;
            var player = session.LocalPlayerNetworkObject?.GetComponent<FusionPlayer>();
            var live = player ? player.vehicleBase : null;
            if (!live || !live.initialized || live.wheelState?.Length != 4) return;
            if (car && car != live) { Finish("FAIL: vehicle changed during replay"); return; }

            if (phase == 0)
            {
                if (live.cachedRigidbody.linearVelocity.magnitude > .025f) { next = 0; return; }
                if (next == 0) next = Time.realtimeSinceStartup + 3f;
                if (Time.realtimeSinceStartup < next) return;
                StartCapture(live);
                return;
            }
            if (Time.realtimeSinceStartup < next) return;
            if (phase == 1) Capture();
            else Replay(phase == 3);
        }
        catch (Exception ex) { Finish("FAIL: " + ex.GetBaseException().Message); }
    }

    void StartCapture(VehicleBase live)
    {
        var mod = MelonBase.RegisteredMelons.Single(m => m.GetType().FullName == "WheelTuning.WheelTuningMod");
        var modType = mod.GetType();
        var slots = (System.Collections.IDictionary)modType.GetField("cars", Members).GetValue(mod);
        foreach (var slot in slots.Values)
            if (slot.GetType().GetField("Geometry", Members)?.GetValue(slot) != null)
                throw new InvalidOperationException("Use the stock Wheel Tuning preset for this test vehicle.");

        car = live;
        initialPosition = car.transform.position;
        stockRadius = car.GetWheelRadius(0);
        geometryType = modType.Assembly.GetType("WheelTuning.WheelGeometry", true);
        roleType = geometryType.GetMethod("Apply", Members).GetParameters()[1].ParameterType;
        var settings = modType.Assembly.GetType("WheelTuning.WheelSettings", true);
        fit = Activator.CreateInstance(settings, Members, null,
            new object[] { 1.36f, 1.30f, 1.15f, .16f, 1.50f, 1f, 1f }, null);
        tires = Enumerable.Range(0, 4).Select(i =>
        {
            car.wheelState[i].wheelCol.GetVisualTransforms(out var rotating, out _, out _);
            return rotating.GetComponentsInChildren<MeshFilter>(true)
                .Where(f => f && f.sharedMesh && f.gameObject.activeInHierarchy &&
                    (f.name.Contains("tyre", StringComparison.OrdinalIgnoreCase) ||
                     f.name.Contains("tire", StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(f => f.sharedMesh.vertexCount).First();
        }).ToArray();
        updaters = car.GetComponentsInChildren<WheelTransformUpdater>();
        geometry = NewGeometry();
        Apply("Authoritative");
        next = Time.realtimeSinceStartup + 5f;
        phase = 1;
        LoggerInstance.Msg("Capturing the parked host fit at 136% diameter and 150% track.");
    }

    public override void OnFixedUpdate()
    {
        if (!active || geometry == null || phase != 1) return;
        try { Call("Advance", Time.fixedDeltaTime); }
        catch (Exception ex) { Finish("FAIL: " + ex.GetBaseException().Message); }
    }

    object NewGeometry() => Activator.CreateInstance(geometryType, Members, null, new object[] { car.gameObject }, null);
    object Call(string name, params object[] args) => geometryType.GetMethod(name, Members).Invoke(geometry, args);
    void Apply(string role)
    {
        // v1.9.0 selected its growth ramp using a bool. A fitted donor with
        // the old API is captured after the real host ramp finishes.
        object mode = roleType == typeof(bool) ? role != "Observer" : Enum.Parse(roleType, role);
        if (!(bool)Call("Apply", fit, mode)) throw new InvalidOperationException("Wheel fit unavailable.");
    }

    Vector3 Center(MeshFilter f) => car.transform.InverseTransformPoint(f.transform.TransformPoint(f.sharedMesh.bounds.center));
    static Vector3 Size(MeshFilter f)
    {
        var v = Vector3.Scale(f.sharedMesh.bounds.size, f.transform.lossyScale);
        return new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
    }

    void Capture()
    {
        if (Mathf.Abs(car.GetWheelRadius(0) - stockRadius * 1.36f) > .002f)
            throw new InvalidOperationException("The donor did not reach the requested radius.");
        if ((car.transform.position - initialPosition).magnitude > 1f)
            throw new InvalidOperationException("Park on level ground and release the driving controls.");
        car.SaveSnapshot();
        frames[index++] = new Frame { Snapshot = car.vehicleSnapshot, Centers = tires.Select(Center).ToArray(), Sizes = tires.Select(Size).ToArray() };
        if (index == Count) BeginRole(2);
    }

    void BeginRole(int nextPhase)
    {
        Call("Restore");
        geometry = NewGeometry();
        next = Time.realtimeSinceStartup + 3f;
        index = 0;
        centerError = sizeError = solverWrite = 0f;
        phase = nextPhase;
    }

    void Replay(bool predicted)
    {
        var frame = frames[index];
        var original = car.vehicleSnapshot;
        try
        {
            car.vehicleSnapshot = frame.Snapshot;
            car.RestoreSnapshot();
            car.Update();
            foreach (var updater in updaters) if (updater && updater.enabled) updater.Update();
            float current = car.wheels[0].ext.radius, previous = car.wheels[0].m_ext0.radius;
            if (index % 9 == 0) Apply(predicted ? "Predicted" : "Observer");
            if (predicted) Call("Advance", 1f / 60f);
            else geometryType.GetMethod("RenderObserver", Members)?.Invoke(geometry, null);
            solverWrite = Mathf.Max(solverWrite, Mathf.Abs(current - car.wheels[0].ext.radius),
                Mathf.Abs(previous - car.wheels[0].m_ext0.radius));
            if (index >= 20)
                for (int i = 0; i < tires.Length; i++)
                {
                    centerError = Mathf.Max(centerError, Vector3.Distance(Center(tires[i]), frame.Centers[i]));
                    sizeError = Mathf.Max(sizeError, Vector3.Distance(Size(tires[i]), frame.Sizes[i]));
                }
        }
        finally
        {
            if (!predicted) geometryType.GetMethod("RestoreObserverFrame", Members)?.Invoke(geometry, null);
            car.vehicleSnapshot = original;
        }
        if (++index < Count) return;
        bool pass = centerError < .01f && sizeError < .003f && solverWrite < .00001f;
        allPassed &= pass;
        string role = predicted ? "Predicted" : "Observer";
        LoggerInstance.Msg($"{role} {(pass ? "PASS" : "FAIL")}: max tire-center error {1000*centerError:F2} mm, " +
            $"size error {1000*sizeError:F2} mm, guest-written solver radius {1000*solverWrite:F3} mm.");
        if (predicted) Finish(allPassed ? "PASS: both guest roles matched." : "FAIL: one or more guest roles failed.");
        else BeginRole(3);
    }

    void Finish(string message)
    {
        active = false;
        try { if (geometry != null && car) Call("Restore"); }
        finally { geometry = null; LoggerInstance.Msg(message); }
    }

    public override void OnDeinitializeMelon()
    {
        if (active && geometry != null) Finish("Replay stopped.");
    }
}
