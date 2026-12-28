using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Il2Cpp;
using Il2CppFusion.Addons.Physics;
using MelonLoader;
using MelonLoader.Utils;
using UnityEngine;
using UnityEngine.Rendering;

[assembly: MelonInfo(typeof(WheelTuning.WheelTuningMod), "Wheel Tuning", "1.9.2", "Wheel Tuning contributors")]
[assembly: MelonGame("Funselektor", "over the hill")]

namespace WheelTuning;

public sealed class WheelTuningMod : MelonMod
{
    private readonly WheelPanel panel = new();
    private readonly WheelPreview preview = new();
    private TractionPreference tractionPreference;
    private readonly Dictionary<int, CarSlot> cars = new();
    private readonly HashSet<int> present = new();
    private readonly List<int> removed = new();
    private WheelPresets presets;
    private WheelBilling billing;
    private float retryRecoveryAt;
    private string profileName;
    private long profileCreated;
    private FusionPlayer localPlayer;
    private string localModel;
    private int localId, runnerId;
    private uint litCar;
    private float nextScan, nextApply, nextError, messageUntil;
    private bool networkingReady;
    private bool observerFrame, renderCleanupRunning;
    private readonly List<WheelPoseCar> hostPoses = new();
    private Il2CppSystem.Action<ScriptableRenderContext, Camera> cameraStart;
    private Il2CppSystem.Action<ScriptableRenderContext, Il2CppSystem.Collections.Generic.List<Camera>> contextEnd;
    private Camera posingCamera;
    private bool guestPosesReady;

    private sealed class CarSlot
    {
        internal readonly FusionPlayer Player;
        internal readonly GameObject Root;
        internal WheelGeometry Geometry;
        private WheelSimulationRole appliedWheelRole;
        private WheelPoseRig poseRig;
        private RockLights lights;
        private WheelTraction traction;
        private WheelPower power;
        private int powerOwner;
        private uint powerCar;
        internal CarSlot(FusionPlayer player, GameObject root) { Player = player; Root = root; }
        internal bool Attached => Root && Player && Player.Object && Player.Object.IsValid &&
            Player.vehicleBase && Player.vehicleBase.gameObject == Root;

        internal void SetTraction(int percent)
        {
            traction ??= new WheelTraction();
            traction.Update(Player.vehicleBase, percent);
        }

        internal void SetLights(bool on)
        {
            if (on)
            {
                lights ??= new RockLights();
                lights.Update(Root, Geometry);
            }
            else if (lights != null)
            {
                lights.Clear();
                lights = null;
            }
        }

        internal void StopTraction()
        {
            traction?.Restore();
            traction = null;
        }

        internal void SetPower(float multiplier)
        {
            if (multiplier == 1f)
            {
                StopPower();
                return;
            }
            power ??= new WheelPower();
            powerOwner = Player.Object.InputAuthority.Raw;
            powerCar = Player.Object.Id.Raw;
            power.Update(Player.vehicleBase, (int)MathF.Round(multiplier * 100f));
        }

        internal void StopPower()
        {
            if (power != null && power.Restore()) power = null;
        }

        internal bool TryHostPose(out WheelPoseSample sample)
        {
            sample = default;
            return Attached && WheelNetwork.TryGetWheelPose(Player.Object.InputAuthority.Raw, Player.Object.Id.Raw, out sample);
        }

        internal WheelSimulationRole WheelRole(OverlandNetworkRunner session, bool hostFit)
        {
            var car = Player.vehicleBase;
            var obj = car.Object;
            var body = car.cachedRigidbody;
            var physics = session.RunnerSimulatePhysics3D;
            return WheelSimulation.Classify(session.IsSinglePlayer || (session.NetworkRunner.IsServer && Player.HasStateAuthority),
                Player.HasInputAuthority, obj && obj.IsValid && obj.IsInSimulation,
                car.initialized && !car.paused && body && !body.isKinematic,
                physics ? physics.ClientPhysicsSimulation : ClientPhysicsSimulation.Disabled, hostFit);
        }

        internal void ReadHostPose(List<WheelPoseCar> list)
        {
            if (list.Count >= WheelPoseWire.MaxCars || !Attached || !Player.HasStateAuthority ||
                !WheelNetwork.WheelPoseSeat(Player.Object.InputAuthority.Raw, Player.Object.Id.Raw)) return;
            poseRig ??= new WheelPoseRig(Player.vehicleBase);
            if (poseRig.ReadHost(Player.Object.InputAuthority.Raw, Player.Object.Id.Raw, out var pose)) list.Add(pose);
        }

        internal void DrawGuestPose(double now, WheelPreview preview)
        {
            if (!TryHostPose(out var sample)) return;
            poseRig ??= new WheelPoseRig(Player.vehicleBase);
            poseRig.Draw(sample, now, preview);
        }

        internal void EndCameraPose() => poseRig?.Restore();

        internal void Advance(float seconds, OverlandNetworkRunner session)
        {
            if (Geometry == null && power == null) return;
            if (!Attached)
            {
                StopPower();
                return;
            }
            if (power != null && (!(Player.HasStateAuthority || Player.HasInputAuthority) ||
                Player.Object.InputAuthority.Raw != powerOwner || Player.Object.Id.Raw != powerCar))
                StopPower();
            if (Geometry != null && appliedWheelRole != WheelSimulationRole.Observer && session &&
                session.NetworkRunner && Player.Runner == session.NetworkRunner &&
                WheelRole(session, !Player.HasStateAuthority && TryHostPose(out _)) == appliedWheelRole)
                Geometry.Advance(seconds);
        }

        internal void ApplyGeometry(WheelSettings target, OverlandNetworkRunner session)
        {
            bool verified = TryHostPose(out var host);
            var role = WheelRole(session, verified);
            if (!target.IsValid || (target == WheelSettings.Default && !(verified && role == WheelSimulationRole.Predicted)))
            {
                ClearGeometry();
                return;
            }
            Geometry ??= new WheelGeometry(Root);
            Geometry.VerifiedHostFit = verified ? host.Corners : null;
            if (Geometry.Apply(target, role)) appliedWheelRole = role;
        }

        internal bool RenderObserver() => Geometry != null && appliedWheelRole == WheelSimulationRole.Observer &&
            Attached && Geometry.RenderObserver();

        internal void ClearGeometry()
        {
            if (Geometry == null) return;
            if (Root) Geometry.Restore();
            Geometry = null;
            appliedWheelRole = WheelSimulationRole.Observer;
        }

        internal void Clear()
        {
            EndCameraPose();
            poseRig = null;
            SetLights(false);
            StopPower();
            StopTraction();
            ClearGeometry();
        }
    }

    public override void OnInitializeMelon()
    {
        panel.TryApply = Apply;
        panel.Closed = preview.Cancel;
        panel.ToggleRockLights = ToggleRockLights;
        tractionPreference = new TractionPreference(Path.Combine(MelonEnvironment.UserDataDirectory, "WheelTuning"));
        try { panel.TractionPercent = tractionPreference.Load(); }
        catch (Exception ex) { LoggerInstance.Warning("Could not load tire traction: " + ex.Message); }
        panel.TractionClosed = SaveTraction;
        WheelGeometry.Initialize();
        try { WheelNetwork.Initialize(); networkingReady = true; }
        catch (Exception ex) { LoggerInstance.Warning("Co-op sync unavailable: " + ex); }
        try
        {
            cameraStart = (Action<ScriptableRenderContext, Camera>)((_, cam) => BeginCameraPose(cam));
            contextEnd = (Action<ScriptableRenderContext, Il2CppSystem.Collections.Generic.List<Camera>>)((_, _) => EndCameraPose());
            RenderPipelineManager.add_beginCameraRendering(cameraStart);
            RenderPipelineManager.add_endContextRendering(contextEnd);
        }
        catch (Exception ex) { LoggerInstance.Warning("Guest camera synchronization unavailable: " + ex.Message); }
        LoggerInstance.Msg("Press 3 while driving to switch the rock lights on or off. Press 2 for traction and 1 on the mechanic's blue tarp for free tuning.");
    }

    private void SaveTraction()
    {
        try { tractionPreference.Save(panel.TractionPercent); }
        catch (Exception ex) { LoggerInstance.Warning("Could not save tire traction: " + ex.Message); }
    }

    private void ToggleRockLights()
    {
        if (!CurrentCar(out _)) return;
        uint id = localPlayer.Object.Id.Raw;
        litCar = litCar == id ? 0u : id;
        nextApply = 0;
    }

    public override void OnUpdate()
    {
        try
        {
            RestoreRenderFrame();
            UpdateGame();
        }
        catch (Exception ex) { StopDrivingTuning(); LeaveTarp(); Report(ex); }
    }

    // End-of-frame normally removed the preview already. Also cover a
    // skipped render (window minimized, focus lost or scene unloading).
    public override void OnFixedUpdate()
    {
        try
        {
            RestoreRenderFrame();
            var session = OverlandNetworkRunner.Instance;
            foreach (var slot in cars.Values)
                slot.Advance(Time.fixedDeltaTime, session);
        }
        catch (Exception ex) { Report(ex); }
    }

    public override void OnLateUpdate()
    {
        try
        {
            guestPosesReady = false;
            if (networkingReady && localPlayer)
            {
                if (WheelNetwork.BeginWheelPoseFrame(localPlayer))
                {
                    hostPoses.Clear();
                    foreach (var slot in cars.Values) slot.ReadHostPose(hostPoses);
                    WheelNetwork.SendWheelPoses(hostPoses);
                }
                guestPosesReady = localPlayer.Runner && localPlayer.Runner.IsClient && !localPlayer.Runner.IsServer;
            }
            foreach (var slot in cars.Values) observerFrame |= slot.RenderObserver();
            if (!panel.IsOpen) return;
            if (!panel.TryPreview(out var draft))
            {
                preview.Cancel();
                panel.PreviewVisible = false;
                return;
            }
            var session = OverlandNetworkRunner.Instance;
            if (!MayTune(session) || !CurrentCar(out var car) ||
                !ReadyProfile() || !panel.IsOpen)
            {
                LeaveTarp();
                return;
            }
            bool solo = session.IsSinglePlayer;
            panel.PreviewVisible = preview.Show(car.Root, car.Geometry,
                new PreviewFit(SessionFit(solo, presets.Get(localModel)), SessionFit(solo, draft)));
        }
        catch (Exception ex)
        {
            observerFrame = true;
            RestoreRenderFrame();
            LeaveTarp();
            Report(ex);
        }
        finally
        {
            if (!renderCleanupRunning && (observerFrame || preview.Showing))
                MelonCoroutines.Start(FinishRenderFrames());
        }
    }

    private IEnumerator FinishRenderFrames()
    {
        renderCleanupRunning = true;
        try
        {
            var end = new WaitForEndOfFrame();
            while (cars.Count > 0)
            {
                yield return end;
                RestoreRenderFrame();
            }
        }
        finally { renderCleanupRunning = false; }
    }

    private void RestoreRenderFrame()
    {
        EndCameraPose();
        // The mechanic's preview is drawn over the guest's fitted wheels.
        // Remove those layers in reverse order before the next physics step.
        preview.RestoreFrame();
        if (!observerFrame) return;
        foreach (var slot in cars.Values) slot.Geometry?.RestoreObserverFrame();
        observerFrame = false;
    }

    private void BeginCameraPose(Camera camera)
    {
        if (!guestPosesReady || !camera || camera.cameraType != CameraType.Game || camera.targetTexture ||
            camera != Camera.main) return;
        try
        {
            EndCameraPose();
            posingCamera = camera;
            double now = Environment.TickCount64 / 1000d;
            foreach (var slot in cars.Values)
                slot.DrawGuestPose(now, preview.Showing && slot.Player == localPlayer ? preview : null);
        }
        catch (Exception ex) { EndCameraPose(); Report(ex); }
    }

    private void EndCameraPose()
    {
        if (ReferenceEquals(posingCamera, null)) return;
        foreach (var slot in cars.Values) slot.EndCameraPose();
        posingCamera = null;
    }

    private bool CurrentCar(out CarSlot slot) =>
        cars.TryGetValue(localId, out slot) && slot.Player == localPlayer && slot.Attached && ModelKey(slot.Root) == localModel;

    // Cap only the visible and physical fit in older lobbies. Keep the full
    // selection for storage, capability negotiation and compatible sessions.
    private static WheelSettings SessionFit(bool solo, WheelSettings value)
    {
        if (solo) return value;
        var fit = WheelNetwork.CanExtendFitment ? value : WheelWire.LegacyFitment(value);
        return fit with
        {
            Travel = WheelNetwork.CanAdjustTravel ? fit.Travel : 1f,
            Power = WheelNetwork.CanAdjustPower ? fit.Power : 1f
        };
    }

    private void UpdateGame()
    {
        float now = Time.realtimeSinceStartup;
        if (now >= nextScan || (now >= nextApply && localPlayer && !CurrentCar(out _)))
        {
            nextScan = now + .75f;
            Scan();
        }
        if (!localPlayer || localModel == null)
        {
            litCar = 0;
            panel.RockLightsAvailable = false;
            foreach (var slot in cars.Values) slot.SetLights(false);
            StopDrivingTuning();
            LeaveTarp();
            return;
        }
        var session = OverlandNetworkRunner.Instance;
        bool authorized = MayTune(session);
        bool canLight = session && session.NetworkRunner && session.NetworkRunner.IsRunning &&
            !session.IsMigratingHost && !session.IsQuittingToMenu && (session.IsSinglePlayer || session.ModsAllowed) &&
            localPlayer.Runner == session.NetworkRunner && localPlayer.HasInputAuthority &&
            localPlayer.Object && localPlayer.Object.IsValid && localPlayer.vehicleBase;
        if (!canLight || litCar != localPlayer.Object.Id.Raw) litCar = 0;
        panel.RockLightsAvailable = canLight && MechanicTarp.InDrivingView(localPlayer);
        panel.TractionAvailable = authorized && (session.IsSinglePlayer || WheelNetwork.CanAdjustTraction)
            && panel.RockLightsAvailable;
        if (now >= nextApply || panel.IsOpen || panel.HasVehicle)
        {
            bool eligible = authorized && MechanicTarp.Eligible(localPlayer) &&
                CurrentCar(out _) && ReadyProfile();
            if (eligible)
            {
                if (!panel.HasVehicle) SetPanel(presets.Get(localModel));
                panel.HasVehicle = true;
                panel.TravelSupported = session.IsSinglePlayer || WheelNetwork.CanAdjustTravel;
                panel.PowerSupported = session.IsSinglePlayer || WheelNetwork.CanAdjustPower;
                if (now >= messageUntil)
                    panel.NetworkStatus = localPlayer.vehicleBase.gameObject.name.Replace("Car_", "").Replace("(Clone)", "").Trim() + "  /  " +
                        (session.IsSinglePlayer ? "Mechanic tarp" : WheelNetwork.Status);
            }
            else LeaveTarp();
        }
        panel.Update();
        if (now < nextApply) { UpdateTraction(session, authorized); return; }
        nextApply = now + .15f;
        if (!session || !session.NetworkRunner || !session.NetworkRunner.IsRunning)
        {
            foreach (var slot in cars.Values) slot.SetLights(false);
            StopDrivingTuning();
            return;
        }
        // Only applied setups and the driver's active controls go on the wire.
        var requested = ReadyProfile() ? presets.Get(localModel) : WheelSettings.Default;
        bool solo = session.IsSinglePlayer;
        if (networkingReady) WheelNetwork.Tick(localPlayer, requested, panel.TractionPercent, litCar != 0);
        bool localAllowed = MayTune(session);
        if (authorized && !localAllowed) LeaveTarp();
        UpdateTraction(session, localAllowed);

        foreach (var pair in cars)
        {
            var slot = pair.Value;
            if (!slot.Attached || slot.Player.Runner != session.NetworkRunner)
            {
                slot.SetLights(false);
                slot.StopPower();
                slot.ClearGeometry();
                continue;
            }
            var target = WheelSettings.Default;
            if (pair.Key == localId && localAllowed) target = SessionFit(solo, requested);
            else if (!solo && pair.Key != localId && networkingReady &&
                     WheelNetwork.TryGet(slot.Player, out var shared))
                target = shared;
            try
            {
                bool authority = slot.Player.HasStateAuthority || slot.Player.HasInputAuthority;
                slot.SetPower(localAllowed && authority && target.IsValid ? target.Power : 1f);
                target = target with { Power = 1f };
                slot.ApplyGeometry(target, session);
                slot.SetLights(canLight && (pair.Key == localId ? litCar != 0 :
                    !solo && networkingReady && WheelNetwork.TryGetRockLights(slot.Player)));
            }
            catch (Exception ex) { Report(ex); }
        }
    }

    private void UpdateTraction(OverlandNetworkRunner session, bool authorized)
    {
        if (!authorized) { StopDrivingTuning(); return; }
        bool solo = session.IsSinglePlayer;
        bool adjustable = solo || WheelNetwork.CanAdjustTraction;
        if (!adjustable) panel.TractionAvailable = false;
        foreach (var pair in cars)
        {
            var slot = pair.Value;
            var player = slot.Player;
            if (slot.Attached && player.Runner == session.NetworkRunner)
            {
                if (pair.Key == localId && player == localPlayer && player.HasInputAuthority)
                {
                    slot.SetTraction(adjustable ? panel.TractionPercent : 100);
                    continue;
                }
                if (!solo && session.NetworkRunner.IsServer && player.HasStateAuthority &&
                    WheelNetwork.TryGetTraction(player, out int percent))
                {
                    slot.SetTraction(percent);
                    continue;
                }
            }
            slot.StopTraction();
        }
    }

    private void StopDrivingTuning()
    {
        panel.TractionAvailable = false;
        foreach (var slot in cars.Values)
        {
            slot.StopPower();
            slot.StopTraction();
        }
    }

    private bool MayTune(OverlandNetworkRunner session) => session && session.NetworkRunner &&
        session.NetworkRunner.IsRunning && !session.IsQuittingToMenu && !session.IsMigratingHost &&
        localPlayer && localPlayer.HasInputAuthority && localPlayer.Runner == session.NetworkRunner &&
        (session.IsSinglePlayer || (session.ModsAllowed && networkingReady && WheelNetwork.CanApplyLocal &&
                                    WheelNetwork.MatchesLocalSeat(localPlayer)));

    private bool ReadyProfile()
    {
        var header = OverlandSaver.CurrentProfileSave?.Header;
        string name = header?.Name;
        long created = header?.CreationTime.Ticks ?? 0;
        if (string.IsNullOrWhiteSpace(name) || created <= 0) return false;
        if (presets == null || name != profileName || created != profileCreated)
        {
            LeaveTarp();
            var store = new WheelPresets(Path.Combine(MelonEnvironment.UserDataDirectory, "WheelTuning", "presets.json"), name, created);
            store.Load();
            profileName = name;
            profileCreated = created;
            presets = store;
            billing = new WheelBilling(store);
            retryRecoveryAt = 0;
        }
        // Never change the installed baseline underneath a live draft.
        if (!panel.IsOpen && Time.realtimeSinceStartup >= retryRecoveryAt)
        {
            retryRecoveryAt = float.PositiveInfinity;
            try
            {
                if (!billing.Recover(MechanicShop.ReadLegacyBalance))
                    retryRecoveryAt = Time.realtimeSinceStartup + 1f;
                else if (panel.HasVehicle) SetPanel(presets.Get(localModel));
            }
            catch (Exception ex) { Report(ex); }
        }
        return true;
    }

    private void SetPanel(WheelSettings value)
    {
        panel.Diameter = value.Diameter;
        panel.Width = value.Width;
        panel.Wheelbase = value.Wheelbase;
        panel.Lift = value.Lift;
        panel.Track = value.Track;
        panel.Travel = value.Travel;
        panel.Power = value.Power;
    }

    private bool Apply(WheelSettings proposed)
    {
        RestoreRenderFrame();
        if (!panel.IsOpen || !panel.HasVehicle || !proposed.IsValid ||
            !MayTune(OverlandNetworkRunner.Instance) || !MechanicTarp.Eligible(localPlayer) ||
            !ReadyProfile() || !panel.IsOpen || !CurrentCar(out _)) return false;
        try
        {
            if (!billing.Apply(localModel, proposed)) return false;
        }
        catch (Exception ex)
        {
            panel.NetworkStatus = "Could not save these settings. Check file access and try again.";
            messageUntil = Time.realtimeSinceStartup + 5f;
            Report(ex);
            return false;
        }
        nextApply = 0;
        LoggerInstance.Msg($"Applied wheel tuning for {localModel}.");
        return true;
    }

    private void LeaveTarp()
    {
        panel.Close();
        panel.HasVehicle = false;
    }

    private void Scan()
    {
        var session = OverlandNetworkRunner.Instance;
        var runner = session ? session.NetworkRunner : null;
        int nextRunner = runner && runner.IsRunning ? runner.GetInstanceID() : 0;
        if (nextRunner != runnerId)
        {
            ReleaseCars();
            if (networkingReady) WheelNetwork.Reset();
            runnerId = nextRunner;
        }
        if (runnerId == 0) return;

        FusionPlayer mine = null;
        if (OverlandNetworkRunner.IsLocalPlayerSpawned && session.LocalPlayerNetworkObject)
            mine = session.LocalPlayerNetworkObject.GetComponent<FusionPlayer>();
        present.Clear();
        bool localRootChanged = false;
        foreach (var player in UnityEngine.Object.FindObjectsOfType<FusionPlayer>())
        {
            if (!player || !player.Object || !player.Object.IsValid || player.Runner != runner || !player.vehicleBase) continue;
            var root = player.vehicleBase.gameObject;
            int id = player.GetInstanceID();
            present.Add(id);
            if (cars.TryGetValue(id, out var previous) && previous.Root != root)
            {
                if (id == localId) localRootChanged = true;
                previous.Clear();
                cars.Remove(id);
            }
            if (!cars.ContainsKey(id)) cars.Add(id, new CarSlot(player, root));
            if (!mine && player.HasInputAuthority) mine = player;
        }
        removed.Clear();
        foreach (var pair in cars)
            if (!present.Contains(pair.Key)) removed.Add(pair.Key);
        foreach (int id in removed)
        {
            cars[id].Clear();
            cars.Remove(id);
        }
        int newId = mine ? mine.GetInstanceID() : 0;
        if (newId == 0 || !cars.TryGetValue(newId, out var slot))
        {
            if (localId != 0)
            {
                ReleaseCars();
                if (networkingReady) WheelNetwork.Reset();
            }
            return;
        }
        string model = ModelKey(slot.Root);
        if (!localRootChanged && localId == newId && localModel == model) return;
        if (localId != 0 && networkingReady) WheelNetwork.Reset();
        litCar = 0;
        panel.CloseTraction();
        localPlayer = mine;
        localId = newId;
        localModel = model;
        LeaveTarp();
        nextApply = 0;
        LoggerInstance.Msg($"Driving {slot.Root.name} ({model}); wheel presets loaded.");
    }

    private static string ModelKey(GameObject root)
    {
        var customization = root.GetComponentInChildren<VehicleCustomizationController>();
        if (customization && customization.CurrentCarInfo && customization.CurrentCarInfo.ItemId != 0)
            return customization.CurrentCarInfo.ItemId.ToString(CultureInfo.InvariantCulture);
        return root.name.Replace("(Clone)", "").Trim();
    }

    private void ReleaseCars()
    {
        EndCameraPose();
        guestPosesReady = false;
        litCar = 0;
        panel.RockLightsAvailable = false;
        panel.TractionAvailable = false;
        preview.Cancel();
        foreach (var slot in cars.Values)
            try { slot.Clear(); } catch (Exception ex) { Report(ex); }
        cars.Clear();
        LeaveTarp();
        localPlayer = null;
        localId = 0;
        localModel = null;
        panel.HasVehicle = false;
    }

    public override void OnGUI()
    {
        try { panel.OnGUI(); } catch (Exception ex) { Report(ex); }
    }

    private void Report(Exception ex)
    {
        var now = Time.realtimeSinceStartup;
        if (now < nextError) return;
        nextError = now + 10f;
        LoggerInstance.Warning(ex.ToString());
    }

    public override void OnDeinitializeMelon()
    {
        if (cameraStart != null) RenderPipelineManager.remove_beginCameraRendering(cameraStart);
        if (contextEnd != null) RenderPipelineManager.remove_endContextRendering(contextEnd);
        panel.Close();
        ReleaseCars();
        WheelGeometry.Shutdown();
        if (networkingReady) WheelNetwork.Shutdown();
    }
}
