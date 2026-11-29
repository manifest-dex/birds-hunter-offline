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

Each release is one version of the mod and desktop installer together: it carries
`BirdsHunterOffline-Installer-<version>-win64.zip` (the Tauri app with its engine bundled inside), the
`BirdsHunterOffline-Installer.exe` bootstrap, and `BirdsHunterOffline.zip` (the mod archive). The console engine
is not published as a separate download.

The bootstrap's batch source remains in `installer.bat`; the converted Windows executable is published for downloads.

### Option 1: Desktop app (recommended)
1. Download `BirdsHunterOffline-Installer-<version>-win64.zip` from the [latest release](https://github.com/manifest-dex/birds-hunter-offline/releases/latest).
2. Extract it anywhere. Keep the included `installer\BirdsHunterInstaller.exe` in the app folder; it is an internal component launched by the desktop UI.
3. Start `Birds Hunter Offline Installer.exe`. It finds your game folder through the Windows registry and Steam libraries, then downloads and installs the newest mod build.

Requirements: Windows 10 1809 or later with the Microsoft WebView2 Runtime. Windows 11 and current Windows 10
installs already include it; the app links to [the installer](https://aka.ms/getwebview2runtime) when it is missing.
No .NET runtime is needed: the engine is a self-contained single file.

### What the window can do
Everything is a button, and every button reports in the log panel:

| Button | What it does |
| --- | --- |
| **Install / Update** | Installs the newest release, or updates the copy already next to your game |
| **Check Updates** | Reads the release list and tells you whether a newer version exists |
| **Change Folder** | Picks the game folder when detection guesses wrong |
| **Uninstall** | Removes the mod files and keeps saved progress in the backup |
| **Verify** | Compares every installed file, including `release-manifest.json`, against the release |
| **Backups** | Lists the kept backup folders and what each one holds |

The installer registers itself in **Settings > Apps** (with an uninstall entry and a Start menu shortcut), keeps the
three newest backup folders in `%LOCALAPPDATA%\BirdsHunterOffline\backups`, and downloads only the archive entries
that changed since the installed version.

Beside your game it also writes `BirdsHunterOffline.install.json`, so an install record survives a wiped Windows
profile and the window can still verify or uninstall it.

### Option 2: Manual
1. Download the latest `BirdsHunterOffline.zip` from the Releases section.
2. Extract the contents directly into your game root directory (where `BirdsHunter.exe` is located).
3. Start the game. It will launch directly into the main menu without requiring an active Steam or internet connection.

### Verifying a download

Every release lists SHA-256 hashes and ships `.sha256` sidecars for its downloads. Compare the bootstrap,
desktop, and mod archives before running or extracting them:

```powershell
Get-FileHash .\BirdsHunterOffline-Installer-1.2.0-win64.zip -Algorithm SHA256
Get-FileHash .\BirdsHunterOffline-Installer.exe -Algorithm SHA256
Get-FileHash .\BirdsHunterOffline.zip -Algorithm SHA256
```

The bootstrap checks the desktop ZIP checksum before extracting it. The desktop app checks the mod archive
checksum before installation.

## Keeping installs healthy

**Verify** re-reads every file the installed release ships — including `release-manifest.json` — and flags anything
missing or changed, without downloading the archive again. **Backups** lists the folders kept before each change.

Saved progress (`BepInEx/config/BirdsHunterOffline`) is copied into the backup folder before anything is written,
so an upgrade or uninstall cannot silently lose it. Backups are kept three deep.

The window also supports repair, rollback and switching release channels. Pinning a specific older release is
available through the engine's command line when building or managing a local copy.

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
