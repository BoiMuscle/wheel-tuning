# Live co-op wheel capture

This developer test measures the tires in the main game camera of a host and a joining player. Each player runs the game and renders both vehicles. The collector reads Unity transforms, the Wheel Tuning fit and native suspension data without changing game state. It activates only for an explicitly selected network role.

1. Use two game clients, each with MelonLoader and the Wheel Tuning build being tested. Match Tire Shop choices and versions. Build the diagnostic with a .NET 6 SDK against the generated interop assemblies on a licensed game installation.

   ```powershell
   $game = 'C:\Program Files (x86)\Steam\steamapps\common\over the hill'
   dotnet build tests/native/CoopWheelCapture -c Release "-p:GameDir=$game"
   Copy-Item tests/native/CoopWheelCapture/bin/Release/net6.0/CoopWheelCapture.dll (Join-Path $game Mods)
   ```

2. Place the test DLL in each client's `Mods` folder. Set the Steam launch option `--wheel-coop-capture-host` on the host and `--wheel-coop-capture-guest` on the joining machine. Enable mods in a private lobby. Spawn exactly two four-wheel vehicles. Keep both in the guest's view.
3. Set Wheel Tuning to **Stock** on both cars and park side by side on level ground. An automatic capture starts once the cars are still. To collect a synchronized sample, have both players press **F9** together. Remain parked for eight seconds. Collect each client's `WheelCapture-*.zip` from `UserData/Wheel Tuning Co-op Captures` and label them by role and setup.
4. Apply the tune under test on both cars. After their suspension settles, repeat the synchronized capture. Run the comparison with Python 3:

   ```sh
   python tests/native/CoopWheelCapture/compare.py --stock stock-host.zip stock-guest.zip --tuned tuned-host.zip tuned-guest.zip
   ```

The comparison matches each guest tire to the same car and wheel on the host using the Fusion tick. It reports the largest per-wheel 95th percentile chassis-relative height error and consecutive-frame step. The reversal metric measures an immediate change of direction, using the smaller of the two steps. A downward ray also measures the center's height above static ground on each machine. For the parked fixture the default limits are 10 mm of chassis-relative error, 5 mm per step, 10 mm per reversal and 15 mm of road-relative error. Use matching cars, simultaneous sampling and a settled host when interpreting those figures.

The CSV also records speed, network authority, fit, selected tire renderer, camera projection, native collider radius and contact data. `camera_begin` and `camera_end` come from the main game camera's render callbacks. `update` and `late` show earlier wheel positions for the same frame. A mesh index of -1 means only a wheel hub could be measured. Fusion can simulate either or both vehicles on the guest.

F9 also records moving vehicles for investigation. Movement over terrain changes tire height naturally. For visual evidence, the additional opt-in flag `--wheel-coop-capture-frames` saves up to 24 camera screenshots in a separate folder. Images include the visible game HUD and can affect frame timing. Use a separate capture without that flag for numerical comparisons.

After testing, remove the test DLL and launch options on both machines. The player installer does not include this collector.
