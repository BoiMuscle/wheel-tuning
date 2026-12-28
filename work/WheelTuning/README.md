# Wheel Tuning 1.9.2 for over the hill

Park on the **large blue tarp outside the mechanic’s shop**. Center your vehicle on the tarp and stay in the driving view. If you’re already inside the mechanic’s menu, exit it first.

When **Wheel tuning [1]** appears in the upper right, press **1** on the top row. You can also click the button when the cursor is visible.

Drag the size and ride-height sliders to preview them on your vehicle. Only you see the preview. Suspension travel and engine power take effect when you apply the setup.

Choose **Apply for free** or press **Ctrl+F10** to save and install the whole setup, even with zero Pebbles. The preview is immediate. When you apply a larger tire or a lift, the truck rises over a few seconds so its suspension can settle. Press **1** or choose **Discard** to cancel a preview.

| Slider | Range | What changes |
| --- | --- | --- |
| Tire diameter | 100–280% | Rolling radius and diameter relative to the fitted tire |
| Tire width | 100–160% | Width of each individual tire |
| Wheelbase | 100–172.5% | Distance between the front and rear axles. Above 115%, the front stays in place and extra length extends rearward |
| Ride height | +0 to +30 cm | Chassis height above the fitted suspension |
| Track width | 100–200% | Distance between the left and right wheel centers on each axle |
| Suspension travel | 100–200% | Available wheel movement from full compression to full extension. Extra travel lets the wheel drop farther into a dip |
| Engine power | 100–200% | Engine output relative to the fitted engine. Increase it to pull harder under throttle |

The starting values of 100% and +0 cm use your fitted tires and suspension, including tires installed with Tire Shop. At 200% track width, the wheel centers on each axle are twice as far apart. Each side moves out equally. Tire width controls the width of the rubber separately. Wide setups can extend beyond the fenders.

For boulders, raise **Suspension travel**. The range display lets you compare the setting with stock while parked. Choose **Apply for free**, then ease one wheel up a rock to see how far the opposite wheel can follow the ground. Use **Ride height** when you also want more chassis clearance.

For example, the Burro we tested had 61 cm of fitted travel. At 200% it had 122 cm of total travel, kept its 36.6 cm of upward travel and gained 61 cm of downward reach.

**Engine power** scales the fitted engine’s torque and power. On the Burro we tested at full throttle and 3,000 RPM, 100% produced 207 Nm and 200% produced 414 Nm. Gearing and available tire grip still affect acceleration. To restore just the engine, set this slider to 100% and choose **Apply for free**. The **Stock** button previews a reset of every slider in this menu.

## Tire grip

Press **2** on the top row while driving, anywhere on the map. Drag the tire traction slider or use **Left/Right** to adjust it one percentage point at a time. **Home** returns to 100%. The change takes effect as you move the slider, including while driving. Press **2** again to close. This setting is free. Closing the panel saves your choice for the vehicles you drive on this PC.

At **100%**, the fitted tires use the existing Wheel Tuning handling. **200%** doubles the forward and sideways friction coefficients on supported tires and surfaces. Mud, snow, weather, chains and tire upgrades still matter. Each driver chooses their own grip. For co-op traction, use matching versions and enable **Allow Mods** on the host. See [traction measurements](TRACTION.md) for the baseline handling.

## Controls

Press **3** on the top row in driving view to switch the **rock lights** on or off anywhere on the map. The lights illuminate each wheel and the ground close to it. They work independently of the headlights and start off on a new vehicle. In co-op, update the host and each driver’s copy to see one another’s lights.

- Drag a slider, or select one with **Up/Down** and adjust it with **Left/Right**. Wheelbase moves in half-percentage-point steps, ride height in centimetres, and the other sliders in whole percentage points.
- Leaving the tarp, switching vehicles or entering the mechanic’s menu cancels a pending change.
- Press **Home** or click **Stock** to preview the starting values. Choose **Apply for free** to save the reset.

## Install or update

This Windows Steam build targets **27598189** with MelonLoader **0.7.3** and the **.NET 6 x64** runtime.

Close the game. Run **Wheel-Tuning-1.9.2-Setup.exe**, check the detected game folder and choose **Install**. The installer can update a previous copy, add MelonLoader and supply its runtime. Start the game through Steam. The first launch can take longer while the loader prepares its libraries.

If the publisher shared **Wheel-Tuning-Update.exe**, you can use that instead. Enter the GitHub project URL, check the game folder and choose **Install or update**. Use the same button for future releases. **Open ZIP** accepts the signed `Wheel-Tuning-Latest.zip` download. The manual mod ZIP has a different format.

For manual installation with MelonLoader already set up, open **Manage → Browse local files** in Steam. Copy `Mods/WheelTuning.dll` from the release ZIP to the game’s `Mods` folder. Replace the older DLL so only one copy remains. Tire Shop can stay installed.

To remove the mod, close the game and run **Wheel-Tuning-1.9.2-Uninstall.exe**. Clear the saved setups checkbox if you want to keep your settings. Keep the loader if another mod needs it. You can also remove just `Mods/WheelTuning.dll` manually.

## Co-op

Use **1.9.2** on the host and each guest for the full range. The host must enable **Allow Mods** when creating the lobby. Guests wait for host confirmation before the panel becomes available. The host shares applied setups with participating drivers, including people who join later. Drafts stay local.

If the tires look steady on the host but bounce on a guest’s screen, close the game and run the Wheel Tuning updater on **both PCs** before rejoining. The host now shares the fitted tire radius and wheel height for each corner. The guest uses those measurements when driving their own car and when watching other drivers. This also covers tires enlarged with Tire Shop.

Engine tuning requires a compatible host and driver. An older host or driver uses fitted engine power for that driver’s vehicle. Hosts from before suspension tuning also use stock travel for the session. Versions that predate extended fitment limit tire diameter to 140% and wheelbase to 115%. Your full setup is saved for solo driving and updated lobbies. Use matching vehicle and tire mods on each machine for consistent dimensions.

## Saved setups

Setups are saved per vehicle model and game save under `UserData/WheelTuning`. Existing `presets-v3-*.json` files carry forward, including settings you previously bought with Pebbles. New sliders start at 100% in earlier setups. Keep the entire directory with your game save when making backups.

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
