# Birds Hunter - Offline Singleplayer Mod

A lightweight BepInEx 6 (IL2CPP) mod for **Birds Hunter** that removes mandatory online Steam & PlayFab authentication, enabling full offline singleplayer gameplay with local save persistence.

## Features
- **Offline Play**: Bypasses Steam ticket authentication (`CheckSteamLogin`, `SteamAuthHandler`, `PlayfabHunt`) and PlayFab online login.
- **Local Save System**: Saves player money, XP, shotgun unlocks, stage progression, shell inventory, and hunting stats locally to `BepInEx/config/BirdsHunterOffline/offline_save.json`.
- **Game Update Resilient**: Uses name-based Harmony patches and dynamically registers weapon/stage catalogs from runtime `ScriptableObject` definitions rather than hardcoded offsets.

## Desktop app

The installer ships as a native Windows window (Tauri 2 + Rust) that drives the same .NET engine the command
line uses, without a console:

- Detects the game folder from the registry and Steam libraries, or lets you pick one
- Install / Update, Check Updates, Uninstall, Verify, Repair, Rollback and Backups
- Colour-coded log of what the engine is doing, plus a WebView2 check on first run
- No runtime to install beyond WebView2; the engine is a self-contained single file

## Installation

Each release is one version of the mod and the installer together: it carries
`BirdsHunterOffline-Installer-<version>-win64.zip` (the desktop app) and `BirdsHunterInstaller.exe` (the same
engine, for scripts and self-updates), plus `BirdsHunterOffline.zip` (the mod) when the archive was built from a
game install. There are no separate installer or mod releases.

### Option 1: Desktop app (recommended)
1. Download `BirdsHunterOffline-Installer-<version>-win64.zip` from the [latest release](https://github.com/manifest-dex/birds-hunter-offline/releases/latest).
2. Extract it anywhere. Keep `installer\BirdsHunterInstaller.exe` next to `Birds Hunter Offline Installer.exe` — that is the engine the window drives.
3. Start `Birds Hunter Offline Installer.exe`. It finds your game folder through the Windows registry and Steam libraries, then downloads and installs the newest mod build.

Requirements: Windows 10 1809 or later with the Microsoft WebView2 Runtime. Windows 11 and current Windows 10
installs already include it; the app links to [the installer](https://aka.ms/getwebview2runtime) when it is missing.
No .NET runtime is needed: the engine is a self-contained single file.

### Option 1b: Command line
The engine in the zip, or the standalone `BirdsHunterInstaller.exe` asset, takes flags instead of the window:

`detect`, `check`, `install [tag]`, `update`, `uninstall`, `verify`, `repair`,
`rollback`, `restore-saves`, `backups`, `update-installer`, `channel <stable|beta>`, `repo <owner/name>`,
`path <folder>`, `from-zip <file>`. Run with `--help` for the list. `BIRDSHUNTER_REPO=owner/name`
points every lookup somewhere other than this repository, for forks and for testing.

The installer registers itself in **Settings > Apps** (with an uninstall entry and a Start menu shortcut), keeps the three newest backup folders in `%LOCALAPPDATA%\BirdsHunterOffline\backups`, downloads only the archive entries that changed since the installed version, and verifies a new installer by running its `--version` before replacing itself.

Beside your game it also writes `BirdsHunterOffline.install.json`, so an install record survives a wiped Windows
profile: `--verify`, `--repair` and `--uninstall` still work after it.

### Option 2: Manual
1. Download the latest `BirdsHunterOffline.zip` from the Releases section.
2. Extract the contents directly into your game root directory (where `BirdsHunter.exe` is located).
3. Start the game. It will launch directly into the main menu without requiring an active Steam or internet connection.

### Verifying a download

Every release lists the SHA-256 of each asset, and ships `.sha256` sidecars for the zip and the engine. Compare
before running anything:

```powershell
Get-FileHash .\BirdsHunterOffline-Installer-1.2.0-win64.zip -Algorithm SHA256
Get-FileHash .\BirdsHunterOffline.zip -Algorithm SHA256
```

The installer checks the same digests itself for every asset it downloads.

## Keeping installs healthy

| Command | What it does |
| --- | --- |
| `verify` | Compares every file the installed release ships — including its `release-manifest.json` — with what is on disk, and flags installed files the release no longer ships. Uses range requests, not a download. |
| `repair` | Reinstalls the version that is currently installed. |
| `rollback` | Reinstalls the version installed before this one. |
| `install v1.1.1` | Installs one specific release instead of the latest. |
| `restore-saves` | Copies saved progress back from the newest kept backup. |

Saved progress (`BepInEx/config/BirdsHunterOffline`) is copied into the backup folder before anything is
written, so an upgrade or uninstall cannot silently lose it. Backups are kept three deep and shown by `--backups`.

### Beta builds

`beta` (or `beta --update`) includes prereleases, so a build can be tried before it becomes latest for everyone. The choice is remembered. Stable is the default.

### Release provenance

`BirdsHunterOffline.zip` carries a `release-manifest.json` with the version it was built for, the commit, and the
SHA-256 of every file. The installer refuses an archive whose manifest belongs to another version or whose files
do not match their hashes, and the release workflow refuses to publish a release whose archive does not match
its tag. That closes the gap where a hand-built archive could ship under a new version.

The manifest is unpacked with the rest of the archive, so an install next to the game records its own
provenance, and `verify` checks that file like any other (a deleted or edited manifest is reported).

## Building from Source

### Prerequisites
- [.NET 6.0 SDK](https://dotnet.microsoft.com/download/dotnet/6.0)
- Birds Hunter installed with BepInEx 6 IL2CPP (to provide interop assemblies)
- [PowerShell 7+](https://github.com/PowerShell/PowerShell) (for `scripts/build-mod.ps1`)

### Build the mod archive (requires game install)
If you have a Birds Hunter game install with BepInEx 6 IL2CPP, run:

```powershell
.\scripts\build-mod.ps1 -GamePath "C:\Games\Birds Hunter"
```

This produces `BirdsHunterOffline.zip` with its `release-manifest.json`. Upload the zip and its `.sha256` sidecar to the release.

### Build the engine (Tauri + .NET)

```powershell
dotnet publish installer/BirdsHunterInstaller.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishTrimmed=true -o out
mkdir tauri\src-tauri\installer
copy out\BirdsHunterInstaller.exe tauri\src-tauri\installer\
cd tauri
npm ci
npm run build
```

That writes `tauri/src-tauri/target/release/birds-hunter-installer.exe`. Ship it beside the `installer` folder it reads the engine from.

### Building the desktop app
The Tauri GUI is a separate build (Rust + WebView2) that wraps the published engine. It needs Rust, Node.js 20+
and the .NET SDK:

```powershell
dotnet publish installer/BirdsHunterInstaller.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishTrimmed=true -o out
mkdir tauri\src-tauri\installer
copy out\BirdsHunterInstaller.exe tauri\src-tauri\installer\
cd tauri
npm ci
npm run build
```

That writes `tauri/src-tauri/target/release/birds-hunter-installer.exe`. Ship it beside the `installer` folder it
reads the engine from. [tauri/BUILD.md](tauri/BUILD.md) has the details, including why the web assets live in
`tauri/frontend` and why `build.rs` must embed the Windows manifest.

See [RELEASING.md](RELEASING.md) for the release checklist, signing, dry runs and how to hold or roll back a
bad release.
