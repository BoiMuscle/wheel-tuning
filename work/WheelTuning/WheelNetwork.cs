using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppFusion;
using Il2CppPhoton.Client;
using MelonLoader;
using Actor = Il2CppPhoton.Realtime.Player;
using Room = Il2CppPhoton.Realtime.Room;

namespace WheelTuning;

// Only standard per-player Photon custom properties. No callback interception,
// changes to room options, direct messages, or writes to another player's data.
internal static partial class WheelNetwork
{
    private const string Property = WheelWire.Property;
    private const string TractionProperty = WheelWire.TractionProperty;
    private const string FitmentProperty = WheelWire.FitmentProperty;
    private const string TravelProperty = WheelWire.TravelProperty;
    private const string PowerProperty = WheelWire.PowerProperty;
    private const string RockLightsProperty = WheelWire.RockLightsProperty;
    private readonly record struct Announcement(string Geometry, string Traction, string Fitment, string Travel, string Power, string RockLights);
    private static readonly List<(WheelSeat Seat, string Value)> guests = new();
    private static readonly Dictionary<WheelSeat, string> guestTraction = new();
    private static readonly Dictionary<WheelSeat, string> guestFitments = new();
    private static readonly Dictionary<WheelSeat, string> guestTravel = new();
    private static readonly Dictionary<WheelSeat, string> guestPower = new();
    private static readonly Dictionary<WheelSeat, string> guestRockLights = new();
    private static readonly Comparison<(WheelSeat Seat, string Value)> Order =
        (a, b) => a.Seat.Owner.CompareTo(b.Seat.Owner);
    private static NetworkRunner runner;
    private static WheelWire wire;
    private static WheelSeat self;
    private static int hostOwner, hostActor;
    private static double pollAt, retryAt, logAt;
    private static Announcement written, attempted;
    private static bool observed;
    private static double Now => Environment.TickCount64 / 1000d;
    internal static string Status { get; private set; } = "Waiting for a vehicle";
    internal static bool CanApplyLocal { get; private set; }
    internal static bool CanAdjustTraction { get; private set; }
    internal static bool CanExtendFitment => CanApplyLocal && (wire == null || wire.CanExtendFitment);
    internal static bool CanAdjustTravel => CanApplyLocal && (wire == null || wire.CanAdjustTravel);
    internal static bool CanAdjustPower => CanApplyLocal && (wire == null || wire.CanAdjustPower);

    internal static void Initialize() => Reset();
    internal static void Shutdown() => Reset();

    internal static void Reset()
    {
        ResetWheelPoses();
        try
        {
            // Withdraw our own announcement only while still on that runner.
            if (written != default && runner && runner.IsRunning && runner.IsInSession)
            {
                var client = runner._cloudServices?._communicator?.Client;
                var mine = client?.LocalPlayer;
                if (mine != null && mine.IsLocal && mine.ActorNumber == self.Actor
                    && client.InRoom && ReadAnnouncement(mine) == written) Write(mine, default);
            }
        }
        catch (Exception ex) { Warn(ex); }
        runner = null;
        wire = null;
        self = default;
        guests.Clear();
        guestTraction.Clear();
        guestFitments.Clear();
        guestTravel.Clear();
        guestPower.Clear();
        guestRockLights.Clear();
        hostOwner = hostActor = 0;
        pollAt = retryAt = 0;
        attempted = written = default;
        observed = CanApplyLocal = CanAdjustTraction = false;
        Status = "Waiting for a vehicle";
    }

    private static void Warn(Exception ex)
    {
        if (Now < logAt) return;
        logAt = Now + 15;
        MelonLogger.Warning("Wheel Tuning sync: " + ex.Message);
    }

    private static string Read(Actor actor) => ReadValue(actor, Property);
    private static Announcement ReadAnnouncement(Actor actor) =>
        new(Read(actor), ReadValue(actor, TractionProperty), ReadValue(actor, FitmentProperty),
            ReadValue(actor, TravelProperty), ReadValue(actor, PowerProperty), ReadValue(actor, RockLightsProperty));

    private static string ReadValue(Actor actor, string property)
    {
        var props = actor.CustomProperties;
        Il2CppSystem.Object key = property;
        return props != null && props.ContainsKey(key) ? props[key]?.ToString() : null;
    }

    private static bool Write(Actor actor, Announcement value)
    {
        if (!actor.IsLocal || actor.IsInactive) return false;
        var properties = new PhotonHashtable();
        // A single actor update keeps all properties coherent. Null withdraws
        // unsupported or obsolete values on older hosts or when leaving.
        properties[(Il2CppSystem.Object)Property] = value.Geometry == null ? null : (Il2CppSystem.Object)value.Geometry;
        properties[(Il2CppSystem.Object)TractionProperty] = value.Traction == null ? null : (Il2CppSystem.Object)value.Traction;
        properties[(Il2CppSystem.Object)FitmentProperty] = value.Fitment == null ? null : (Il2CppSystem.Object)value.Fitment;
        properties[(Il2CppSystem.Object)TravelProperty] = value.Travel == null ? null : (Il2CppSystem.Object)value.Travel;
        properties[(Il2CppSystem.Object)PowerProperty] = value.Power == null ? null : (Il2CppSystem.Object)value.Power;
        properties[(Il2CppSystem.Object)RockLightsProperty] = value.RockLights == null ? null : (Il2CppSystem.Object)value.RockLights;
        return actor.SetCustomProperties(properties, null);
    }

    // Both PlayerRef lookups are server-only in Host mode. Match the game's
    // published Fusion user ID to exactly one active actor in this room. IDs
    // are only compared locally, never logged or included in the property.
    private static int GuestActor(NetworkRunner current, Room room, PlayerRef owner)
    {
        int matched = 0, mapped = 0;
        if (room.PublishUserId)
        {
            string id = null;
            try { id = current.GetPlayerUserId(owner); }
            catch (Exception) { /* The actor may still be joining. */ }
            if (!string.IsNullOrEmpty(id))
            {
                foreach (var candidate in room.Players.Values)
                {
                    if (candidate == null || candidate.IsInactive
                        || !string.Equals(candidate.UserId, id, StringComparison.Ordinal)) continue;
                    if (matched != 0 || candidate.IsLocal || candidate.ActorNumber <= 0) return 0;
                    matched = candidate.ActorNumber;
                }
                if (matched == 0) return 0;
            }
        }
        try
        {
            long unique = current.Simulation.GetPlayerUniqueId(owner);
            if (unique != 0 && current._cloudServices.TryGetActorIdByUniqueId(unique, out int found))
                mapped = found;
        }
        catch (Exception) { /* No simulation mapping yet. */ }
        if (matched > 0 && mapped > 0 && matched != mapped) return 0;
        if (matched > 0) return matched;
        if (mapped > 0) return mapped;

        // Last resort for rooms without published IDs. The generated IL2CPP
        // binding can box the result as an int or throw for an empty nullable.
        try
        {
            var id = current.GetPlayerActorId(owner);
            if (id != null)
            {
                var type = id.GetIl2CppType().FullName;
                if (type == "System.Int32") return id.Unbox<int>();
                else if (type.StartsWith("System.Nullable", StringComparison.Ordinal) && id.HasValue)
                    return id.Value;
            }
        }
        catch (Exception) { /* A missing nullable can fail inside the generated binding. */ }
        return 0;
    }

    private static Actor Resolve(NetworkRunner current, Room room, PlayerRef owner)
    {
        if (owner.Raw <= 0 || !current.IsPlayerValid(owner)) return null;
        int number;
        if (current.IsServer) number = GuestActor(current, room, owner);
        else
        {
            // Client lookup is exclusively for the game's HostPlayerRef.
            // Match the Realtime room master to Fusion's cloud master. The
            // snapshot must also identify this owner and actor in WheelWire.
            number = room.MasterClientId;
            if (number != current._cloudServices.MasterClientActorId) return null;
        }
        if (number <= 0) return null;
        var actor = room.GetPlayer(number, false);
        return actor != null && !actor.IsInactive && !actor.IsLocal && actor.ActorNumber == number ? actor : null;
    }

    private static void ReadGuests(Room room)
    {
        guests.Clear();
        guestTraction.Clear();
        guestFitments.Clear();
        guestTravel.Clear();
        guestPower.Clear();
        guestRockLights.Clear();
        if (room.PlayerCount <= 1) return;
        foreach (var player in UnityEngine.Object.FindObjectsOfType<FusionPlayer>())
        {
            if (!player || player.Runner != runner || !player.Object || !player.Object.IsValid
                || !player.vehicleBase || player.HasInputAuthority) continue;
            var owner = player.Object.InputAuthority;
            var actor = Resolve(runner, room, owner);
            if (actor == null) continue;
            var value = ReadAnnouncement(actor);
            if (value.Geometry == null) continue;
            var seat = new WheelSeat(owner.Raw, actor.ActorNumber, player.Object.Id.Raw);
            guests.Add((seat, value.Geometry));
            if (value.Traction != null) guestTraction[seat] = value.Traction;
            if (value.Fitment != null) guestFitments[seat] = value.Fitment;
            if (value.Travel != null) guestTravel[seat] = value.Travel;
            if (value.Power != null) guestPower[seat] = value.Power;
            if (value.RockLights != null) guestRockLights[seat] = value.RockLights;
        }
        guests.Sort(Order); // enumeration order must never trigger a property write
    }

    private static void Wait(string message)
    {
        if (wire != null) Reset();
        CanApplyLocal = CanAdjustTraction = false;
        Status = message;
    }

    internal static void Tick(FusionPlayer local, WheelSettings localValue, int tractionPercent, bool lightsOn)
    {
        try
        {
            var session = OverlandNetworkRunner.Instance;
            var current = session ? session.NetworkRunner : null;
            if (!current || !current.IsRunning || !local || !local.Object || !local.Object.IsValid
                || local.Runner != current || session.IsMigratingHost || session.IsQuittingToMenu)
            {
                Wait("Waiting for a vehicle");
                return;
            }
            if (session.IsSinglePlayer)
            {
                if (wire != null) Reset();
                CanApplyLocal = CanAdjustTraction = true;
                Status = "Single player";
                return;
            }
            if (!session.ModsAllowed || current.GameMode == GameMode.Shared)
            {
                Wait(!session.ModsAllowed ? "Mods disabled in this session" : "Host authority required");
                return;
            }
            if (!current.IsInSession || !local.HasInputAuthority || current.LocalPlayer.Raw <= 0
                || local.Object.InputAuthority.Raw != current.LocalPlayer.Raw || local.Object.Id.Raw == 0)
            {
                Wait("Waiting for co-op session");
                return;
            }
            double now = Now;
            if (current != runner || self.Car != local.Object.Id.Raw || self.Owner != current.LocalPlayer.Raw)
                Reset();
            if (now < pollAt) return;
            pollAt = now + .35;
            var client = current._cloudServices?._communicator?.Client;
            var room = client?.CurrentRoom;
            var mine = client?.LocalPlayer;
            if (room == null || !client.InRoom || mine == null || !mine.IsLocal || mine.ActorNumber <= 0)
            {
                Wait("Waiting for Photon room");
                return;
            }
            var host = mine;
            int authority = current.LocalPlayer.Raw;
            if (!current.IsServer)
            {
                var roster = OverlandSessionPlayers.Instance;
                if (!roster || !roster.IsValid || roster.Runner != current
                    || (host = Resolve(current, room, roster.HostPlayerRef)) == null)
                {
                    Wait("Waiting for co-op host");
                    return;
                }
                authority = roster.HostPlayerRef.Raw;
            }
            var seat = new WheelSeat(current.LocalPlayer.Raw, mine.ActorNumber, local.Object.Id.Raw);
            if (wire == null || self != seat || hostOwner != authority || hostActor != host.ActorNumber)
            {
                if (wire != null) Reset();
                runner = current;
                self = seat;
                hostOwner = authority;
                hostActor = host.ActorNumber;
                wire = new WheelWire(seat, hostOwner, hostActor, (uint)Random.Shared.Next(1, int.MaxValue));
            }
            if (!localValue.IsValid) localValue = WheelSettings.Default;
            if (tractionPercent is < 100 or > 200) tractionPercent = 100;
            Announcement desired;
            if (wire.IsHost)
            {
                ReadGuests(room);
                string geometry = wire.Publish(localValue, guests);
                desired = new(geometry, wire.PublishTraction(tractionPercent, guestTraction),
                    wire.PublishFitment(localValue, guestFitments), wire.PublishTravel(localValue, guestTravel),
                    wire.PublishPower(localValue, guestPower), wire.PublishRockLights(lightsOn, guestRockLights));
            }
            else
            {
                var snapshot = ReadAnnouncement(host);
                string geometry = wire.Subscribe(localValue, snapshot.Geometry);
                desired = new(geometry, wire.SubscribeTraction(tractionPercent, snapshot.Traction),
                    wire.SubscribeFitment(localValue, snapshot.Fitment), wire.SubscribeTravel(localValue, snapshot.Travel),
                    wire.SubscribePower(localValue, snapshot.Power), wire.SubscribeRockLights(lightsOn, snapshot.RockLights));
            }

            var echoed = ReadAnnouncement(mine);
            bool ready = desired != default && echoed == desired;
            if (desired != echoed && (desired != default || written != default)
                && (desired != attempted || now >= retryAt))
            {
                attempted = desired;
                retryAt = now + 3;
                if (Write(mine, desired)) written = desired;
            }
            if (ready && !observed)
            {
                observed = true;
                MelonLogger.Msg(wire.IsHost ? "Wheel Tuning host marker visible." : "Wheel Tuning offer visible.");
            }
            CanApplyLocal = wire.CanApplyLocal;
            CanAdjustTraction = wire.CanAdjustTraction;
            Status = wire.IsHost
                ? observed ? $"Hosting · {wire.PeerCount} synced" : "Hosting · waiting for sync"
                : !wire.HasHost ? "Compatible host mod not detected · stock wheels"
                : !CanApplyLocal ? "Waiting for host confirmation"
                : !CanExtendFitment ? "Co-op · 140% tires / 115% wheelbase max"
                : !CanAdjustTravel ? "Co-op · stock suspension travel"
                : !CanAdjustPower ? "Co-op · stock engine power"
                : $"Co-op connected · {wire.PeerCount} synced";
        }
        catch (Exception ex)
        {
            Wait("Co-op sync unavailable · stock wheels");
            Warn(ex);
        }
    }

    // A respawn or a host change can occur between property polls. Never
    // carry the previous seat's acknowledgement over to the replacement.
    internal static bool MatchesLocalSeat(FusionPlayer local)
    {
        try
        {
            return CanApplyLocal && wire != null && runner && runner.IsRunning && runner.IsInSession
                && runner.IsServer == wire.IsHost && runner.LocalPlayer.Raw == self.Owner
                && local && local.Runner == runner && local.Object && local.Object.IsValid
                && local.HasInputAuthority && local.Object.InputAuthority.Raw == self.Owner
                && local.Object.Id.Raw == self.Car;
        }
        catch (Exception ex) { Warn(ex); return false; }
    }

    // Only the host runs another owner's authoritative solver. A legacy
    // geometry-only offer grants no permission to alter that tire model.
    internal static bool TryGetTraction(FusionPlayer remote, out int percent)
    {
        percent = 100;
        try
        {
            return CanAdjustTraction && wire != null && wire.IsHost && runner && runner.IsRunning
                && runner.IsServer && runner.IsInSession && remote && remote.Runner == runner
                && remote.Object && remote.Object.IsValid && !remote.HasInputAuthority && remote.HasStateAuthority
                && wire.TryGetTraction(remote.Object.InputAuthority.Raw, remote.Object.Id.Raw, out percent);
        }
        catch (Exception ex) { Warn(ex); return false; }
    }

    internal static bool TryGet(FusionPlayer remote, out WheelSettings settings)
    {
        settings = WheelSettings.Default;
        try
        {
            return CanApplyLocal && wire != null && remote && remote.Runner == runner
                && remote.Object && remote.Object.IsValid
                && wire.TryGet(remote.Object.InputAuthority.Raw, remote.Object.Id.Raw, out settings);
        }
        catch (Exception ex) { Warn(ex); return false; }
    }

    internal static bool TryGetRockLights(FusionPlayer remote)
    {
        try
        {
            return CanApplyLocal && wire != null && runner && runner.IsRunning && runner.IsInSession
                && remote && remote.Runner == runner && !remote.HasInputAuthority && remote.Object && remote.Object.IsValid
                && wire.TryGetRockLights(remote.Object.InputAuthority.Raw, remote.Object.Id.Raw);
        }
        catch (Exception ex) { Warn(ex); return false; }
    }
}
