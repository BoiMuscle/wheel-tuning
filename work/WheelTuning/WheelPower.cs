using System;
using Il2CppVehiclePhysics;
using MelonLoader;

namespace WheelTuning;

// One instance per input-owning or state-authoritative vehicle. Only the
// engine block's settings reference is changed. The controller and shared
// engine tier stay fitted, as do all throttle and drivetrain inputs.
internal sealed class WheelPower
{
    private VehicleBase vehicle;
    private VPVehicleController controller;
    private Engine engine;
    private Engine.Settings fitted, applied;
    private EnginePower snapshot;
    private int activePercent;
    private bool followsController, warned;

    private static bool Same(Engine.Settings a, Engine.Settings b) =>
        a != null && b != null && a.Pointer == b.Pointer;

    internal void Update(VehicleBase owner, int percent)
    {
        try
        {
            if (!owner || !owner.initialized || percent <= 100)
            {
                Restore();
                return;
            }
            if (owner != vehicle || !controller)
            {
                if (!Restore()) return;
                controller = owner.TryCast<VPVehicleController>();
                if (!controller) return;
                vehicle = owner;
            }
            var block = controller.m_engine;
            var live = block?.settings;
            if (live == null)
            {
                Restore();
                return;
            }
            if (engine == null || engine.Pointer != block.Pointer || !Same(live, applied))
            {
                // The game can replace the engine, or just its settings.
                // Release our previous block without replacing a newer fit.
                bool inherited = Same(live, applied);
                Release();
                engine = block;
                fitted = inherited ? block.settings : live;
                followsController = Same(fitted, controller.engine);
            }

            // The game's tier apply/remove callbacks edit controller.engine
            // in place even when the running engine uses our private copy.
            var configured = controller.engine;
            if (followsController && configured != null && !Same(configured, applied)) fitted = configured;
            var current = EnginePower.Read(fitted);
            percent = Math.Min(percent, 200);
            if (activePercent == percent && current == snapshot) return;
            if (!current.TryScale(percent, out var tuned))
            {
                Restore();
                return;
            }
            applied ??= new Engine.Settings();
            tuned.Write(applied);
            if (!Same(live, applied)) block.settings = applied;
            snapshot = current;
            activePercent = percent;
        }
        catch (Exception ex)
        {
            Restore();
            Warn(ex);
        }
    }

    private void Release()
    {
        if (applied != null)
        {
            // A replacement block can inherit the same settings reference.
            // Only detach copies we still own, including on authority loss.
            var current = controller ? controller.m_engine : null;
            if (current != null && Same(current.settings, applied))
            {
                var source = followsController ? controller.engine : null;
                current.settings = source == null || Same(source, applied) ? fitted : source;
            }
            if (engine != null && current?.Pointer != engine.Pointer && Same(engine.settings, applied))
                engine.settings = fitted;
        }
        Forget();
    }

    private void Forget()
    {
        engine = null;
        fitted = applied = null;
        followsController = false;
        activePercent = 0;
    }

    internal bool Restore()
    {
        try { Release(); }
        catch (Exception ex)
        {
            // Keep ownership on a live vehicle so cleanup can retry the
            // same reference swap rather than rebasing onto our own copy.
            if (vehicle && controller) { Warn(ex); return false; }
            Forget();
        }
        vehicle = null;
        controller = null;
        return true;
    }

    private void Warn(Exception ex)
    {
        if (warned) return;
        warned = true;
        MelonLogger.Warning($"Engine power adjustment unavailable: {ex.Message}");
    }
}
