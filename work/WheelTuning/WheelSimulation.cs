using Il2CppFusion.Addons.Physics;

namespace WheelTuning;

internal enum WheelSimulationRole { Observer, Predicted, Authoritative }

internal static class WheelSimulation
{
    internal static WheelSimulationRole Classify(bool stateAuthority, bool inputAuthority,
        bool inSimulation, bool dynamicBody, ClientPhysicsSimulation clientMode, bool hostDimensionsAvailable = false)
    {
        if (stateAuthority) return WheelSimulationRole.Authoritative;
        // Fusion may simulate a remote driver's dynamic vehicle on a guest, too.
        return (inputAuthority || hostDimensionsAvailable) && inSimulation && dynamicBody &&
            clientMode is ClientPhysicsSimulation.SimulateForward or ClientPhysicsSimulation.SimulateAlways
            ? WheelSimulationRole.Predicted : WheelSimulationRole.Observer;
    }
}
