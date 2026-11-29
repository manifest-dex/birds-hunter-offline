# Build the Tauri GUI (Windows)

The desktop app is a thin Tauri 2 window around the published install engine. It ships as two parts, because
the GUI looks for the engine on disk rather than embedding it:

```
BirdsHunterOffline-Installer-1.2.0-win64.zip
├── Birds Hunter Offline Installer.exe     # Tauri GUI (Rust + WebView2)
└── installer/
    └── BirdsHunterInstaller.exe           # .NET 8 engine the GUI drives
```

## Prerequisites

1. **Rust** (MSVC toolchain) — `winget install Rustlang.Rust` or https://rustup.rs/
2. **Node.js 20+** — `winget install OpenJS.NodeJS`, or Bun if you prefer
3. **.NET 8 SDK** — `winget install Microsoft.DotNet.SDK.8`
4. **WebView2 Runtime** — preinstalled on Windows 10 1809+ and Windows 11

## Build

```powershell
# 1. Publish the engine (self-contained, single file; no .NET needed on the target machine)
dotnet publish installer/BirdsHunterInstaller.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true -p:PublishTrimmed=true -o out

# 2. Place it where the GUI expects to find it
mkdir tauri\src-tauri\installer -Force
copy out\BirdsHunterInstaller.exe tauri\src-tauri\installer\

# 3. Build the GUI
cd tauri
npm ci
npm run build
```

Output: `tauri/src-tauri/target/release/birds-hunter-installer.exe` (about 4 MB).

Package it as the release does: rename the exe to `Birds Hunter Offline Installer.exe`, keep
`installer\BirdsHunterInstaller.exe` beside it, and zip the two together.

## How it works

| Piece | What it is |
| --- | --- |
| `tauri/frontend/index.html` | The whole UI: inline CSS/JS, no bundler |
| `tauri/src-tauri/src/main.rs` | Tauri commands: `check_webview2`, `run_installer`, `pick_folder`; streams `installer-output` events |
| `tauri/src-tauri/capabilities/default.json` | Allows the main window to listen for installer output events |
| `tauri/src-tauri/installer/BirdsHunterInstaller.exe` | Internal engine, spawned by the UI with `CREATE_NO_WINDOW`; direct launches are refused |

`main.rs` runs the engine without opening a console window and streams its output into the activity panel while
the command is running. The engine must sit in `installer\` next to the GUI exe. The window keeps all actions
visible at once; only the activity history scrolls when it grows beyond the panel.

## Things that break the build or the app

- **`build.rs` must call `tauri_build::build()`.** With an empty `build.rs` the exe ships without an application
  manifest, Windows loads `comctl32` v5.82, `TaskDialogIndirect` is missing and the app dies on launch with
  `0xC0000139` (`STATUS_ENTRYPOINT_NOT_FOUND`) behind a hidden "Entry Point Not Found" dialog.
- **`windows_subsystem = "windows"` must stay at the top of `main.rs`**, otherwise the binary is a console app.
- **`frontendDist` must point at its own folder** (`../frontend`). Tauri refuses to build when the web assets
  folder contains `src-tauri`, `target` or `node_modules`.
- **`withGlobalTauri` must stay on.** The page uses `window.__TAURI__.core.invoke`; a bare
  `import ... from '@tauri-apps/api/core'` cannot resolve without a bundler.
- **`tauri/src-tauri/icons/icon.ico` is required** by `tauri-build` for the Windows resource file.

## Development

```powershell
cd tauri
npm run dev      # opens the window against tauri/frontend
```

`npm run dev` uses the same `frontendDist` folder; edit `tauri/frontend/index.html` and reload.
