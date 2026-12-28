using Il2CppFusion.Addons.Physics;

namespace WheelTuning;

internal enum WheelSimulationRole { Observer, Predicted, Authoritative }

internal static class WheelSimulation
{
    internal static WheelSimulationRole Classify(bool stateAuthority, bool inputAuthority,
        bool inSimulation, bool dynamicBody, ClientPhysicsSimulation clientMode)
    {
        if (stateAuthority) return WheelSimulationRole.Authoritative;
        return inputAuthority && inSimulation && dynamicBody &&
            clientMode is ClientPhysicsSimulation.SimulateForward or ClientPhysicsSimulation.SimulateAlways
            ? WheelSimulationRole.Predicted : WheelSimulationRole.Observer;
    }
}
