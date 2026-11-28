# Birds Hunter - Offline Singleplayer Mod

A lightweight BepInEx 6 (IL2CPP) mod for **Birds Hunter** that removes mandatory online Steam & PlayFab authentication, enabling full offline singleplayer gameplay with local save persistence.

## Features
- **Offline Play**: Bypasses Steam ticket authentication (`CheckSteamLogin`, `SteamAuthHandler`, `PlayfabHunt`) and PlayFab online login.
- **Local Save System**: Saves player money, XP, shotgun unlocks, stage progression, shell inventory, and hunting stats locally to `BepInEx/config/BirdsHunterOffline/offline_save.json`.
- **Game Update Resilient**: Uses name-based Harmony patches and dynamically registers weapon/stage catalogs from runtime `ScriptableObject` definitions rather than hardcoded offsets.

## Installation

Each release is one version of the mod and the installer together: every release carries both
`BirdsHunterInstaller.exe` and `BirdsHunterOffline.zip`. There are no separate installer or mod releases.

### Option 1: Installer (recommended)
1. Download `BirdsHunterInstaller.exe` from the [latest release](https://github.com/manifest-dex/birds-hunter-offline/releases/latest).
2. Run it. It finds your game folder through the Windows registry and Steam libraries, then downloads and installs the newest mod build.
3. Use menu item `1` to install or update. The installer checks GitHub releases on start and can update itself.

Non-interactive flags: `--detect`, `--check`, `--install [tag]`, `--update`, `--uninstall`, `--verify`, `--repair`,
`--rollback`, `--restore-saves`, `--backups`, `--update-installer`, `--channel <stable|beta>`, `--repo <owner/name>`,
`--path <folder>`, `--from-zip <file>`. Run with `--help` for the list. `BIRDSHUNTER_REPO=owner/name`
points every lookup somewhere other than this repository, for forks and for testing.

The installer registers itself in **Settings > Apps** (with an uninstall entry and a Start menu shortcut), keeps the three newest backup folders in `%LOCALAPPDATA%\BirdsHunterOffline\backups`, downloads only the archive entries that changed since the installed version, and verifies a new installer by running its `--version` before replacing itself.

Beside your game it also writes `BirdsHunterOffline.install.json`, so an install record survives a wiped Windows
profile: `--verify`, `--repair` and `--uninstall` still work after it.

### Option 2: Manual
1. Download the latest `BirdsHunterOffline.zip` from the Releases section.
2. Extract the contents directly into your game root directory (where `BirdsHunter.exe` is located).
3. Start the game. It will launch directly into the main menu without requiring an active Steam or internet connection.

### Verifying a download

Every release lists the SHA-256 of each asset, and ships a `BirdsHunterInstaller.exe.sha256` sidecar. Compare
before running anything:

```powershell
Get-FileHash .\BirdsHunterInstaller.exe -Algorithm SHA256
Get-FileHash .\BirdsHunterOffline.zip -Algorithm SHA256
```

The installer checks the same digests itself for every asset it downloads.

## Keeping installs healthy

| Command | What it does |
| --- | --- |
| `--verify` | Compares every file the installed release ships — including its `release-manifest.json` — with what is on disk, and flags installed files the release no longer ships. Uses range requests, not a download. |
| `--repair` | Reinstalls the version that is currently installed. |
| `--rollback` | Reinstalls the version installed before this one. |
| `--install v1.1.1` | Installs one specific release instead of the latest. |
| `--restore-saves` | Copies saved progress back from the newest kept backup. |

Saved progress (`BepInEx/config/BirdsHunterOffline`) is copied into the backup folder before anything is
written, so an upgrade or uninstall cannot silently lose it. Backups are kept three deep and shown by `--backups`.

### Beta builds

`--channel beta` (or `--channel beta --update`) includes prereleases, so a build can be tried before it becomes
latest for everyone. The choice is remembered. Stable is the default.

### Release provenance

`BirdsHunterOffline.zip` carries a `release-manifest.json` with the version it was built for, the commit, and the
SHA-256 of every file. The installer refuses an archive whose manifest belongs to another version or whose files
do not match their hashes, and the release workflow refuses to publish a release whose archive does not match
its tag. That closes the gap where a hand-built archive could ship under a new version.

The manifest is unpacked with the rest of the archive, so an install next to the game records its own
provenance, and `--verify` checks that file like any other (a deleted or edited manifest is reported).

## Building from Source

### Prerequisites
- [.NET 6.0 SDK](https://dotnet.microsoft.com/download/dotnet/6.0)
- Birds Hunter installed with BepInEx 6 IL2CPP (to provide interop assemblies)

### Build
Specify your game path via MSBuild property or environment variable:

```powershell
dotnet build -c Release -p:GamePath="<path-to-game>"
```

*(By default, `GamePath` falls back to `..\..` relative to the project).* The build output automatically
produces `BirdsHunterOffline.zip`, packaged with its `release-manifest.json` and ready to install. Packaging
stops with an error if that manifest is not written.

The manifest step itself needs no game install, so it can be checked on its own:

```powershell
dotnet msbuild BirdsHunterOffline.csproj -t:TestReleaseManifest
```

See [RELEASING.md](RELEASING.md) for the release checklist, signing, dry runs and how to hold or roll back a
bad release.
