using System;
using Il2CppFusion.Addons.Physics;
using WheelTuning;

namespace Il2CppFusion.Addons.Physics
{
    internal enum ClientPhysicsSimulation { Disabled, SyncTransforms, SimulateForward, SimulateAlways }
}

internal static class WheelSimulationTests
{
    internal static int Run()
    {
        int checks = 0;
        void Expect(WheelSimulationRole expected, bool host, bool driver, bool simulating,
            bool dynamicBody, ClientPhysicsSimulation mode)
        {
            if (WheelSimulation.Classify(host, driver, simulating, dynamicBody, mode) != expected)
                throw new Exception($"Unexpected wheel simulation role with {mode}, host={host}, driver={driver}.");
            checks++;
        }

        foreach (var mode in Enum.GetValues<ClientPhysicsSimulation>())
        {
            Expect(WheelSimulationRole.Authoritative, true, false, true, true, mode);
            Expect(WheelSimulationRole.Observer, false, false, true, true, mode);
            Expect(WheelSimulationRole.Observer, false, true, false, true, mode);
            Expect(WheelSimulationRole.Observer, false, true, true, false, mode);
        }
        Expect(WheelSimulationRole.Observer, false, true, true, true, ClientPhysicsSimulation.Disabled);
        Expect(WheelSimulationRole.Observer, false, true, true, true, ClientPhysicsSimulation.SyncTransforms);
        Expect(WheelSimulationRole.Predicted, false, true, true, true, ClientPhysicsSimulation.SimulateForward);
        Expect(WheelSimulationRole.Predicted, false, true, true, true, ClientPhysicsSimulation.SimulateAlways);
        return checks;
    }
}
