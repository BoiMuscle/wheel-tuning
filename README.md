# Wheel Tuning for over the hill

## Install or update on Windows

Open **Releases** and choose the release marked **Latest**. Download **Install-Wheel-Tuning.cmd**, close the game and double-click the file. Keep this script. Running it again installs the newest stable deployment. It finds your Steam installation, verifies the updater and release, and backs up an older mod before replacing it. For a private repository, each player needs repository read access and a GitHub CLI login on their PC.

Park on the mechanic’s blue tarp and press **1** to preview and apply wheel changes for free. Tire diameter goes up to **280%** of the fitted size. Wheelbase goes up to **172.5%** of the original span. Above 115%, the extra length extends behind the front axle. For co-op, update both PCs and enable **Allow Mods** in the lobby.

Use **Suspension travel** for rock crawling. The slider runs from **100%** (fitted travel) to **200%**. Increasing it lets a wheel reach farther down as the opposite wheel climbs a boulder. Choose **Apply for free** to drive with the new setting.

For more pulling power, adjust **Engine power** in the same menu. It runs from **100%** of the vehicle’s fitted engine to **200%**, in one-point steps. Choose **Apply for free** to save it for that vehicle model.

Press **3** on the top row while driving to toggle the **rock lights**. Small lamps near the wheels light the tires and the ground beside them. They start off when you switch vehicles.

Press **2** anywhere in the driving view to adjust tire traction from **100% to 200%**. Drag for an immediate change, press **Home** for normal grip, and press **2** again to close and save. [Player guide](work/WheelTuning/README.md) · [Traction measurements](work/WheelTuning/TRACTION.md)

## Develop on a branch

Start from the current `master` and create a short-lived branch for each change.

```powershell
git switch master
git pull --ff-only
git switch -c feature/my-change
```

For a multiplayer wheel rendering change, run a host and a joining game client and compare both cars in the guest’s gameplay camera. Capture them parked and driving, with the same fitted tires on both machines. The diagnostic records wheel heights, physical tire radii and camera frames. [Live co-op test instructions](tests/native/CoopWheelCapture/README.md)

Edit the mod under `work/WheelTuning` and its tests under `work/WheelTests`. For changes to the runtime mod or Windows installer, build a new numbered candidate on the Windows signing PC using its installed game and MelonLoader references. Run from the repository root.

```powershell
pwsh -NoProfile -File tools/Build-Candidate.ps1 -Version 1.4.1
```

The build records the source and binary hashes, and signs the candidate after testing. Commit the source, tests, build record and generated channel changes together. For changes limited to documentation or tests, use the existing signed candidate. Open a pull request into `master`. Pull requests run with read-only permissions on GitHub-hosted Windows runners. The required **Wheel Tuning regression** check covers the reviewed build record, handling and billing, co-op, installer, removal and updater behavior.

```powershell
git push -u origin HEAD
gh pr create --base master --fill
```

## How builds reach players

| Event | Result |
| --- | --- |
| Successful build on a development branch in this repository | A prerelease in **Releases**, tagged with the version and full commit SHA. Use its versioned Setup EXE to try that exact build. |
| Pull request into `master` | GitHub tests the proposed merge. Branch protection requires a current passing regression and a PR. |
| Merge of a new signed candidate into `master` | CI reruns on the merged commit and publishes the stable `vX.Y.Z` release with the installer, uninstaller, updater, signed bundle, manifest and player script. |

Your saved player script follows stable releases. The release page’s **Latest** link remains the same across versions. A failed check leaves the previous release available. [GitHub release links](https://docs.github.com/en/repositories/releasing-projects-on-github/linking-to-releases)

## Repository administration

After `master` exists, run `pwsh -File tools/Protect-Master.ps1 -Repository OWNER/REPO` with GitHub administrator access. The policy requires a PR and a passing regression. Its initial review count is zero so a solo maintainer can merge their own green PR. Teams can add required reviewers in the repository settings. GitHub’s plan determines whether protected branches are available in private repositories. [Protected branches](https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-protected-branches/about-protected-branches)

The native Unity build uses the game-equipped Windows machine. Hosted CI checks that its signed source record matches the current project and the DLL inside the installer, then exercises the exact release package in disposable fixtures. Game assets and private signing keys stay on the build PC. See the [publisher and key-rotation guide](work/WheelGitHub/README.md).
