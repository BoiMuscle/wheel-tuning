# Uninstall Wheel Tuning

Close *over the hill*, then run the versioned Uninstall EXE from the release. The uninstaller finds the Windows Steam game folder. If needed, choose **Browse** and select `over the hill.exe`.

- **Uninstall** removes Wheel Tuning from the game and deletes matching mod backups created by the Wheel Tuning installer.
- **Delete all saved wheel setups and the tire traction setting** is selected by default. Clear it to keep your settings for a later reinstall.
- **Also remove MelonLoader 0.7.3 and its game-local runtime** is optional. Select it for a complete cleanup when Wheel Tuning is the only mod. The uninstaller checks for other mods and explains when the loader is shared. For example, Tire Shop needs MelonLoader to keep working.

Review the file count, then click **Uninstall**. After closing the uninstaller, you can delete the downloaded EXE. Game saves and Pebble balances stay in the game.

## Build and test on Windows

The uninstaller uses .NET Framework and the checked-in catalog of official loader and runtime files. From the project root, run:

```powershell
& .\work\WheelUninstall\Build.ps1
$version = (Get-Content .\channel\HEAD.txt)[1]
& .\work\WheelUninstall\TestUninstall.ps1 -Exe ".\work\WheelUninstall\build\Wheel-Tuning-$version-Uninstall.exe" -Setup ".\outputs\Wheel-Tuning-$version-Setup.exe"
```

The tests use disposable game folders. To regenerate the catalog from the original dependency ZIPs, run `work\WheelUninstall\Update-FileCatalog.ps1` once the two ZIPs are present in `work\WheelSetup\payload`.
