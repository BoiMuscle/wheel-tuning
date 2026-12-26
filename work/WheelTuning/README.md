# Wheel Tuning 1.5.0 for over the hill

Park on the **large blue tarp outside the mechanic’s shop**. Center your vehicle on the tarp and stay in the driving view. If you’re already inside the mechanic’s menu, exit it first.

When **Wheel tuning [1]** appears in the upper right, press **1** on the top row. You can also click the button when the cursor is visible.

**Try the sliders for free.** Your vehicle shows each change as you move a slider. Only you see the preview. Your driving physics, paid setup and Pebble balance stay unchanged while you preview.

Choose **Apply** or press **Ctrl+F10** to install the whole setup for **50 Pebbles**. Press **1** or choose **Discard** to restore the fitted setup at no charge.

| Slider | Range | What changes |
| --- | --- | --- |
| Tire diameter | 100–140% | Rolling radius and wheel diameter |
| Tire width | 100–160% | Width of each individual tire |
| Wheelbase | 100–115% | Distance from the front axle to the rear axle |
| Ride height | +0 to +30 cm | Chassis height above the fitted suspension |
| Track width | 100–200% | Distance between the left and right wheel centers on each axle |

The starting values of 100% and +0 cm use your fitted tires and suspension, including tires installed with Tire Shop. At 200% track width, the wheel centers on each axle are twice as far apart. Each side moves out equally. Tire width controls the width of the rubber separately. Wide setups can extend beyond the fenders.

## Tire grip

Press **2** on the top row while driving, anywhere on the map. Drag the tire traction slider or use **Left/Right** to adjust it one percentage point at a time. **Home** returns to 100%. The change takes effect as you move the slider, including while driving. Press **2** again to close. This setting is free. Closing the panel saves your choice for the vehicles you drive on this PC.

At **100%**, the fitted tires use the existing Wheel Tuning handling. **200%** doubles the forward and sideways friction coefficients on supported tires and surfaces. Mud, snow, weather, chains and tire upgrades still matter. Each driver chooses their own grip. For co-op traction, use matching versions and enable **Allow Mods** on the host. See [traction measurements](TRACTION.md) for the baseline handling.

## Controls

- Drag a slider, or select one with **Up/Down** and adjust it with **Left/Right**. Each step is one percentage point or one centimetre.
- Leaving the tarp, switching vehicles or entering the mechanic’s menu cancels a pending change.
- Press **Home** or click **Stock** to preview the starting values. Installing the reset costs 50 Pebbles. Apply is enabled only when the setup has changed and you have enough Pebbles.

## Install or update

This Windows Steam build targets **27598189** with MelonLoader **0.7.3** and the **.NET 6 x64** runtime.

Close the game. Run **Wheel-Tuning-1.5.0-Setup.exe**, check the detected game folder and choose **Install**. The installer can update a previous copy, add MelonLoader and supply its runtime. Start the game through Steam. The first launch can take longer while the loader prepares its libraries.

If the publisher shared **Wheel-Tuning-Update.exe**, you can use that instead. Enter the GitHub project URL, check the game folder and choose **Install or update**. Use the same button for future releases. **Open ZIP** accepts the signed `Wheel-Tuning-Latest.zip` download. The manual mod ZIP has a different format.

For manual installation with MelonLoader already set up, open **Manage → Browse local files** in Steam. Copy `Mods/WheelTuning.dll` from the release ZIP to the game’s `Mods` folder. Replace the older DLL so only one copy remains. Tire Shop can stay installed.

To remove the mod, close the game and run **Wheel-Tuning-1.5.0-Uninstall.exe**. Clear the saved setups checkbox if you want to keep paid setups. Keep the loader if another mod needs it. You can also remove just `Mods/WheelTuning.dll` manually.

## Co-op

Use **1.5.0** on the host and each guest for the same features. The host must enable **Allow Mods** when creating the lobby. Guests wait for host confirmation before the panel becomes available. Each driver pays from their own inventory. The host shares installed setups with participating drivers, including people who join later. Drafts stay local.

Installed wheel dimensions remain compatible with peers using the same wheel protocol introduced in 1.3.0. A guest can use the traction slider once a compatible host acknowledges their vehicle. Use matching vehicle and tire mods on each machine for consistent dimensions.

## Saved setups

Purchases are saved per vehicle model and game save under `UserData/WheelTuning`. Version 1.5.0 keeps the `presets-v3-*.json` files from 1.2.0 and 1.3.0, including paid track settings. Keep the entire directory with your game save when making backups.

If you still have the earlier global `presets.json`, the first active save imports it once at no charge. Values below stock become 100%, existing lift carries over, and track starts at 100%. Other saves and recreated slots have their own setups.

## Build from source

Install a .NET 6 SDK or newer with .NET 6 targeting support. Start the game with MelonLoader once to generate the interop assemblies. From the archive’s root, run the following with your game directory.

```powershell
$mod = (Resolve-Path .\WheelTuning).Path
$game = (Resolve-Path -LiteralPath (Read-Host 'Game folder')).Path
dotnet build WheelTuning/WheelTuning.csproj -c Release "-p:GameDir=$game" "-p:PathMap=$mod=/_/WheelTuning"
dotnet run --project WheelTests -c Release
```

The mod builds to `WheelTuning/bin/Release/net6.0/WheelTuning.dll`.
