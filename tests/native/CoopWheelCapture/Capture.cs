using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Il2Cpp;
using Il2CppFunCore.Managers;
using Il2CppVehiclePhysics;
using MelonLoader;
using MelonLoader.Utils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using U = UnityEngine.Object;

[assembly: MelonInfo(typeof(CoopWheelCapture.Reader), "Co-op Wheel Capture", "1.0.0", "Wheel Tuning diagnostics")]
[assembly: MelonGame("Funselektor", "over the hill")]
[assembly: MelonPriority(10000)]

namespace CoopWheelCapture;

public sealed class Reader : MelonMod
{
    const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    const int FrameLimit = 720;
    static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    static object Field(object value, string name) => value?.GetType().GetField(name, Flags)?.GetValue(value);
    readonly record struct Mesh(Renderer Renderer, Vector3 Center, Vector3 Extents);
    readonly record struct Wheel(Transform Hub, Mesh[] Meshes, int StateIndex, VPFunselektor3DRaycastWheelCollider Ray, VPStandardWheelCollider Standard, WheelTransformUpdater Updater);
    readonly record struct Car(string Label, FusionPlayer Player, VehicleBase Body, Wheel[] Wheels);
    readonly record struct Fit(string Role, float Diameter, float Width, float Track, float Base, float Lift, float Travel, bool Lights);
    readonly record struct State(string Car, bool Input, bool Authority, bool Simulated, bool Kinematic, float Speed,
        int Snapshot, Fit Fit, float BodyScreenY);
    readonly record struct Row(int Frame, int Tick, string Phase, float Time, State Car, int Wheel, int Mesh,
        bool Visible, float HubY, Vector3 Center, float ScreenX, float ScreenY, float Depth, float Radius,
        float PhysicsAnchorY, float VisualAnchorY, float HostContact, float HostActual, float FrameContact, bool Updater,
        float SnapshotRadius, float CurrentRadius, float PreviousRadius, float RayRadius, float ModelRadius,
        int ActiveMeshes, int VisibleMeshes, float ActiveMeshSpanY, float BodyWorldY, float WheelWorldY, float GroundWorldY, float EstimatedBottomY);

    Il2CppSystem.Action<ScriptableRenderContext, Camera> beginCamera, endCamera;
    object tuning;
    IDictionary slots;
    Car[] cars;
    List<Row> rows;
    float start, nextScan, stillSince;
    int firstFrame, sessionId, captures;
    string tag, channel, folder;
    bool autoDone, request, enabled, film, host;
    string filmFolder;
    int filmCount;
    float nextShot;
    Task writing;
    readonly Dictionary<string, int> lastFrame = new();

    public override void OnInitializeMelon()
    {
        var args = Environment.GetCommandLineArgs();
        bool guest = args.Contains("--wheel-coop-capture-guest");
        host = args.Contains("--wheel-coop-capture-host");
        if (guest == host) return;
        film = args.Contains("--wheel-coop-capture-frames");
        folder = Path.Combine(MelonEnvironment.UserDataDirectory, "Wheel Tuning Co-op Captures");
        try
        {
            beginCamera = (Action<ScriptableRenderContext, Camera>)((_, camera) => OnCamera(camera, "camera_begin"));
            endCamera = (Action<ScriptableRenderContext, Camera>)((_, camera) => OnCamera(camera, "camera_end"));
            RenderPipelineManager.add_beginCameraRendering(beginCamera);
            RenderPipelineManager.add_endCameraRendering(endCamera);
            enabled = true;
            LoggerInstance.Msg("Recording enabled for this role. Park together or press F9 while in the driving view.");
        }
        catch (Exception e) { LoggerInstance.Error("Could not subscribe to camera events: " + e.GetBaseException().Message); }
    }

    bool Eligible(OverlandNetworkRunner s) => s && s.NetworkRunner && s.NetworkRunner.IsRunning &&
        !s.IsMigratingHost && !s.IsQuittingToMenu && !s.IsSinglePlayer && s.NetworkRunner.IsServer == host;

    bool Driving()
    {
        var states = GameStateManager.Instance?.gameStateMachine;
        return states?.stateStack != null && states.stateStack.Count > 0 && states.PeekState()?.GetIl2CppType().Name == "StateGame";
    }

    public override void OnUpdate()
    {
        if (!enabled) return;
        try
        {
            var s = OverlandNetworkRunner.Instance;
            if (!Eligible(s))
            {
                if (rows != null) Finish("session ended");
                sessionId = 0;
                return;
            }
            int id = s.NetworkRunner.GetInstanceID();
            if (sessionId != id)
            {
                if (rows != null) Finish("session changed");
                sessionId = id; autoDone = request = false; stillSince = nextScan = 0;
            }
            if (rows != null)
            {
                if (Time.realtimeSinceStartup - start >= 8 || Time.frameCount - firstFrame >= FrameLimit)
                    Finish("complete");
                else Sample("update", Camera.main);
                return;
            }
            if (writing != null && !writing.IsCompleted) return;
            if (Keyboard.current?.f9Key.wasPressedThisFrame == true) request = true;
            if ((autoDone && !request) || (!request && Time.realtimeSinceStartup < nextScan)) return;
            nextScan = Time.realtimeSinceStartup + .8f;
            if (!Driving()) { stillSince = 0; request = false; return; }
            var players = U.FindObjectsOfType<FusionPlayer>().Where(p => p && p.Runner == s.NetworkRunner &&
                p.Object && p.Object.IsValid && p.vehicleBase).OrderByDescending(p => p.HasInputAuthority).ToArray();
            if (!players.Any(p => p.HasInputAuthority) || !players.Any(p => !p.HasInputAuthority))
            { stillSince = 0; request = false; return; }
            if (!request)
            {
                if (players.Any(p => p.vehicleBase.cachedRigidbody && p.vehicleBase.cachedRigidbody.linearVelocity.magnitude > .15f))
                { stillSince = 0; return; }
                if (stillSince == 0) stillSince = Time.realtimeSinceStartup;
                if (Time.realtimeSinceStartup - stillSince < 2) return;
            }
            var found = new List<Car>();
            int remote = 0;
            foreach (var p in players.Take(4))
            {
                var wheels = FindWheels(p.vehicleBase);
                if (wheels.Length == 0) { request = false; return; }
                found.Add(new Car(p.HasInputAuthority ? "local" : "remote" + (++remote), p, p.vehicleBase, wheels));
            }
            cars = found.ToArray();
            tuning = MelonBase.RegisteredMelons.FirstOrDefault(m => m.GetType().FullName == "WheelTuning.WheelTuningMod");
            slots = Field(tuning, "cars") as IDictionary;
            tag = request ? "manual" : "parked"; autoDone = true; request = false;
            channel = host ? "multiplayer-host-reference" : "joined-multiplayer-guest";
            rows = new List<Row>(FrameLimit * 4 * cars.Sum(c => c.Wheels.Length));
            lastFrame.Clear(); firstFrame = Time.frameCount; start = Time.realtimeSinceStartup;
            captures++; LoggerInstance.Msg("Recording an eight-second " + channel + " capture.");
            if (film)
            {
                filmFolder = Path.Combine(folder, "Camera-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", Invariant) + "-" + captures);
                Directory.CreateDirectory(filmFolder); filmCount = 0; nextShot = start + 1;
            }
            Sample("update", Camera.main);
        }
        catch (Exception e) { Fault(e); }
    }

    static Wheel[] FindWheels(VehicleBase vehicle)
    {
        var nodes = new List<(Transform Hub, int Index)>();
        var states = vehicle.wheelState;
        var updaters = vehicle.GetComponentsInChildren<WheelTransformUpdater>(true).Where(u => u).ToArray();
        if (vehicle.initialized && states != null)
            for (int i = 0; i < states.Length; i++)
            {
                var collider = states[i]?.wheelCol;
                if (!collider) continue;
                collider.GetVisualTransforms(out var hub, out _, out _);
                if (hub) nodes.Add((hub, i));
            }
        foreach (var u in updaters)
        {
            var node = u.wheelTransform ? u.wheelTransform : u.GetTargetWheel();
            if (node && !nodes.Any(n => n.Hub == node)) nodes.Add((node, -1));
        }
        return nodes.Take(8).Select(n =>
        {
            var meshes = n.Hub.GetComponentsInChildren<MeshFilter>(true).Where(f => f && f.sharedMesh &&
                (HasTire(f.name) || HasTire(f.sharedMesh.name))).OrderByDescending(f => f.sharedMesh.vertexCount)
                .Select(f => new Mesh(f.GetComponent<Renderer>(), f.sharedMesh.bounds.center, f.sharedMesh.bounds.extents)).Where(m => m.Renderer).ToArray();
            var wc = n.Index >= 0 ? states[n.Index]?.wheelCol : null;
            var upd = updaters.FirstOrDefault(u => (u.wheelTransform ? u.wheelTransform : u.GetTargetWheel()) == n.Hub);
            return new Wheel(n.Hub, meshes, n.Index, wc?.TryCast<VPFunselektor3DRaycastWheelCollider>(), wc?.TryCast<VPStandardWheelCollider>(), upd);
        }).ToArray();
    }
    static bool HasTire(string s) => s.Contains("tyre", StringComparison.OrdinalIgnoreCase) || s.Contains("tire", StringComparison.OrdinalIgnoreCase);

    public override void OnLateUpdate()
    {
        if (rows == null) return;
        try { Sample("late", Camera.main); } catch (Exception e) { Fault(e); }
    }
    void OnCamera(Camera cam, string phase)
    {
        if (rows == null || !cam || cam.cameraType != CameraType.Game || cam.targetTexture) return;
        try
        {
            if (cam != Camera.main) return;
            Sample(phase, cam);
            if (film && phase == "camera_end" && filmCount < 24 && Time.realtimeSinceStartup >= nextShot)
            {
                int frame = Time.frameCount - firstFrame;
                ScreenCapture.CaptureScreenshot(Path.Combine(filmFolder, $"frame-{frame:D4}.png"));
                nextShot = Time.realtimeSinceStartup + .045f; filmCount++;
            }
        }
        catch (Exception e) { Fault(e); }
    }
    static float GroundHeight(Vector3 center)
    {
        float ground = float.NegativeInfinity;
        foreach (var hit in Physics.RaycastAll(center + Vector3.up * .85f, Vector3.down, 6f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (!hit.collider || hit.rigidbody || hit.normal.y < .35f || hit.point.y > center.y + .25f) continue;
            if (!hit.collider.GetComponentInParent<VehicleBase>()) ground = Mathf.Max(ground, hit.point.y);
        }
        return float.IsNegativeInfinity(ground) ? float.NaN : ground;
    }
    static float EstimatedBottom(Mesh mesh, Vector3 center)
    {
        var mat = mesh.Renderer.localToWorldMatrix;
        var x = mat.MultiplyVector(Vector3.right * mesh.Extents.x);
        var y = mat.MultiplyVector(Vector3.up * mesh.Extents.y);
        var z = mat.MultiplyVector(Vector3.forward * mesh.Extents.z);
        float dx = x.y, dy = y.y, dz = z.y;
        if (x.sqrMagnitude <= y.sqrMagnitude && x.sqrMagnitude <= z.sqrMagnitude)
            return center.y - Mathf.Abs(dx) - Mathf.Sqrt(dy*dy + dz*dz);
        if (y.sqrMagnitude <= z.sqrMagnitude)
            return center.y - Mathf.Abs(dy) - Mathf.Sqrt(dx*dx + dz*dz);
        return center.y - Mathf.Abs(dz) - Mathf.Sqrt(dx*dx + dy*dy);
    }
    Fit Applied(Car car)
    {
        var slot = slots?[car.Player.GetInstanceID()];
        var geom = Field(slot, "Geometry");
        float Get(string name, float fitted) => geom == null ? fitted : Field(geom, name) is float x ? x : float.NaN;
        string role = slot == null ? "unavailable" : geom == null ? "stock" : Field(slot, "appliedWheelRole")?.ToString() ?? "unknown";
        return new Fit(role, Get("lastDiameter", 1), Get("lastWidth", 1), Get("lastTrack", 1), Get("lastSpacing", 1),
            Get("lastLift", 0), Get("lastTravel", 1), Field(slot, "lights") != null);
    }
    void Sample(string phase, Camera cam)
    {
        var s = OverlandNetworkRunner.Instance;
        if (!Eligible(s) || s.NetworkRunner.GetInstanceID() != sessionId) return;
        int frame = Time.frameCount - firstFrame;
        if (lastFrame.TryGetValue(phase, out int prior) && prior == frame) return;
        lastFrame[phase] = frame;
        int tick = s.NetworkRunner.Tick;
        float elapsed = Time.realtimeSinceStartup - start;
        foreach (var car in cars)
        {
            var p = car.Player; var b = car.Body;
            if (!p || !b || p.vehicleBase != b || !p.Object || !p.Object.IsValid) continue;
            var rb = b.cachedRigidbody;
            var state = new State(car.Label, p.HasInputAuthority, p.HasStateAuthority, b.Object && b.Object.IsValid && b.Object.IsInSimulation,
                rb && rb.isKinematic, rb ? rb.linearVelocity.magnitude : float.NaN, b.Object && b.Object.IsValid ? b.vehicleSnapshot.TickId : -1,
                Applied(car), cam ? cam.WorldToViewportPoint(b.transform.position).y : float.NaN);
            Matrix4x4 local = b.transform.worldToLocalMatrix;
            for (int i = 0; i < car.Wheels.Length; i++)
            {
                var w = car.Wheels[i];
                if (!w.Hub) continue;
                var hub = w.Hub.position;
                var world = hub;
                int selected = -1, activeMeshes = 0, visibleMeshes = 0; bool visible = false;
                float low = float.PositiveInfinity, high = float.NegativeInfinity;
                for (int m = 0; m < w.Meshes.Length; m++)
                {
                    var renderer = w.Meshes[m].Renderer;
                    if (!renderer || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                    bool seen = renderer.isVisible;
                    var pos = renderer.localToWorldMatrix.MultiplyPoint3x4(w.Meshes[m].Center);
                    float y = local.MultiplyPoint3x4(pos).y;
                    low = Mathf.Min(low, y); high = Mathf.Max(high, y);
                    activeMeshes++; if (seen) visibleMeshes++;
                    if (selected >= 0 && (visible || !seen)) continue;
                    selected = m; visible = seen; world = pos;
                }
                var screen = cam ? cam.WorldToViewportPoint(world) : new Vector3(float.NaN, float.NaN, float.NaN);
                float radius = b.initialized && w.StateIndex >= 0 && w.StateIndex < b.wheelCount ? b.GetWheelRadius(w.StateIndex) : float.NaN;
                float physicsY = float.NaN, visualY = float.NaN;
                float hostContact = float.NaN, hostActual = float.NaN, frameContact = float.NaN;
                float snapshotRadius = float.NaN, currentRadius = float.NaN, previousRadius = float.NaN;
                float rayRadius = float.NaN, modelRadius = float.NaN;
                if (b.Object && b.Object.IsValid && w.StateIndex >= 0)
                {
                    var snap = b.vehicleSnapshot;
                    var contacts = snap.stdWheelStates;
                    var frames = snap.SuspensionFrames;
                    if (w.StateIndex < contacts.Length)
                    {
                        var cw = contacts.Get(w.StateIndex);
                        hostContact = cw.contactDepth; hostActual = cw.actualContactDepth;
                    }
                    if (w.StateIndex < frames.Length) frameContact = frames.Get(w.StateIndex).contactDistance;
                    if (w.StateIndex < snap.wheels.Length) snapshotRadius = snap.wheels.Get(w.StateIndex).m_ext0.radius;
                    var solver = b.wheels;
                    if (solver != null && w.StateIndex < solver.Length && solver[w.StateIndex] != null)
                    { currentRadius = solver[w.StateIndex].ext.radius; previousRadius = solver[w.StateIndex].m_ext0.radius; }
                }
                if (w.Ray && w.Ray.m_wheelCollider != null)
                {
                    physicsY = local.MultiplyPoint3x4(w.Ray.m_wheelCollider.m_frame.wheelAnchor).y;
                    visualY = local.MultiplyPoint3x4(w.Ray.m_wheelCollider.m_visualFrame.wheelAnchor).y;
                    rayRadius = w.Ray.radius; modelRadius = w.Ray.m_wheelCollider.radius;
                }
                else if (w.Standard && w.Standard.m_wheelCollider != null)
                {
                    physicsY = local.MultiplyPoint3x4(w.Standard.m_wheelCollider.m_frame.wheelAnchor).y;
                    visualY = local.MultiplyPoint3x4(w.Standard.m_wheelCollider.m_visualFrame.wheelAnchor).y;
                    rayRadius = w.Standard.radius; modelRadius = w.Standard.m_wheelCollider.radius;
                }
                float groundY = phase == "camera_end" ? GroundHeight(world) : float.NaN;
                float bottomY = selected >= 0 ? EstimatedBottom(w.Meshes[selected], world) : float.NaN;
                rows.Add(new Row(frame, tick, phase, elapsed, state, i, selected, visible, local.MultiplyPoint3x4(hub).y,
                    local.MultiplyPoint3x4(world), screen.x, screen.y, screen.z, radius, physicsY, visualY,
                    hostContact, hostActual, frameContact, w.Updater && w.Updater.enabled, snapshotRadius, currentRadius, previousRadius, rayRadius, modelRadius,
                    activeMeshes, visibleMeshes, activeMeshes > 0 ? high - low : float.NaN, b.transform.position.y, world.y, groundY, bottomY));
            }
        }
    }
    void Fault(Exception ex)
    {
        if (rows != null) Finish("interrupted: " + ex.GetBaseException().GetType().Name);
        LoggerInstance.Warning("Capture unavailable: " + ex.GetBaseException().GetType().Name);
        enabled = false;
    }
    void Finish(string outcome)
    {
        var data = rows; rows = null;
        if (data == null) return;
        string wt = tuning?.GetType().Assembly.GetName().Version?.ToString() ?? "missing";
        string tire = MelonBase.RegisteredMelons.FirstOrDefault(m => m.GetType().Assembly.GetName().Name == "TireShop")?.Info.Version ?? "missing";
        string title = "WheelCapture-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", Invariant) + "-" + captures;
        string summary = $"Mode {channel}\nTrigger {tag}\nOutcome {outcome}\nImages requested {film}\nGame {Application.version}\nWheel Tuning {wt}\nTire Shop {tire}\n";
        writing = Task.Run(() => Save(data, title, summary));
    }
    void Save(List<Row> data, string title, string info)
    {
        try
        {
            Directory.CreateDirectory(folder);
            string output = Path.Combine(folder, title + ".zip");
            using var archive = ZipFile.Open(output, ZipArchiveMode.Create);
            using (var writer = new StreamWriter(archive.CreateEntry("summary.txt").Open()))
            {
                writer.Write(info);
                foreach (var phase in data.GroupBy(r => r.Phase)) writer.WriteLine(phase.Key + " frames " + phase.Select(r => r.Frame).Distinct().Count());
                writer.WriteLine("Mesh -1 means wheel hub fallback. Camera phases require the main game camera. Positions are chassis-relative metres. Viewport Y is normalized; negative depth means behind camera.");
            }
            using var csv = new StreamWriter(archive.CreateEntry("wheels.csv", System.IO.Compression.CompressionLevel.Fastest).Open());
            csv.WriteLine("frame,tick,phase,t_sec,car,input,state,in_sim,kinematic,speed_mps,snapshot_tick,mod_role,diameter,width,track,wheelbase,lift_m,travel,lights,wheel,mesh,visible,hub_y,mesh_x,mesh_y,mesh_z,tire_viewport_x,tire_viewport_y,tire_depth_m,chassis_viewport_y,radius_m,physics_anchor_y,visual_anchor_y,snapshot_contact_depth,snapshot_actual_contact_depth,snapshot_frame_contact_distance,updater_enabled,snapshot_ext0_radius,solver_current_radius,solver_previous_radius,collider_authored_radius,collider_model_radius,active_tire_meshes,visible_tire_meshes,active_mesh_y_span,body_world_y,wheel_world_y,static_ground_y,estimated_tire_bottom_y");
            foreach (var r in data)
            {
                var s = r.Car; var f = s.Fit;
                csv.WriteLine(FormattableString.Invariant($"{r.Frame},{r.Tick},{r.Phase},{r.Time:F5},{s.Car},{s.Input},{s.Authority},{s.Simulated},{s.Kinematic},{s.Speed:F4},{s.Snapshot},{f.Role},{f.Diameter:F3},{f.Width:F3},{f.Track:F3},{f.Base:F3},{f.Lift:F3},{f.Travel:F3},{f.Lights},{r.Wheel},{r.Mesh},{r.Visible},{r.HubY:F5},{r.Center.x:F5},{r.Center.y:F5},{r.Center.z:F5},{r.ScreenX:F6},{r.ScreenY:F6},{r.Depth:F4},{s.BodyScreenY:F6},{r.Radius:F5},{r.PhysicsAnchorY:F5},{r.VisualAnchorY:F5},{r.HostContact:F5},{r.HostActual:F5},{r.FrameContact:F5},{r.Updater},{r.SnapshotRadius:F5},{r.CurrentRadius:F5},{r.PreviousRadius:F5},{r.RayRadius:F5},{r.ModelRadius:F5},{r.ActiveMeshes},{r.VisibleMeshes},{r.ActiveMeshSpanY:F5},{r.BodyWorldY:F5},{r.WheelWorldY:F5},{r.GroundWorldY:F5},{r.EstimatedBottomY:F5}"));
            }
        }
        catch (Exception e) { LoggerInstance.Warning("Could not save capture: " + e.GetType().Name); }
    }
    public override void OnDeinitializeMelon()
    {
        if (enabled || rows != null) Finish("game closed");
        if (beginCamera != null) RenderPipelineManager.remove_beginCameraRendering(beginCamera);
        if (endCamera != null) RenderPipelineManager.remove_endCameraRendering(endCamera);
        writing?.Wait(TimeSpan.FromSeconds(5));
    }
}
