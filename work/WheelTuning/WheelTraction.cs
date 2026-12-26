using System;
using Il2Cpp;
using Il2CppVehiclePhysics;
using MelonLoader;

namespace WheelTuning;

// One instance follows the authorized local vehicle, independently of the
// mechanic and its visual preview. Ground grip (including wetness, tire tiers,
// Tire Shop compounds and chains) stays under the game's control.
internal sealed class WheelTraction
{
    private enum Surface { Stock, Firm, Packed, Loose, Soft }
    private static Surface Classify(int label) => (MaterialLabel)label switch
    {
        MaterialLabel.Rock or MaterialLabel.Bricks or MaterialLabel.WoodPlank => Surface.Firm,
        MaterialLabel.Dirt or MaterialLabel.Grass or MaterialLabel.WoodTrunk => Surface.Packed,
        MaterialLabel.Gravel or MaterialLabel.LooseRock or MaterialLabel.Sand or
            MaterialLabel.ShallowSnow => Surface.Loose,
        MaterialLabel.Mud or MaterialLabel.DeepMud or MaterialLabel.DeepSand or
            MaterialLabel.Snow or MaterialLabel.DeepSnow => Surface.Soft,
        // Preserve loss of traction in water, quicksand and on ice. Future
        // terrain labels and unrecognized combinations also stay untouched.
        _ => Surface.Stock
    };

    // Keep each fitted tire's peak coefficient. Bring the response in earlier
    // on firm ground, and let tread develop more slip in deformable terrain.
    // A spinning tire still loses grip, but recovers part of the stock drop.
    // Coefficients are game tuning choices, not measured rubber properties.
    internal static TireFrictionStandard CreateProfile(TireFrictionStandard source, int label)
    {
        var group = Classify(label);
        var s = source?.settings;
        if (s == null || group == Surface.Stock ||
            !Valid(s.longitudinalPeakSlip, s.longitudinalLimitSlip, s.longitudinalPeakFriction, s.longitudinalLimitFriction) ||
            !Valid(s.lateralPeakSlip, s.lateralLimitSlip, s.lateralPeakFriction, s.lateralLimitFriction)) return source;
        var (slip, angle, recover, side) = group switch
        {
            Surface.Firm   => (.62f, .64f, .34f, .27f),
            Surface.Packed => (.74f, .74f, .38f, .30f),
            Surface.Loose  => (.85f, .83f, .42f, .33f),
            _              => (.96f, .92f, .28f, .20f)
        };
        // Preserve the standard VPP model, its combined-slip envelope, load
        // sensitivity, low-speed adhesion, rolling resistance and curve shape.
        // The source settings can be shared by every wheel on several cars.
        var copy = new TireFrictionStandard.Settings {
            longitudinalPeakSlip = s.longitudinalPeakSlip * slip,
            longitudinalLimitSlip = s.longitudinalLimitSlip,
            longitudinalPeakFriction = s.longitudinalPeakFriction,
            longitudinalLimitFriction = s.longitudinalLimitFriction +
                recover * (s.longitudinalPeakFriction - s.longitudinalLimitFriction),
            longitudinalA = s.longitudinalA, longitudinalB = s.longitudinalB, longitudinalC = s.longitudinalC,
            lateralPeakSlip = s.lateralPeakSlip * angle,
            lateralLimitSlip = s.lateralLimitSlip,
            lateralPeakFriction = s.lateralPeakFriction,
            lateralLimitFriction = s.lateralLimitFriction +
                side * (s.lateralPeakFriction - s.lateralLimitFriction),
            lateralA = s.lateralA, lateralB = s.lateralB, lateralC = s.lateralC,
            combinationShapeFactor = s.combinationShapeFactor, nominalLoad = s.nominalLoad,
            longitudinalLoadSensMin = s.longitudinalLoadSensMin, longitudinalLoadSensMax = s.longitudinalLoadSensMax,
            longitudinalZeroLoadPeak = s.longitudinalZeroLoadPeak, longitudinalLoadSensOnly = s.longitudinalLoadSensOnly,
            lateralLoadSensMin = s.lateralLoadSensMin, lateralLoadSensMax = s.lateralLoadSensMax,
            lateralZeroLoadPeak = s.lateralZeroLoadPeak,
            maxAdherentVelocity = s.maxAdherentVelocity, zeroVSlipVelocity = s.zeroVSlipVelocity,
            rollingResistance = s.rollingResistance, version = s.version
        };
        return new TireFrictionStandard { settings = copy };
    }

    private static bool Valid(float peakSlip, float limitSlip, float peak, float limit) =>
        peakSlip > 0 && limitSlip > peakSlip && float.IsFinite(limitSlip) &&
        limit >= 0 && peak >= limit && peak > 0 && float.IsFinite(peak);

    private sealed class Corner
    {
        internal TireFrictionStandard Original, Applied;
        internal IntPtr Settings;
        // Profiles carry transient per-contact slip data. Never share one
        // between wheels even when the factory tire definition is shared.
        internal readonly TireFrictionStandard[] Profiles = new TireFrictionStandard[5];
    }

    private VehicleBase vehicle;
    private Corner[] corners;
    private bool warned;

    internal void Update(VehicleBase owner)
    {
        try
        {
            if (owner != vehicle || !owner) Restore();
            // VPP may briefly suspend an existing vehicle and retain the same
            // solver models. Keep the original references until it resumes.
            if (!owner || !owner.initialized) return;
            var states = owner.wheelState;
            if (states == null || states.Length == 0 || owner.wheelCount != states.Length) return;
            if (corners == null || corners.Length != states.Length)
            {
                Restore();
                vehicle = owner;
                corners = new Corner[states.Length];
            }
            for (int i = 0; i < states.Length; i++)
            {
                var state = states[i];
                var ground = state != null && state.enabled && state.grounded ? state.groundMaterial?.Config : null;
                int label = ground ? (int)ground.Label : 0;
                var group = Classify(label);
                var corner = corners[i];
                if (corner == null && group == Surface.Stock) continue;
                var live = owner.GetWheelTireFriction(i);
                if (live == null) { corners[i] = null; continue; }
                if (corner != null && live.Pointer != corner.Original.Pointer &&
                    live.Pointer != corner.Applied?.Pointer)
                {
                    // The game or another mod fitted a fresh tire. Adopt it
                    // without restoring an obsolete model over the new one.
                    corner = corners[i] = null;
                }
                if (corner == null)
                {
                    if (group == Surface.Stock) continue;
                    var original = live.TryCast<TireFrictionStandard>();
                    if (original?.settings == null) continue;
                    corner = corners[i] = new Corner { Original = original, Settings = original.settings.Pointer };
                }
                if (corner.Original.settings?.Pointer != corner.Settings)
                {
                    Array.Clear(corner.Profiles);
                    corner.Settings = corner.Original.settings?.Pointer ?? IntPtr.Zero;
                }
                var next = group == Surface.Stock ? corner.Original :
                    corner.Profiles[(int)group] ??= CreateProfile(corner.Original, label);
                if (live.Pointer != next.Pointer) owner.SetWheelTireFriction(i, next);
                corner.Applied = next;
            }
        }
        catch (Exception e)
        {
            Restore();
            if (!warned) MelonLogger.Warning("[WheelTraction] Kept fitted tire model: " + e.Message);
            warned = true;
        }
    }

    internal void Restore()
    {
        if (corners != null && vehicle && vehicle.initialized)
        {
            for (int i = 0; i < corners.Length && i < vehicle.wheelCount; i++)
            {
                var corner = corners[i];
                if (corner?.Applied == null || corner.Applied.Pointer == corner.Original.Pointer) continue;
                try
                {
                    if (vehicle.GetWheelTireFriction(i)?.Pointer == corner.Applied.Pointer)
                        vehicle.SetWheelTireFriction(i, corner.Original);
                }
                catch (Exception e) { MelonLogger.Warning("[WheelTraction] Restore: " + e.Message); }
            }
        }
        vehicle = null;
        corners = null;
    }
}
