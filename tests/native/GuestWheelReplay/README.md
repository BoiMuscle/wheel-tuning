# Native guest wheel replay

This optional MelonLoader test uses a licensed local installation of *over the hill*. It records 120 native Fusion wheel snapshots from a parked, tuned vehicle in single player. It replays the same frames against Wheel Tuning's remote-observer and input-prediction paths, and measures all four tires against the recorded host. A live two-player lobby exercises additional timing and network conditions.

## Running the test

1. Use a disposable local game profile with a four-wheel Burro. Select the default Wheel Tuning preset for that vehicle. Tire Shop fitments can stay installed.
2. Build the test with the .NET 6 SDK. Set `GameDir` to your MelonLoader-enabled game installation.

   ```powershell
   $game = 'C:\Program Files (x86)\Steam\steamapps\common\over the hill'
   dotnet build tests/native/GuestWheelReplay/GuestWheelReplay.csproj -c Release "-p:GameDir=$game"
   Copy-Item 'tests/native/GuestWheelReplay/bin/Release/net6.0/GuestWheelReplay.dll' (Join-Path $game 'Mods')
   ```

3. Add `--wheel-guest-replay` to the Steam launch options. Enter a single-player driving session, park on level ground and release the controls. The test starts after the vehicle stands still for three seconds. Leave it parked until both results appear.
4. Read the `Guest Wheel Replay Test` messages in `MelonLoader/Latest.log`. Both roles should report `PASS`. The test allows a 10 mm tire-center error, a 3 mm size error and a 0.01 mm direct solver-radius write. It logs the largest error in each category.
5. Remove the launch option and the test DLL after exiting the game. The test keeps its snapshots in memory. Wheel Tuning's installer and published releases omit this test DLL.
