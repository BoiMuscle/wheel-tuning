using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppPhoton.Client;
using Actor = Il2CppPhoton.Realtime.Player;

namespace WheelTuning;

internal static partial class WheelNetwork
{
    private static readonly WheelPoseWire poses = new();
    private static uint poseEpoch;
    private static bool poseWritten, poseHostFrame;
    private static double nextPoseRead;

    private static void ResetWheelPoses()
    {
        try { if (poseWritten) SetHostWheelPoseProperty(null); }
        catch (Exception e) { Warn(e); }
        poseWritten = poseHostFrame = false;
        poseEpoch = 0; nextPoseRead = 0;
        poses.Reset();
    }

    // Called once per render frame. Property reads poll the room's in-memory cache.
    // The host requests wheel capture only when another participating peer can use it.
    internal static bool BeginWheelPoseFrame(FusionPlayer local)
    {
        poseHostFrame = false;
        try
        {
            var session = OverlandNetworkRunner.Instance;
            if (!session || session.IsSinglePlayer || !session.ModsAllowed || session.IsMigratingHost ||
                session.IsQuittingToMenu || !runner || !runner.IsRunning || session.NetworkRunner != runner ||
                wire == null || !MatchesLocalSeat(local) || wire.HostEpoch == 0)
            {
                if (poseEpoch != 0) ResetWheelPoses();
                return false;
            }
            if (poseEpoch != wire.HostEpoch)
            {
                poseEpoch = wire.HostEpoch;
                poses.Reset(poseEpoch); nextPoseRead = 0;
            }
            double now = Now;
            if (wire.IsHost) return poseHostFrame = wire.PeerCount > 0 && poses.IsDue(now);
            if (now >= nextPoseRead)
            {
                nextPoseRead = now + 1d / 30;
                poses.Receive(GetHostWheelPoseProperty(), now, runner.Tick, runner.DeltaTime);
            }
        }
        catch (Exception ex) { Warn(ex); }
        return false;
    }

    internal static void SendWheelPoses(IReadOnlyList<WheelPoseCar> cars)
    {
        if (!poseHostFrame) return;
        poseHostFrame = false;
        try
        {
            if (wire == null || !wire.IsHost || !runner || !runner.IsRunning || !runner.IsServer ||
                wire.HostEpoch != poseEpoch || cars == null) return;
            foreach (var car in cars) if (!wire.HasSeat(car.Owner, car.Car)) return;
            var value = poses.Publish(cars, runner.Tick, Now);
            if (value == null) return;
            if (SetHostWheelPoseProperty(value)) poseWritten = true;
            else poses.RetryWrite();
        }
        catch (Exception ex) { poses.RetryWrite(); Warn(ex); }
    }

    internal static bool WheelPoseSeat(int owner, uint car) => wire != null && wire.HasSeat(owner,car);

    internal static bool TryGetWheelPose(int owner, uint car, out WheelPoseSample sample)
    {
        sample = default;
        return poseEpoch != 0 && CanApplyLocal && wire != null && !wire.IsHost &&
            wire.HostEpoch == poseEpoch && wire.HasSeat(owner,car) && poses.TryGet(owner,car,Now,out sample);
    }

    private static Actor CurrentPoseHost()
    {
        if (!runner || !runner.IsRunning || !runner.IsInSession) return null;
        var services = runner._cloudServices;
        var client = services?._communicator?.Client;
        var room = client?.CurrentRoom;
        var mine = client?.LocalPlayer;
        if (room == null || !client.InRoom || mine == null || !mine.IsLocal || mine.IsInactive ||
            mine.ActorNumber != self.Actor || room.MasterClientId != hostActor ||
            (!runner.IsServer && services.MasterClientActorId != hostActor))
            return null;
        var actor = runner.IsServer ? mine : room.GetPlayer(hostActor,false);
        return actor != null && actor.ActorNumber == hostActor && !actor.IsInactive && actor.IsLocal == runner.IsServer ? actor : null;
    }

    private static string GetHostWheelPoseProperty()
    {
        var host = CurrentPoseHost();
        return host != null && !host.IsLocal ? ReadValue(host,WheelPoseWire.Property) : null;
    }

    private static bool SetHostWheelPoseProperty(string value)
    {
        var host = CurrentPoseHost();
        if (host == null || !host.IsLocal) return false;
        var fields = new PhotonHashtable();
        fields[(Il2CppSystem.Object)WheelPoseWire.Property] = value == null ? null : (Il2CppSystem.Object)value;
        return host.SetCustomProperties(fields,null);
    }
}
