using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using Il2CppVehiclePhysics;
using WheelTuning;

// Narrow model of the game wrappers. Drive the real ownership and curve
// implementation here. Engine combustion and dynamometer readings are tested
// in the game, not duplicated by a substitute physics model.
namespace Il2CppVehiclePhysics
{
    internal sealed class Engine : Handle
    {
        internal enum RpmLimiterMode { InjectionCut, InjectionLimit }
        internal enum IdleControlType { Passive, Active }
        internal sealed class Settings : Handle
        {
            public float idleRpm { get; set; }
            public float peakRpm { get; set; }
            public float maxRpm { get; set; }
            public float idleRpmTorque { get; set; }
            public float peakRpmTorque { get; set; }
            public float idleRpmCurveBias { get; set; }
            public float peakRpmCurveBias { get; set; }
            public float inertia { get; set; }
            public float frictionTorque { get; set; }
            public float rotationalFriction { get; set; }
            public float viscousFriction { get; set; }
            public bool torqueCap { get; set; }
            public float torqueCapLimit { get; set; }
            public bool powerCap { get; set; }
            public float powerCapLimit { get; set; }
            public bool rpmLimiter { get; set; }
            public Engine.RpmLimiterMode rpmLimiterMode { get; set; }
            public float rpmLimiterMax { get; set; }
            public float rpmLimiterCutoffTime { get; set; }
            public Engine.IdleControlType idleControl { get; set; }
            public float maxIdleThrottle { get; set; }
            public float activeIdleRange { get; set; }
            public float activeIdleBias { get; set; }
            public bool canStall { get; set; }
            public float stallBias { get; set; }
            public float stalledFrictionTorque { get; set; }
            public float starterMotorBias { get; set; }
            public float maxFuelPerRev { get; set; }
            public float fuelDensity { get; set; }
            public float fuelConsumptionCorrection { get; set; }
        }

        private Settings mounted;
        internal bool FailWrite;
        internal int Writes;
        internal Settings settings
        {
            get => mounted;
            set
            {
                if (FailWrite) throw new InvalidOperationException("Temporary engine write failure");
                mounted = value;
                ++Writes;
            }
        }
    }

    internal sealed class VPVehicleController
    {
        internal Engine.Settings engine;
        internal Engine m_engine;
        public static implicit operator bool(VPVehicleController value) => value != null;
    }

    internal static class EngineFixture
    {
        internal static readonly ConditionalWeakTable<VehicleBase, VPVehicleController> Cars = new();
        internal static T TryCast<T>(this VehicleBase owner) where T : class =>
            Cars.TryGetValue(owner, out var result) ? result as T : null;
    }
}

internal static class PowerTests
{
    private static Engine.Settings Burro() => new()
    {
        idleRpm = 700, peakRpm = 3000, maxRpm = 4600, idleRpmTorque = 136, peakRpmTorque = 207,
        idleRpmCurveBias = .5f, peakRpmCurveBias = .44f, inertia = .7f,
        frictionTorque = 32, rotationalFriction = .012f, viscousFriction = .0095f,
        torqueCap = true, torqueCapLimit = 221.37732f, powerCap = true, powerCapLimit = 72,
        rpmLimiter = true, rpmLimiterMode = Engine.RpmLimiterMode.InjectionLimit,
        rpmLimiterMax = 4600, rpmLimiterCutoffTime = .07f, idleControl = Engine.IdleControlType.Active,
        maxIdleThrottle = .48f, activeIdleRange = 252, activeIdleBias = .3f, canStall = true,
        stallBias = .48f, stalledFrictionTorque = 114, starterMotorBias = .8f,
        maxFuelPerRev = .08f, fuelDensity = .722f, fuelConsumptionCorrection = .98f
    };

    private static VehicleBase Car(Engine.Settings shared, out VPVehicleController controller)
    {
        var car = new VehicleBase(null);
        controller = new VPVehicleController { engine = shared, m_engine = new Engine { settings = shared } };
        EngineFixture.Cars.Add(car, controller);
        return car;
    }

    internal static int Run()
    {
        int count = 0;
        void Check(bool ok, string why)
        {
            if (!ok) throw new Exception("Engine power: " + why);
            ++count;
        }
        var source = Burro();
        var before = EnginePower.Read(source);
        var car = Car(source, out var controller);
        var guest = Car(source, out var other);
        var block = controller.m_engine;
        var power = new WheelPower();
        var peer = new WheelPower();
        power.Update(car, 100);
        Check(block.settings == source && block.Writes == 1, "100% cannot change the fitted engine");
        var fields = typeof(Engine.Settings).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        Check(fields.Length == 30, "all fields from the fitted engine contract");
        for (int pct = 101; pct <= 200; pct++)
        {
            power.Update(car, pct);
            var active = block.settings;
            Check(active != source && controller.engine == source, "private solver copy");
            foreach (var f in fields)
            {
                object wanted = f.GetValue(source);
                if (f.Name is "idleRpmTorque" or "peakRpmTorque" or "torqueCapLimit" or "powerCapLimit")
                    wanted = (float)wanted * (pct / 100f);
                Check(Equals(f.GetValue(active), wanted), "preserve or scale " + f.Name);
            }
            power.Update(car, pct);
            Check(block.settings == active && block.Writes == 2, "no remount or compounding");
            Check(EnginePower.Read(source) == before && other.m_engine.settings == source, "untouched shared source");
        }

        peer.Update(guest, 125);
        Check(other.m_engine.settings != block.settings && other.m_engine.settings.peakRpmTorque == 258.75f,
              "independent vehicle settings");
        peer.Restore();
        Check(other.m_engine.settings == source && block.settings.peakRpmTorque == 414f, "independent release");

        // Native EngineUpgradeEffect updates the fitted settings in place.
        source.peakRpmTorque = 190f;
        source.idleRpmTorque = 125f;
        source.powerCapLimit = 66f;
        power.Update(car, 200);
        Check(block.settings.peakRpmTorque == 380f && block.settings.idleRpmTorque == 250f &&
              block.settings.powerCapLimit == 132f, "in-place tier refit");
        source.peakRpmTorque = 175f;
        source.rpmLimiterMax = 3600f;
        source.inertia = .95f;
        source.frictionTorque = 68f;
        power.Update(car, 200);
        Check(block.settings.peakRpmTorque == 350f && block.settings.rpmLimiterMax == 3600f &&
              block.settings.inertia == .95f && block.settings.frictionTorque == 68f, "removed tier and fitted losses");
        power.Update(car, 100);
        Check(block.settings == source && source.peakRpmTorque == 175f, "reset to latest tier");

        power.Update(car, 175);
        var changed = Burro();
        controller.engine = changed;
        power.Update(car, 175);
        Check(block.settings.peakRpmTorque == 207f * 1.75f, "controller replacement");
        var newer = Burro();
        controller.engine = newer;
        power.Restore();
        Check(block.settings == newer, "release before next refresh keeps replacement");

        power.Update(car, 170);
        var independent = Burro();
        independent.peakRpmTorque = 288f;
        block.settings = independent;
        power.Restore();
        Check(block.settings == independent, "never undo a newer solver fit");
        power.Update(car, 150);
        Check(block.settings.peakRpmTorque == 432f, "honour independent fitted curve");
        power.Update(guest, 120);
        Check(block.settings == independent && other.m_engine.settings != source, "switch vehicles");
        power.Update(null, 200);
        Check(other.m_engine.settings == source, "loss of authority");

        controller.engine = block.settings = Burro();
        power.Update(car, 200);
        var replacement = new Engine { settings = block.settings };
        controller.m_engine = replacement;
        var refit = Burro();
        refit.peakRpmTorque = 255f;
        controller.engine = refit;
        power.Update(car, 200);
        Check(replacement.settings.peakRpmTorque == 510f && block.settings.peakRpmTorque == 207f,
              "new block inheriting private settings follows a simultaneous refit");
        var inherited = new Engine { settings = replacement.settings };
        controller.m_engine = inherited;
        power.Restore();
        Check(inherited.settings == refit && replacement.settings == refit, "immediate detach of inherited copy");

        power.Update(car, 150);
        inherited.FailWrite = true;
        MelonLoader.MelonLogger.AllowPowerWarning = true;
        try { Check(!power.Restore(), "failed release retained for retry"); }
        finally { MelonLoader.MelonLogger.AllowPowerWarning = false; inherited.FailWrite = false; }
        Check(power.Restore() && inherited.settings == refit && power.Restore(), "retry exact identity and repeat");
        power.Update(car, 150);
        car.initialized = false;
        power.Update(car, 170);
        Check(inherited.settings == refit, "vehicle disabled");
        power.Update(new VehicleBase(null), 150);
        Check(power.Restore(), "unsupported vehicle skipped");

        var edge = before with { IdleRpmTorque = 0f, PeakRpm = before.MaxRpm, TorqueCap = false, PowerCap = false };
        Check(edge.TryScale(225, out var top) && top.IdleRpmTorque == 0f && top.PeakRpmTorque == 414f &&
              top.TorqueCapLimit == edge.TorqueCapLimit && top.PowerCapLimit == edge.PowerCapLimit,
              "zero idle torque, peak at redline, disabled caps preserved and multiplier clamped");
        Check(!before.TryScale(99, out _) && !before.TryScale(100, out _), "below range or stock");
        Check(!(before with { PeakRpmTorque = float.MaxValue }).TryScale(200, out _), "overflow");
        Check(!(before with { IdleRpmTorque = float.NaN }).TryScale(150, out _), "non-finite torque");
        Check(!(before with { PowerCapLimit = float.PositiveInfinity }).TryScale(150, out _), "non-finite cap");
        Check(!(before with { PeakRpm = 6200f }).TryScale(200, out _), "invalid RPM range");
        return count;
    }
}
