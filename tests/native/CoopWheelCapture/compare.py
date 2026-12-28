"""Compare parked host and joining-client camera samples from the same lobby."""
import argparse
import bisect
import csv
import io
import math
import statistics
import sys
import zipfile
from collections import defaultdict


def quantile(values, fraction):
    values = sorted(values)
    return values[round((len(values) - 1) * fraction)]


def read_camera(path, expected_role):
    with zipfile.ZipFile(path) as archive:
        info = archive.read("summary.txt").decode("utf-8-sig").splitlines()
        if f"Mode {expected_role}" not in info or "Outcome complete" not in info:
            raise ValueError(f"{path} is incomplete or has the wrong network role")
        camera = defaultdict(list)
        with io.TextIOWrapper(archive.open("wheels.csv"), encoding="utf-8-sig", newline="") as stream:
            for row in csv.DictReader(stream):
                if row["phase"] == "camera_end":
                    if int(row["mesh"]) < 0:
                        raise ValueError(f"{path} captured a wheel hub without a visible tire mesh")
                    camera[(row["car"], int(row["wheel"]))].append(row)
    expected = {(name, wheel) for name in ("local", "remote1") for wheel in range(4)}
    if set(camera) != expected:
        raise ValueError(f"{path} needs the main game camera, two vehicles, and four wheels on each")
    return camera


def has_tune(row):
    return any(abs(float(row[name]) - default) > 0.001 for name, default in
               (("diameter", 1), ("width", 1), ("track", 1), ("wheelbase", 1),
                ("lift_m", 0), ("travel", 1)))


def compare_wheel(donor, guest):
    ordered = sorted(donor, key=lambda r: int(r["tick"]))
    ticks = [int(r["tick"]) for r in ordered]
    y = [1000 * float(r["mesh_y"]) for r in ordered]
    errors = []
    ground_errors = []
    times = []
    steps = []
    previous = None
    for r in guest:
        tick = int(r["snapshot_tick"])
        i = bisect.bisect_right(ticks, tick)
        if not 0 < i < len(ticks):
            continue
        fraction = (tick - ticks[i - 1]) / (ticks[i] - ticks[i - 1])
        reference = y[i - 1] + fraction * (y[i] - y[i - 1])
        current = 1000 * float(r["mesh_y"])
        errors.append(abs(current - reference))
        if "static_ground_y" in r and "static_ground_y" in ordered[i - 1]:
            def wheel_above_ground(row):
                return 1000 * (float(row["wheel_world_y"]) - float(row["static_ground_y"]))
            start = wheel_above_ground(ordered[i - 1])
            finish = wheel_above_ground(ordered[i])
            clear_error = abs(wheel_above_ground(r) - (start + fraction * (finish - start)))
            if math.isfinite(clear_error):
                ground_errors.append(clear_error)
        if previous is not None:
            steps.append(current - previous)
        previous = current
        times.append(float(r["t_sec"]))
    if len(times) < 40 or max(times) - min(times) < 3 or not all(map(math.isfinite, errors)):
        raise ValueError("Need at least 40 matching frames and three seconds of simultaneous capture")
    reversals = [min(abs(a), abs(b)) for a, b in zip(steps, steps[1:]) if a * b < 0]
    ground_error = quantile(ground_errors, .95) if len(ground_errors) >= .75 * len(errors) else math.nan
    return quantile(errors, .95), quantile(list(map(abs, steps)), .95), max(reversals, default=0), ground_error


def compare_run(name, host_path, guest_path, limits):
    host = read_camera(host_path, "multiplayer-host-reference")
    guest = read_camera(guest_path, "joined-multiplayer-guest")
    passed = True
    for guest_role, host_role in (("local", "remote1"), ("remote1", "local")):
        wheels = []
        for index in range(4):
            source = host[(host_role, index)]
            target = guest[(guest_role, index)]
            if statistics.median(float(r["speed_mps"]) for r in source) >= .15:
                raise ValueError(f"{host_path} needs both vehicles parked")
            if any(has_tune(r) != (name == "tuned") for r in source + target):
                raise ValueError(f"{name}: select matching applied setups on both vehicles and let them settle")
            wheels.append(compare_wheel(source, target))
        error, step, reversal = (max(w[i] for w in wheels) for i in range(3))
        ground = max(w[3] for w in wheels) if all(math.isfinite(w[3]) for w in wheels) else math.nan
        if not math.isfinite(ground) and not limits.allow_legacy_relative:
            raise ValueError("No consistent road surface in the capture. Park off raised scenery and sample again")
        ok = error <= limits.error_mm and step <= limits.step_mm and reversal <= limits.reversal_mm
        if math.isfinite(ground):
            ok &= ground <= limits.ground_mm
        passed &= ok
        road = f"{ground:.2f} mm" if math.isfinite(ground) else "unavailable (legacy report)"
        print(f"{name:5} guest {guest_role:7} {'PASS' if ok else 'FAIL'}  "
              f"host error P95 {error:.2f} mm   step P95 {step:.2f} mm   "
              f"largest reversal {reversal:.2f} mm   road-relative error P95 {road}")
    return passed


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--stock", nargs=2, required=True, metavar=("HOST_ZIP", "GUEST_ZIP"))
    parser.add_argument("--tuned", nargs=2, required=True, metavar=("HOST_ZIP", "GUEST_ZIP"))
    parser.add_argument("--error-mm", type=float, default=10)
    parser.add_argument("--step-mm", type=float, default=5)
    parser.add_argument("--reversal-mm", type=float, default=10)
    parser.add_argument("--ground-mm", type=float, default=15)
    parser.add_argument("--allow-legacy-relative", action="store_true",
                        help="Allow reports from an older diagnostic that omitted ground samples")
    opts = parser.parse_args()
    try:
        stock = compare_run("stock", *opts.stock, opts)
        tuned = compare_run("tuned", *opts.tuned, opts)
    except (OSError, ValueError, KeyError, zipfile.BadZipFile) as problem:
        print(f"Incomplete test: {problem}", file=sys.stderr)
        return 2
    return 0 if stock and tuned else 1


if __name__ == "__main__":
    sys.exit(main())
