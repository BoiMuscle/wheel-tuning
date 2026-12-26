using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Il2Cpp;
using MelonLoader;
using MelonLoader.Utils;
using UnityEngine;

[assembly: MelonInfo(typeof(WheelTuning.WheelTuningMod), "Wheel Tuning", "1.4.0", "Wheel Tuning contributors")]
[assembly: MelonGame("Funselektor", "over the hill")]

namespace WheelTuning;

public sealed class WheelTuningMod : MelonMod
{
    private readonly WheelPanel panel = new();
    private readonly WheelPreview preview = new();
    private readonly WheelTraction traction = new();
    private readonly Dictionary<int, CarSlot> cars = new();
    private readonly HashSet<int> present = new();
    private readonly List<int> removed = new();
    private WheelPresets presets;
    private WheelBilling billing;
    private string profileName;
    private long profileCreated;
    private FusionPlayer localPlayer;
    private string localModel;
    private int localId, runnerId;
    private float nextScan, nextApply, nextError, messageUntil;
    private bool networkingReady;

    private sealed class CarSlot
    {
        internal readonly FusionPlayer Player;
        internal readonly GameObject Root;
        internal WheelGeometry Geometry;
        internal CarSlot(FusionPlayer player, GameObject root) { Player = player; Root = root; }

        internal void Clear()
        {
            if (Geometry == null) return;
            if (Root) Geometry.Restore();
            Geometry = null;
        }
    }

    public override void OnInitializeMelon()
    {
        panel.Price = WheelBilling.Price;
        panel.TryPurchase = Purchase;
        panel.Closed = preview.Cancel;
        WheelGeometry.Initialize();
        try { WheelNetwork.Initialize(); networkingReady = true; }
        catch (Exception ex) { LoggerInstance.Warning("Co-op sync unavailable: " + ex); }
        LoggerInstance.Msg("Wheel Tuning ready. Park on the mechanic's blue tarp outside and press 1. Each installation costs 50 Pebbles.");
    }

    public override void OnUpdate()
    {
        try
        {
            preview.RestoreFrame();
            UpdateGame();
        }
        catch (Exception ex) { traction.Restore(); LeaveTarp(); Report(ex); }
    }

    // End-of-frame normally removed the preview already. Also cover a
    // skipped render (window minimized, focus lost or scene unloading).
    public override void OnFixedUpdate() => preview.RestoreFrame();

    public override void OnLateUpdate()
    {
        if (!panel.IsOpen) return;
        try
        {
            if (!panel.TryPreview(out var draft))
            {
                preview.Cancel();
                panel.PreviewVisible = false;
                return;
            }
            if (!MayTune(OverlandNetworkRunner.Instance) || !CurrentCar(out var car) ||
                !ReadyProfile() || !panel.IsOpen)
            {
                LeaveTarp();
                return;
            }
            panel.PreviewVisible = preview.Show(car.Root, car.Geometry,
                new PreviewFit(presets.Get(localModel), draft));
        }
        catch (Exception ex) { LeaveTarp(); Report(ex); }
    }

    private bool CurrentCar(out CarSlot slot) =>
        cars.TryGetValue(localId, out slot) && slot.Root && slot.Player && slot.Player == localPlayer &&
        localPlayer.vehicleBase && localPlayer.vehicleBase.gameObject == slot.Root && ModelKey(slot.Root) == localModel;

    private void UpdateGame()
    {
        float now = Time.realtimeSinceStartup;
        if (now >= nextScan)
        {
            nextScan = now + .75f;
            Scan();
        }
        if (!localPlayer || localModel == null)
        {
            traction.Restore();
            LeaveTarp();
            return;
        }
        var session = OverlandNetworkRunner.Instance;
        bool authorized = MayTune(session);
        traction.Update(authorized ? localPlayer.vehicleBase : null);
        if (now >= nextApply || panel.IsOpen || panel.HasVehicle)
        {
            bool eligible = authorized && MechanicTarp.Eligible(localPlayer) &&
                CurrentCar(out _) && ReadyProfile();
            if (eligible && MechanicShop.TryWallet(out var wallet))
            {
                if (!panel.HasVehicle) SetPanel(presets.Get(localModel));
                panel.HasVehicle = true;
                panel.Pebbles = wallet.Balance;
                if (now >= messageUntil)
                    panel.NetworkStatus = localPlayer.vehicleBase.gameObject.name.Replace("Car_", "").Replace("(Clone)", "").Trim() + "  /  " +
                        (session.IsSinglePlayer ? "Mechanic tarp" : WheelNetwork.Status);
            }
            else LeaveTarp();
        }
        panel.Update();
        if (now < nextApply) return;
        nextApply = now + .15f;
        if (!session || !session.NetworkRunner || !session.NetworkRunner.IsRunning) return;
        // The wire, solver and remote proxies are sourced exclusively from
        // paid presets. The draft only reaches the local render pass above.
        var requested = ReadyProfile() ? presets.Get(localModel) : WheelSettings.Default;
        bool solo = session.IsSinglePlayer;
        if (networkingReady) WheelNetwork.Tick(localPlayer, requested.Diameter, requested.Width, requested.Wheelbase, requested.Lift, requested.Track);
        bool localAllowed = MayTune(session);
        if (localAllowed != authorized)
        {
            traction.Update(localAllowed ? localPlayer.vehicleBase : null);
            if (!localAllowed) LeaveTarp();
        }

        foreach (var pair in cars)
        {
            var slot = pair.Value;
            if (!slot.Player || !slot.Root) continue;
            var target = WheelSettings.Default;
            if (pair.Key == localId && localAllowed) target = requested;
            else if (!solo && pair.Key != localId && networkingReady &&
                     WheelNetwork.TryGet(slot.Player, out float diameter, out float width, out float wheelbase, out float lift, out float track))
                target = new WheelSettings(diameter, width, wheelbase, lift, track);
            try
            {
                if (target == WheelSettings.Default || !target.IsValid) slot.Clear();
                else
                {
                    slot.Geometry ??= new WheelGeometry(slot.Root);
                    slot.Geometry.Apply(target.Diameter, target.Width, target.Wheelbase, target.Lift, target.Track);
                }
            }
            catch (Exception ex) { Report(ex); }
        }
    }

    private bool MayTune(OverlandNetworkRunner session) => session && session.NetworkRunner &&
        session.NetworkRunner.IsRunning && !session.IsQuittingToMenu && !session.IsMigratingHost &&
        localPlayer && localPlayer.HasInputAuthority && localPlayer.Runner == session.NetworkRunner &&
        (session.IsSinglePlayer || (session.ModsAllowed && networkingReady && WheelNetwork.CanApplyLocal));

    private bool ReadyProfile()
    {
        var header = OverlandSaver.CurrentProfileSave?.Header;
        string name = header?.Name;
        long created = header?.CreationTime.Ticks ?? 0;
        if (string.IsNullOrWhiteSpace(name) || created <= 0) return false;
        if (presets != null && name == profileName && created == profileCreated) return true;
        LeaveTarp();
        presets = null;
        billing = null;
        if (!MechanicShop.TryWallet(out var wallet)) return false;
        var store = new WheelPresets(Path.Combine(MelonEnvironment.UserDataDirectory, "WheelTuning", "presets.json"), name, created);
        store.Load();
        var cashier = new WheelBilling(store);
        try { cashier.Recover(wallet); } catch (Exception ex) { Report(ex); }
        profileName = name;
        profileCreated = created;
        presets = store;
        billing = cashier;
        return true;
    }

    private void SetPanel(WheelSettings value)
    {
        panel.Diameter = value.Diameter;
        panel.Width = value.Width;
        panel.Wheelbase = value.Wheelbase;
        panel.Lift = value.Lift;
        panel.Track = value.Track;
    }

    private bool Purchase(float diameter, float width, float wheelbase, float lift, float track)
    {
        preview.RestoreFrame();
        var proposed = new WheelSettings(diameter, width, wheelbase, lift, track);
        if (!panel.IsOpen || !panel.HasVehicle || !proposed.IsValid ||
            !MayTune(OverlandNetworkRunner.Instance) || !MechanicTarp.Eligible(localPlayer) ||
            !ReadyProfile() || !panel.IsOpen ||
            !CurrentCar(out _) ||
            !MechanicShop.TryWallet(out var wallet)) return false;
        try
        {
            if (!billing.Purchase(localModel, proposed, wallet)) return false;
        }
        catch (Exception ex)
        {
            panel.NetworkStatus = "Purchase interrupted. Check your balance before retrying.";
            messageUntil = Time.realtimeSinceStartup + 5f;
            Report(ex);
            return false;
        }
        nextApply = 0;
        LoggerInstance.Msg($"Installed wheel tuning for {localModel} for {WheelBilling.Price} Pebbles.");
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
        foreach (var player in UnityEngine.Object.FindObjectsOfType<FusionPlayer>())
        {
            if (!player || !player.Object || !player.Object.IsValid || player.Runner != runner || !player.vehicleBase) continue;
            var root = player.vehicleBase.gameObject;
            int id = player.GetInstanceID();
            present.Add(id);
            if (cars.TryGetValue(id, out var previous) && previous.Root != root)
            {
                if (id == localId)
                {
                    traction.Restore();
                    LeaveTarp();
                    nextApply = 0;
                }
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
        if (localId == newId && localModel == model) return;
        traction.Restore();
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
        traction.Restore();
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
        panel.Close();
        ReleaseCars();
        WheelGeometry.Shutdown();
        if (networkingReady) WheelNetwork.Shutdown();
    }
}
