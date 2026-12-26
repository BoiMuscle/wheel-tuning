using System;
using Il2CppVehiclePhysics;

namespace WheelTuning;

// This game's EngineSettingsCloner only copies the subset changed by an
// upgrade. Capture the complete fitted curve so a private copy retains the
// car's idle, engine braking, fuel model, inertia and limiter behaviour.
internal readonly record struct EnginePower(
    float IdleRpm,
    float PeakRpm,
    float MaxRpm,
    float IdleRpmTorque,
    float PeakRpmTorque,
    float IdleRpmCurveBias,
    float PeakRpmCurveBias,
    float Inertia,
    float FrictionTorque,
    float RotationalFriction,
    float ViscousFriction,
    bool TorqueCap,
    float TorqueCapLimit,
    bool PowerCap,
    float PowerCapLimit,
    bool RpmLimiter,
    Engine.RpmLimiterMode RpmLimiterMode,
    float RpmLimiterMax,
    float RpmLimiterCutoffTime,
    Engine.IdleControlType IdleControl,
    float MaxIdleThrottle,
    float ActiveIdleRange,
    float ActiveIdleBias,
    bool CanStall,
    float StallBias,
    float StalledFrictionTorque,
    float StarterMotorBias,
    float MaxFuelPerRev,
    float FuelDensity,
    float FuelConsumptionCorrection)
{
    internal static EnginePower Read(Engine.Settings source) => new(
        source.idleRpm, source.peakRpm, source.maxRpm,
        source.idleRpmTorque, source.peakRpmTorque, source.idleRpmCurveBias,
        source.peakRpmCurveBias, source.inertia, source.frictionTorque,
        source.rotationalFriction, source.viscousFriction, source.torqueCap,
        source.torqueCapLimit, source.powerCap, source.powerCapLimit,
        source.rpmLimiter, source.rpmLimiterMode, source.rpmLimiterMax,
        source.rpmLimiterCutoffTime, source.idleControl, source.maxIdleThrottle,
        source.activeIdleRange, source.activeIdleBias, source.canStall,
        source.stallBias, source.stalledFrictionTorque, source.starterMotorBias,
        source.maxFuelPerRev, source.fuelDensity, source.fuelConsumptionCorrection);

    internal bool TryScale(int percent, out EnginePower target)
    {
        target = this;
        if (percent <= 100 || !(IdleRpm >= 0f && IdleRpm <= PeakRpm && PeakRpm <= MaxRpm) ||
            !float.IsFinite(MaxRpm) || MaxRpm <= 0f || !(IdleRpmTorque >= 0f && PeakRpmTorque >= 0f) ||
            (TorqueCap && !(TorqueCapLimit >= 0f)) || (PowerCap && !(PowerCapLimit >= 0f))) return false;
        float factor = Math.Min(percent, 200) / 100f;
        // VPP defines the two full-throttle torque points in Nm. It
        // interpolates the rest of the curve and applies its own friction.
        // Preserve cap switches, scaling the fitted output limits with it.
        target = this with {
            IdleRpmTorque = IdleRpmTorque * factor,
            PeakRpmTorque = PeakRpmTorque * factor,
            TorqueCapLimit = TorqueCap ? TorqueCapLimit * factor : TorqueCapLimit,
            PowerCapLimit = PowerCap ? PowerCapLimit * factor : PowerCapLimit
        };
        return float.IsFinite(target.IdleRpmTorque) && float.IsFinite(target.PeakRpmTorque)
            && (!TorqueCap || float.IsFinite(target.TorqueCapLimit))
            && (!PowerCap || float.IsFinite(target.PowerCapLimit));
    }

    internal void Write(Engine.Settings dest)
    {
        dest.idleRpm = IdleRpm;
        dest.peakRpm = PeakRpm;
        dest.maxRpm = MaxRpm;
        dest.idleRpmTorque = IdleRpmTorque;
        dest.peakRpmTorque = PeakRpmTorque;
        dest.idleRpmCurveBias = IdleRpmCurveBias;
        dest.peakRpmCurveBias = PeakRpmCurveBias;
        dest.inertia = Inertia;
        dest.frictionTorque = FrictionTorque;
        dest.rotationalFriction = RotationalFriction;
        dest.viscousFriction = ViscousFriction;
        dest.torqueCap = TorqueCap;
        dest.torqueCapLimit = TorqueCapLimit;
        dest.powerCap = PowerCap;
        dest.powerCapLimit = PowerCapLimit;
        dest.rpmLimiter = RpmLimiter;
        dest.rpmLimiterMode = RpmLimiterMode;
        dest.rpmLimiterMax = RpmLimiterMax;
        dest.rpmLimiterCutoffTime = RpmLimiterCutoffTime;
        dest.idleControl = IdleControl;
        dest.maxIdleThrottle = MaxIdleThrottle;
        dest.activeIdleRange = ActiveIdleRange;
        dest.activeIdleBias = ActiveIdleBias;
        dest.canStall = CanStall;
        dest.stallBias = StallBias;
        dest.stalledFrictionTorque = StalledFrictionTorque;
        dest.starterMotorBias = StarterMotorBias;
        dest.maxFuelPerRev = MaxFuelPerRev;
        dest.fuelDensity = FuelDensity;
        dest.fuelConsumptionCorrection = FuelConsumptionCorrection;
    }
}
