using System;
using System.Linq;
using Il2Cpp;
using Il2CppVehiclePhysics;
using WheelTuning;

// Narrow copies of the public data contract. The fixtures check profile
// selection, geometry-independent installation and exact ownership restoration.
// Force generation itself is tested against the game, not simulated here.
namespace Il2Cpp
{
    internal enum MaterialLabel
    {
        None = 0, Grass = 2, Gravel = 4, Mud = 8, DeepMud = 16, Dirt = 32, Water = 64,
        Rock = 128, LooseRock = 256, WoodPlank = 512, WoodTrunk = 1024, Snow = 2048,
        DeepSnow = 4096, Ice = 8192, Sand = 16384, DeepSand = 32768, QuickSand = 65536,
        Bricks = 131072, ShallowSnow = 262144
    }

    internal sealed class GroundMaterialConfig
    {
        internal MaterialLabel Label;
        public static implicit operator bool(GroundMaterialConfig value) => value != null;
    }
}

namespace MelonLoader
{
    internal static class MelonLogger
    {
        public static void Warning(string msg) => throw new Exception("Unexpected traction warning " + msg);
    }
}

namespace Il2CppVehiclePhysics
{
    internal class Handle
    {
        private static int last;
        internal IntPtr Pointer { get; } = new(++last);
        internal T TryCast<T>() where T : class => this as T;
    }

    internal class TireFrictionBase : Handle { }

    internal sealed class TireFrictionStandard : TireFrictionBase
    {
        internal Settings settings;
        internal sealed class Settings : Handle
        {
            public float longitudinalPeakSlip, longitudinalLimitSlip, longitudinalPeakFriction, longitudinalLimitFriction;
            public float longitudinalA, longitudinalB, longitudinalC;
            public float lateralPeakSlip, lateralLimitSlip, lateralPeakFriction, lateralLimitFriction;
            public float lateralA, lateralB, lateralC;
            public float combinationShapeFactor, nominalLoad;
            public float longitudinalLoadSensMax, longitudinalLoadSensMin, longitudinalZeroLoadPeak;
            public float lateralLoadSensMax, lateralLoadSensMin, lateralZeroLoadPeak;
            public float maxAdherentVelocity, zeroVSlipVelocity, rollingResistance;
            public bool longitudinalLoadSensOnly;
            public int version;
        }
    }

    internal sealed class VehicleBase
    {
        internal sealed class WheelState
        {
            internal bool enabled = true, grounded = true;
            internal Ground groundMaterial = new();
        }

        internal sealed class Ground
        {
            internal GroundMaterialConfig Config = new();
        }

        internal bool initialized = true;
        internal int Writes;
        internal readonly WheelState[] wheelState;
        internal readonly TireFrictionBase[] Models;
        internal int wheelCount => wheelState.Length;
        public static implicit operator bool(VehicleBase v) => v != null;
        internal VehicleBase(TireFrictionStandard shared, params MaterialLabel[] labels)
        {
            Models = Enumerable.Repeat<TireFrictionBase>(shared, labels.Length).ToArray();
            wheelState = labels.Select(l => new WheelState { groundMaterial = new Ground {
                Config = new GroundMaterialConfig { Label = l } } }).ToArray();
        }

        internal TireFrictionBase GetWheelTireFriction(int index) => Models[index];
        internal void SetWheelTireFriction(int index, TireFrictionBase model) { Models[index] = model; Writes++; }
    }
}

internal static class TractionTests
{
    // Factory breakpoints from the small camper, medium crawler and large
    // work truck tire definitions. Other fields provide preservation checks.
    private static TireFrictionStandard Tire(int size)
    {
        float Pick(float small, float medium, float large) => size == 0 ? small : size == 1 ? medium : large;
        return new TireFrictionStandard { settings = new TireFrictionStandard.Settings {
            longitudinalPeakSlip = Pick(.22f,.26f,.28f), longitudinalLimitSlip = Pick(.75f,.75f,.90f),
            longitudinalPeakFriction = Pick(.95f,1.1f,1.3f), longitudinalLimitFriction = Pick(.75f,.75f,.94f),
            lateralPeakSlip = Pick(11.85f,14,15.1f), lateralLimitSlip = Pick(42.75f,47,51.25f),
            lateralPeakFriction = Pick(1.16f,1.24f,1.27f), lateralLimitFriction = Pick(.96f,1.02f,1.04f),
            longitudinalA = .7f, longitudinalB = .24f, longitudinalC = .08f,
            lateralA = .95f, lateralB = .05f, lateralC = .05f, nominalLoad = 2500,
            longitudinalLoadSensMax = 1.2f, longitudinalLoadSensMin = .8f, longitudinalZeroLoadPeak = .9f,
            lateralLoadSensMax = 1.2f, lateralLoadSensMin = .8f, lateralZeroLoadPeak = .9f,
            maxAdherentVelocity = .75f, zeroVSlipVelocity = .16f, rollingResistance = .012f,
            combinationShapeFactor = 1.8f, longitudinalLoadSensOnly = size == 0, version = 1
        }};
    }

    internal static int Run()
    {
        int checks = 0;
        void Check(bool yes, string label)
        {
            if (!yes) throw new Exception("Traction: " + label);
            checks++;
        }
        var fields = typeof(TireFrictionStandard.Settings).GetFields();
        bool Equal(TireFrictionStandard.Settings a, TireFrictionStandard.Settings b, bool allowChanges) =>
            fields.All(f => (allowChanges && (f.Name.EndsWith("PeakSlip") || f.Name.EndsWith("LimitFriction"))) ||
                            Equals(f.GetValue(a), f.GetValue(b)));

        for (int size = 0; size < 3; size++)
        {
            var stock = Tire(size);
            var baseline = Tire(size).settings;
            foreach (MaterialLabel label in Enum.GetValues<MaterialLabel>())
            {
                var profile = WheelTraction.CreateProfile(stock, (int)label);
                if (label is MaterialLabel.None or MaterialLabel.Water or MaterialLabel.QuickSand or MaterialLabel.Ice)
                {
                    Check(profile == stock, "untouched " + label);
                    continue;
                }
                var model = profile.settings;
                Check(profile != stock && model != stock.settings, "isolated copy");
                Check(Equal(model, baseline, true), "unrelated VPP settings copied exactly");
                Check(model.longitudinalPeakSlip > 0 && model.longitudinalPeakSlip < baseline.longitudinalPeakSlip &&
                      model.lateralPeakSlip > 0 && model.lateralPeakSlip < baseline.lateralPeakSlip,
                      "earlier progressive response");
                Check(model.longitudinalLimitFriction > baseline.longitudinalLimitFriction &&
                      model.longitudinalLimitFriction < model.longitudinalPeakFriction &&
                      model.lateralLimitFriction > baseline.lateralLimitFriction &&
                      model.lateralLimitFriction < model.lateralPeakFriction, "wheelspin and sliding remain possible");
            }
            Check(Equal(stock.settings, baseline, false), "shared factory data unchanged");
            var order = new[] { MaterialLabel.Rock, MaterialLabel.Dirt, MaterialLabel.Gravel, MaterialLabel.DeepMud }
                .Select(l => WheelTraction.CreateProfile(stock, (int)l).settings).ToArray();
            for (int i = 1; i < order.Length; i++)
                Check(order[i].longitudinalPeakSlip > order[i-1].longitudinalPeakSlip &&
                      order[i].lateralPeakSlip > order[i-1].lateralPeakSlip, "terrain response ordering");
        }

        var original = Tire(1);
        var car = new VehicleBase(original, MaterialLabel.Rock, MaterialLabel.Rock, MaterialLabel.Ice, MaterialLabel.Mud);
        var tuning = new WheelTraction();
        tuning.Update(car);
        var applied = car.Models.ToArray();
        Check(car.Writes == 3 && applied[2] == original && applied[0] != applied[1], "mixed contacts and per-wheel state");
        for (int i = 0; i < 200; i++) tuning.Update(car);
        Check(car.Writes == 3 && car.Models.SequenceEqual(applied), "no stacking on repeat");
        car.initialized = false;
        tuning.Update(car);
        car.initialized = true;
        tuning.Update(car);
        Check(car.Writes == 3 && car.Models.SequenceEqual(applied), "no stacking after a transient vehicle suspension");
        car.wheelState[0].groundMaterial.Config.Label = MaterialLabel.Gravel;
        car.wheelState[1].grounded = false;
        car.wheelState[3].enabled = false;
        tuning.Update(car);
        Check(car.Models[0] != applied[0] && car.Models[1] == original && car.Models[3] == original, "grounding and changes");
        car.wheelState[0].groundMaterial.Config.Label = MaterialLabel.Rock;
        tuning.Update(car);
        Check(car.Models[0] == applied[0], "terrain switch reuses correct independent profile");
        var refit = Tire(2);
        car.Models[0] = refit;
        tuning.Update(car);
        Check(((TireFrictionStandard)car.Models[0]).settings.longitudinalPeakFriction == 1.3f, "adopt tire refit");
        var other = new VehicleBase(original, MaterialLabel.Grass, MaterialLabel.Snow);
        tuning.Update(other);
        Check(car.Models[0] == refit, "restore refit on car change");
        var external = new TireFrictionBase();
        other.Models[0] = external;
        tuning.Update(null);
        Check(other.Models[0] == external && other.Models[1] == original, "release preserves external models");
        tuning.Update(other);
        Check(other.Models[0] == external, "unsupported custom model remains untouched");
        tuning.Restore();
        Check(other.Models[1] == original, "deinitialization restores source");
        var unknown = Tire(1);
        Check(WheelTraction.CreateProfile(unknown, -1) == unknown, "unknown surface");
        unknown.settings.lateralPeakSlip = float.NaN;
        Check(WheelTraction.CreateProfile(unknown, (int)MaterialLabel.Rock) == unknown, "invalid curve");
        Console.WriteLine("PASS - {0} traction checks on all three tire definitions and 18 terrain labels", checks);
        return checks;
    }
}
