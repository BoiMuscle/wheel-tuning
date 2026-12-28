using System;
using Il2CppFusion.Addons.Physics;
using WheelTuning;

internal static class WheelPosePlaybackTests
{
    internal static int Run()
    {
        int checks = 0;
        void Check(bool ok, string name)
        {
            if (!ok) throw new Exception("Guest wheel playback: " + name);
            checks++;
        }
        static WheelPoseSample Sample(uint n, int tick, double time, float left, float right) =>
            new(n, tick, time, new[] { new WheelPoseCorner(left, .63f, 2f), new WheelPoseCorner(right, .54f, 1.8f) });
        var player = new WheelPosePlayback();
        var parked = Sample(1, 10, 1, .32f, .25f);
        player.Accept(parked);
        for (int frame = 0; frame < 100; frame++)
        {
            player.Accept(parked);
            Check(player.Height(0, 1 + frame / 120d) == .32f && player.Height(1, 1 + frame / 120d) == .25f,
                "two parked wheels remain at the host's independent heights over repeated renders");
        }
        var flex = Sample(2, 15, 1.1, .42f, .21f);
        player.Accept(flex);
        Check(Math.Abs(player.Height(0, 1.15) - .37f) < .0001f, "terrain compression interpolates");
        Check(Math.Abs(player.Height(1, 1.15) - .23f) < .0001f, "opposite corner extends independently");
        player.Accept(flex);
        Check(Math.Abs(player.Height(0, 1.19) - .41f) < .0001f, "an unchanged network sample never restarts the blend");
        player.Accept(Sample(3, 20, 1.20, .34f, .37f));
        Check(Math.Abs(player.Height(1, 1.20) - .21f) < .0001f, "direction reversal starts at the last rendered position");
        Check(Math.Abs(player.Height(1, 1.35) - .37f) < .0001f, "arrives at the host position without overshoot");
        player.Accept(Sample(9, 70, 2.30, -.25f, -.35f));
        Check(player.Height(0, 2.30) == -.25f, "reacquisition after a long gap starts at the current position");

        foreach (var mode in Enum.GetValues<ClientPhysicsSimulation>())
        {
            bool simulates = mode is ClientPhysicsSimulation.SimulateAlways or ClientPhysicsSimulation.SimulateForward;
            Check(WheelSimulation.Classify(false, false, true, true, mode, true) ==
                (simulates ? WheelSimulationRole.Predicted : WheelSimulationRole.Observer),
                "a dynamic remote car follows the verified host fit when this guest simulates physics");
            Check(WheelSimulation.Classify(false, false, false, true, mode, true) == WheelSimulationRole.Observer &&
                WheelSimulation.Classify(false, true, true, false, mode, true) == WheelSimulationRole.Observer,
                "receiving a host fit never enables physics for a visual proxy");
        }
        return checks;
    }
}
