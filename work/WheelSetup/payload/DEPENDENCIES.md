# Wheel Tuning Setup dependency records

The installer embeds two unchanged archives. Each archive retains the publisher’s license files and third-party notices. The setup program compares each extracted resource’s SHA-256 digest with the value in `Dependencies.cs` before installation.

## MelonLoader 0.7.3 for Windows x64

- [Publisher release](https://github.com/LavaGang/MelonLoader/releases/tag/v0.7.3)
- [Original archive](https://github.com/LavaGang/MelonLoader/releases/download/v0.7.3/MelonLoader.x64.zip)
- The [GitHub release asset metadata](https://api.github.com/repos/LavaGang/MelonLoader/releases/tags/v0.7.3) reports 20,155,622 bytes and SHA-256 `5b2b2f3d1cd42b59ec886c5bdc2663edae87a0097a4f4a8f58c0965a99dda416`.
- The archive contains `MelonLoader/Documentation/LICENSE.md` and `MelonLoader/Documentation/NOTICE.txt`. The accompanying README identifies licenses for additional components.

## Microsoft .NET Runtime 6.0.36 for Windows x64

- [Original archive](https://builds.dotnet.microsoft.com/dotnet/Runtime/6.0.36/dotnet-runtime-6.0.36-win-x64.zip), stored as `dotnet-runtime-win-x64.zip`
- The [Microsoft .NET 6 release metadata](https://builds.dotnet.microsoft.com/dotnet/release-metadata/6.0/releases.json) lists SHA-512 `935db5c6cee19f2c016e67168bfae7b491044735de76c673abb3b125dd325fd5e779d7efe12ba80178d46689ae70a25e558a3fa846417d44c5f4ca256e7f4bf2`.
- The verified archive is 33,057,872 bytes with SHA-256 `c077ccc342c5571ceb7a3c06d1dfbc99b989ed5a6e0f3a0b0b450531c1259615`.
- The archive includes `LICENSE.txt` and `ThirdPartyNotices.txt`. Keep them with the portable runtime.

MelonLoader 0.7.3 targets `Microsoft.NETCore.App` 6.0. Its [bootstrap](https://github.com/LavaGang/MelonLoader/blob/v0.7.3/MelonLoader.Bootstrap/RuntimeHandlers/Dotnet/DotnetHandler.cs) looks for a configured runtime override, then portable runtimes in the game folder and `MelonLoader/Dependencies/dotnet`, before trying system discovery. The loader’s own [fallback](https://github.com/LavaGang/MelonLoader/blob/v0.7.3/MelonLoader.Bootstrap/RuntimeHandlers/Dotnet/DotnetInstaller.cs) also targets the core runtime. The portable archive supplies this dependency without running a machine-wide installer. [Microsoft ended .NET 6 support](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core) on November 12, 2024. Version 6.0.36 is its final servicing release.
