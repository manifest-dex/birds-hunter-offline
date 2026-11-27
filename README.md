# Birds Hunter - Offline Singleplayer Mod

A lightweight BepInEx 6 (IL2CPP) mod for **Birds Hunter** that removes mandatory online Steam & PlayFab authentication, enabling full offline singleplayer gameplay with local save persistence.

## Features
- **Offline Play**: Bypasses Steam ticket authentication (`CheckSteamLogin`, `SteamAuthHandler`, `PlayfabHunt`) and PlayFab online login.
- **Local Save System**: Saves player money, XP, shotgun unlocks, stage progression, shell inventory, and hunting stats locally to `BepInEx/config/BirdsHunterOffline/offline_save.json`.
- **Game Update Resilient**: Uses name-based Harmony patches and dynamically registers weapon/stage catalogs from runtime `ScriptableObject` definitions rather than hardcoded offsets.

## Installation

### Option 1: Installer (recommended)
1. Download `BirdsHunterInstaller.exe` from the [latest release](https://github.com/manifest-dex/birds-hunter-offline/releases/latest).
2. Run it. It finds your game folder through the Windows registry and Steam libraries, then downloads and installs the newest mod build.
3. Use menu item `1` to install or update. The installer checks GitHub releases on start and can update itself.

Non-interactive flags: `--detect`, `--check`, `--install`, `--update`, `--uninstall`, `--update-installer`, `--path <folder>`, `--from-zip <file>`. Run with `--help` for the list.

### Option 2: Manual
1. Download the latest `BirdsHunterOffline.zip` from the Releases section.
2. Extract the contents directly into your game root directory (where `BirdsHunter.exe` is located).
3. Start the game. It will launch directly into the main menu without requiring an active Steam or internet connection.

## Building from Source

### Prerequisites
- [.NET 6.0 SDK](https://dotnet.microsoft.com/download/dotnet/6.0)
- Birds Hunter installed with BepInEx 6 IL2CPP (to provide interop assemblies)

### Build
Specify your game path via MSBuild property or environment variable:

```powershell
dotnet build -c Release -p:GamePath="<path-to-game>"
```

*(By default, `GamePath` falls back to `..\..` relative to the project).*
The build output will automatically produce `BirdsHunterOffline.zip` packaged and ready to install.
