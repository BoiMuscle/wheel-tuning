# Publish and update Wheel Tuning

## Players

Use the publisher’s trusted **Install-Wheel-Tuning.cmd** from the release page when available. Close the game first. Run that same launcher whenever you want the latest stable release. It checks the updater’s SHA-256, passes the repository name and asks the updater to install the latest version. If the game folder is missing, choose it in the window.

You can also run **Wheel-Tuning-Update.exe** directly. Paste the GitHub project URL or `owner/repository`, check the Steam game folder and click **Install or update**. The app remembers your choice after a successful installation. Public releases require no GitHub account. For a private repository, first obtain access, install GitHub CLI, run `gh auth login` and select the private repository checkbox.

For a manual transfer, download **Wheel-Tuning-Latest.zip** from the release page. Select **Open ZIP** in the updater, choose that ZIP and click **Install or update**. The app checks the release signature, sizes and SHA-256 hashes before using the setup program’s installation code. The ZIP contains the signed record and both Windows tools. The mod-only ZIP is a different format.

The updater stores preferences, the last successful release record and a copy of the uninstaller in its channel folder under `%LOCALAPPDATA%\Wheel Tuning`. A release older than the local record or installed version is refused. Reinstalling a matching release can repair missing files. Updates run only on request. No background updater is installed.

## Publishing from the signing PC

1. Use a trusted clone of the project with its GitHub Actions workflow, a protected `master` branch and a GitHub.com remote named `origin`. Sign in to Git and GitHub CLI. For a source change, push a reviewed `feature/*` or `release/*` branch with the updated source and candidate record first. Resolve any uncommitted or unsynced changes.
2. Build and test the versioned **Setup** and **Uninstall** EXEs for a new version. Keep them in a local outputs folder. Confirm that the version shown in the publisher is the one you tested. Only select a folder you control. Signing authorizes the setup code to run on players’ computers.
3. Open **Wheel-Tuning-Publish.exe**. Select your local outputs and the GitHub project folder. Check the displayed destination and click **Publish**. It signs the highest versioned setup and its matching uninstaller with the current Windows user’s key. On a synced master checkout, it creates a `release/<version>` branch. On a synced feature or release branch, it adds a dedicated commit there. Only the three files under `channel` are committed.
4. Review the pull request into master. If GitHub CLI cannot open it, the publisher opens the comparison page so you can finish it. Required checks must pass before merge. The release workflow is responsible for publishing the version tag and assets. Check its result before telling players the release is live.

The signed `HEAD.txt` identifies one release. `Wheel-Tuning-Latest.zip` contains the same record, the installer and the uninstaller. `Wheel-Tuning-Update.exe` is the pinned player app. GitHub’s [latest release URL](https://docs.github.com/en/repositories/releasing-projects-on-github/linking-to-releases) follows the latest published stable release. For private downloads, the updater uses [GitHub CLI](https://cli.github.com/manual/gh_release_download) with its existing sign-in.

## Building the tools

Use PowerShell 7 on Windows x64 with .NET Framework 4.8 and Git for Windows. Run the following from the project root. In a repository clone, use the approved updater under `channel` if it is absent from `outputs`.

```powershell
.\work\WheelGitHub\Build.ps1 -ApprovedUpdater .\outputs\Wheel-Tuning-Update.exe
.\work\WheelGitHub\Test-Channel.ps1 -Outputs .\outputs
```

The script embeds the already approved updater in the new publisher, so an ordinary compiler timestamp change cannot break the channel. Omit `-ApprovedUpdater` only when intentionally building a new updater for review. Recheck its digest before updating both pins. The tests use an ephemeral key, disposable game files and a local bare Git repository. Add `-Previous` with a directory containing both 1.3.0 EXEs to exercise a real upgrade fixture. The generated `qa-*` directories belong outside version control.

## Publisher PC replacement

The signing key is a nonexportable RSA-3072 key in the original Windows user’s cryptographic store. The project contains only the public key. Copying the publisher EXE to another machine does not transfer signing authority.

To move publishing to a new PC, use a fresh project copy and a new release channel. Preserve the old public key, updater and releases. In the fresh copy, move the old `work/WheelGitHub/release-public.xml` aside, then run `New-Key.ps1` in that folder and rebuild both tools. Review and pin the new updater and public key in the project and workflow. Use `Stage.ps1 -Outputs <tested-output-directory> -Channel <empty-channel-directory>` for the first local commit. Distribute the new trusted launcher or updater directly to players. Existing updaters will reject releases signed with a different key.
